using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KrioPC.Core.Localization;
using KrioPC.Core.Models;
using KrioPC.Core.Services;
using Microsoft.Win32;

namespace KrioPC.Core.Security;

public enum LicenseState
{
    Licensed,
    TrialActive,
    TrialExpired
}

public sealed class LicensePayload
{
    public string Hwid { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public int MaxDevices { get; set; } = 1;
    public DateTime? ExpiresUtc { get; set; }
    public DateTime IssuedUtc { get; set; } = DateTime.UtcNow;
}

public sealed record LicenseStatus(
    LicenseState State,
    string HardwareId,
    string LicenseeName,
    int TrialDaysRemaining,
    DateTime? ExpiresUtc,
    string Message)
{
    public bool IsAllowed => State is LicenseState.Licensed or LicenseState.TrialActive;
}

/// <summary>
/// KrioPC ticari lisans ve 7 günlük deneme süresi yöneticisi.
/// ECDSA P-256 açık anahtarı ile çevrimdışı lisans doğrulaması yapar; tek PC (HWID) ve okul/kurum (*) lisanslarını destekler.
/// </summary>
public sealed class LicenseService
{
    public const int TrialDurationDays = 7;
    private const string KeyPrefix = "KRIOPC1";
    private const string RegistrySubKey = @"SOFTWARE\KrioPC";
    private const string RegistryAnchorName = "InstallAnchor";

    public const string DefaultPublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEmilKOME5HbRNVlfKE3b5uCxpIaj9
        2WDRgfSKng3oPSUabQJXMOWP953Q/xGJiPTSVwVuXfW3lDWr8wa/SZeC1A==
        -----END PUBLIC KEY-----
        """;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly SettingsService _settingsService;
    private readonly string _publicKeyPem;
    private readonly string? _overrideHardwareId;
    private readonly bool _useRegistryAnchor;

    public LicenseService(
        SettingsService settingsService,
        string? customPublicKeyPem = null,
        string? overrideHardwareId = null,
        bool useRegistryAnchor = true)
    {
        _settingsService = settingsService;
        _publicKeyPem = string.IsNullOrWhiteSpace(customPublicKeyPem) ? DefaultPublicKeyPem : customPublicKeyPem;
        _overrideHardwareId = overrideHardwareId;
        _useRegistryAnchor = useRegistryAnchor;
    }

    public string GetHardwareId()
    {
        if (!string.IsNullOrWhiteSpace(_overrideHardwareId))
            return _overrideHardwareId.Trim().ToUpperInvariant();

        string machineGuid = string.Empty;
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            machineGuid = key?.GetValue("MachineGuid")?.ToString() ?? string.Empty;
        }
        catch
        {
            // Kayıt defteri okunamazsa yedek tanımlayıcı kullan
        }

        string raw = string.IsNullOrWhiteSpace(machineGuid)
            ? $"{Environment.MachineName}|{Environment.ProcessorCount}|{Environment.OSVersion.Version}"
            : $"KRIOPC|{machineGuid}";

        string hex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    public LicenseStatus Evaluate(DateTime? nowUtc = null)
    {
        var loc = LocalizationService.Instance;
        DateTime now = nowUtc ?? DateTime.UtcNow;
        string hwid = GetHardwareId();
        KrioSettings settings = _settingsService.Load();

        if (!string.IsNullOrWhiteSpace(settings.LicenseKey) &&
            TryVerifyLicenseKey(settings.LicenseKey, hwid, now, out LicensePayload? payload, out _))
        {
            string owner = string.IsNullOrWhiteSpace(payload!.Owner) ? "Licensed" : payload.Owner;
            string tierSuffix = payload.MaxDevices switch
            {
                0 => " [∞]",
                1 => " [1 PC]",
                _ => $" [{payload.MaxDevices} PC]"
            };
            string ownerWithTier = $"{owner}{tierSuffix}";
            string msg = payload.ExpiresUtc.HasValue
                ? loc.Format("LicenseStatusLicensedUntil", ownerWithTier, payload.ExpiresUtc.Value.ToLocalTime().ToString("yyyy-MM-dd"))
                : loc.Format("LicenseStatusLicensedLifetime", ownerWithTier);
            return new LicenseStatus(LicenseState.Licensed, hwid, owner, 0, payload.ExpiresUtc, msg);
        }

        DateTime trialStart = ResolveAndPersistTrialStart(settings, now);
        DateTime effectiveNow = settings.LastSeenUtc.HasValue && settings.LastSeenUtc.Value > now
            ? settings.LastSeenUtc.Value
            : now;

        if (!settings.LastSeenUtc.HasValue || effectiveNow > settings.LastSeenUtc.Value)
        {
            settings.LastSeenUtc = effectiveNow;
            _settingsService.Save(settings);
        }

        double elapsedDays = (effectiveNow - trialStart).TotalDays;
        if (elapsedDays < TrialDurationDays)
        {
            int remaining = Math.Clamp((int)Math.Ceiling(TrialDurationDays - elapsedDays), 1, TrialDurationDays);
            return new LicenseStatus(
                LicenseState.TrialActive,
                hwid,
                string.Empty,
                remaining,
                trialStart.AddDays(TrialDurationDays),
                loc.Format("LicenseStatusTrialActive", remaining));
        }

        return new LicenseStatus(
            LicenseState.TrialExpired,
            hwid,
            string.Empty,
            0,
            trialStart.AddDays(TrialDurationDays),
            loc["LicenseStatusTrialExpired"]);
    }

    public (bool Success, LicenseStatus Status, string Message) ActivateLicense(string licenseKey, DateTime? nowUtc = null)
    {
        var loc = LocalizationService.Instance;
        DateTime now = nowUtc ?? DateTime.UtcNow;
        string hwid = GetHardwareId();
        string trimmed = (licenseKey ?? string.Empty).Trim();

        if (!TryVerifyLicenseKey(trimmed, hwid, now, out _, out string errorKey))
        {
            return (false, Evaluate(now), loc[errorKey]);
        }

        KrioSettings settings = _settingsService.Load();
        settings.LicenseKey = trimmed;
        _settingsService.Save(settings);

        LicenseStatus updated = Evaluate(now);
        return (true, updated, updated.Message);
    }

    public bool TryVerifyLicenseKey(
        string licenseKey,
        string currentHardwareId,
        DateTime nowUtc,
        out LicensePayload? payload,
        out string errorKey)
    {
        payload = null;
        errorKey = "LicenseErrInvalidFormat";

        if (string.IsNullOrWhiteSpace(licenseKey))
            return false;

        string[] parts = licenseKey.Trim().Split('.');
        if (parts.Length != 3 || !parts[0].Equals(KeyPrefix, StringComparison.OrdinalIgnoreCase))
            return false;

        byte[] payloadBytes;
        byte[] sigBytes;
        try
        {
            payloadBytes = FromBase64Url(parts[1]);
            sigBytes = FromBase64Url(parts[2]);
        }
        catch
        {
            return false;
        }

        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(_publicKeyPem);
            bool validSig = ecdsa.VerifyData(
                payloadBytes,
                sigBytes,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

            if (!validSig)
            {
                errorKey = "LicenseErrInvalidSignature";
                return false;
            }
        }
        catch
        {
            errorKey = "LicenseErrInvalidSignature";
            return false;
        }

        try
        {
            payload = JsonSerializer.Deserialize<LicensePayload>(payloadBytes, JsonOptions);
        }
        catch
        {
            return false;
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.Hwid))
            return false;

        bool isSiteLicense = payload.Hwid.Trim() == "*";
        if (!isSiteLicense && !payload.Hwid.Trim().Equals(currentHardwareId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            errorKey = "LicenseErrWrongMachine";
            return false;
        }

        if (payload.ExpiresUtc.HasValue && payload.ExpiresUtc.Value < nowUtc)
        {
            errorKey = "LicenseErrExpired";
            return false;
        }

        errorKey = string.Empty;
        return true;
    }

    public static string SignLicensePayload(LicensePayload payload, string privateKeyPem)
    {
        byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privateKeyPem);
        byte[] sigBytes = ecdsa.SignData(
            payloadBytes,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        return $"{KeyPrefix}.{ToBase64Url(payloadBytes)}.{ToBase64Url(sigBytes)}";
    }

    private DateTime ResolveAndPersistTrialStart(KrioSettings settings, DateTime now)
    {
        DateTime? settingsStart = settings.TrialStartedUtc;
        DateTime? regStart = _useRegistryAnchor ? ReadRegistryTrialAnchor() : null;

        DateTime earliest;
        if (settingsStart.HasValue && regStart.HasValue)
            earliest = settingsStart.Value <= regStart.Value ? settingsStart.Value : regStart.Value;
        else if (settingsStart.HasValue)
            earliest = settingsStart.Value;
        else if (regStart.HasValue)
            earliest = regStart.Value;
        else
            earliest = now;

        if (!settings.TrialStartedUtc.HasValue || settings.TrialStartedUtc.Value != earliest)
        {
            settings.TrialStartedUtc = earliest;
            _settingsService.Save(settings);
        }

        if (_useRegistryAnchor && (!regStart.HasValue || regStart.Value != earliest))
        {
            WriteRegistryTrialAnchor(earliest);
        }

        return earliest;
    }

    private static DateTime? ReadRegistryTrialAnchor()
    {
        foreach (RegistryKey root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using RegistryKey? key = root.OpenSubKey(RegistrySubKey, writable: false);
                string? raw = key?.GetValue(RegistryAnchorName)?.ToString();
                if (!string.IsNullOrWhiteSpace(raw) && long.TryParse(raw, out long ticks))
                    return new DateTime(ticks, DateTimeKind.Utc);
            }
            catch
            {
                // Yok say
            }
        }

        return null;
    }

    private static void WriteRegistryTrialAnchor(DateTime utc)
    {
        foreach (RegistryKey root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using RegistryKey? key = root.CreateSubKey(RegistrySubKey, writable: true);
                key?.SetValue(RegistryAnchorName, utc.Ticks.ToString(), RegistryValueKind.String);
            }
            catch
            {
                // Yönetici yetkisi yoksa HKCU yeterlidir
            }
        }
    }

    private static string ToBase64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string input)
    {
        string padded = input.Replace('-', '+').Replace('_', '/');
        int mod = padded.Length % 4;
        if (mod == 2) padded += "==";
        else if (mod == 3) padded += "=";
        return Convert.FromBase64String(padded);
    }
}
