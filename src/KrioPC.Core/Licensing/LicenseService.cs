using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KrioPC.Core.Models;
using KrioPC.Core.Services;
using Microsoft.Win32;

namespace KrioPC.Core.Licensing;

public enum LicenseMode
{
    Licensed,
    TrialActive,
    TrialExpired,
    ClockTampered
}

public sealed class LicensePayload
{
    public string LicenseId { get; set; } = string.Empty;
    public string LicensedTo { get; set; } = string.Empty;
    /// <summary>
    /// Tek bilgisayar için HWID (XXXX-XXXX-XXXX-XXXX) veya kurumsal okul lisansı için "*".
    /// </summary>
    public string HardwareId { get; set; } = "*";
    public DateTime IssuedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresUtc { get; set; }
    public int MaxSeats { get; set; } = 1;
}

public sealed class LicenseStatus
{
    public LicenseMode Mode { get; set; }
    public bool IsAccessAllowed => Mode is LicenseMode.Licensed or LicenseMode.TrialActive;
    public int TrialDaysRemaining { get; set; }
    public string HardwareId { get; set; } = string.Empty;
    public LicensePayload? ActiveLicense { get; set; }
    public string SummaryMessage { get; set; } = string.Empty;
}

internal sealed class TrialStateRecord
{
    public DateTime FirstRunUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public string HardwareId { get; set; } = string.Empty;
}

/// <summary>
/// ECDSA P-256 dijital imzalı lisans doğrulama ve saat geri alma korumalı 7 günlük deneme servisi.
/// Uygulama içinde yalnızca genel anahtar (Public Key) bulunur; özel anahtar olmadan lisans üretilemez.
/// </summary>
public sealed class LicenseService
{
    public const int TrialDurationDays = 7;

    // KrioPC resmi ECDSA P-256 Genel Anahtarı (Public Key)
    public const string DefaultPublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEr0WfBjkzn+gjjS98RvfO9hhVM+TC
        bndIIsIDa7BjEV7M72Lct2Y+AQI9yGNvmSIhriBUehcophDLrjhzO0Q9cA==
        -----END PUBLIC KEY-----
        """;

    private const string RegistryTrialPath = @"SOFTWARE\KrioPC";
    private const string RegistryTrialValueName = "SysState";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly SettingsService _settingsService;
    private readonly string _publicKeyPem;
    private readonly string _trialFilePath;
    private readonly Func<string> _hwidProvider;
    private readonly Func<DateTime> _utcNowProvider;
    private readonly bool _useRegistryMirror;

    public LicenseService(
        SettingsService settingsService,
        string? publicKeyPem = null,
        string? customTrialFilePath = null,
        Func<string>? hwidProvider = null,
        Func<DateTime>? utcNowProvider = null,
        bool useRegistryMirror = true)
    {
        _settingsService = settingsService;
        _publicKeyPem = publicKeyPem ?? DefaultPublicKeyPem;
        _hwidProvider = hwidProvider ?? HardwareIdProvider.GetCurrentHardwareId;
        _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
        _useRegistryMirror = useRegistryMirror;

        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        _trialFilePath = customTrialFilePath ?? Path.Combine(programData, "KrioPC", ".sysstate.bin");
    }

    public LicenseStatus EvaluateCurrentStatus()
    {
        string currentHwid = _hwidProvider();
        DateTime nowUtc = _utcNowProvider();
        KrioSettings settings = _settingsService.Load();

        // 1. Önce kayıtlı lisans anahtarı varsa ECDSA P-256 imzasıyla doğrula
        if (!string.IsNullOrWhiteSpace(settings.LicenseKey))
        {
            var (valid, payload, _) = VerifyLicenseKey(settings.LicenseKey, currentHwid, nowUtc);
            if (valid && payload is not null)
            {
                return new LicenseStatus
                {
                    Mode = LicenseMode.Licensed,
                    HardwareId = currentHwid,
                    ActiveLicense = payload,
                    SummaryMessage = $"Lisanslı: {payload.LicensedTo}"
                };
            }
        }

        // 2. Lisans yoksa 7 günlük kurcalamaya karşı korumalı deneme durumunu değerlendir
        TrialStateRecord? fileState = ReadEncryptedTrialFromFile(currentHwid);
        TrialStateRecord? regState = _useRegistryMirror ? ReadEncryptedTrialFromRegistry(currentHwid) : null;

        TrialStateRecord state;
        if (fileState is null && regState is null)
        {
            state = new TrialStateRecord
            {
                FirstRunUtc = nowUtc,
                LastSeenUtc = nowUtc,
                HardwareId = currentHwid
            };
        }
        else
        {
            // İki kaynaktan en eski başlangıç ve en yeni son görülme tarihini esas al (silme/sıfırlama koruması)
            DateTime earliestStart = MinDate(fileState?.FirstRunUtc, regState?.FirstRunUtc) ?? nowUtc;
            DateTime latestSeen = MaxDate(fileState?.LastSeenUtc, regState?.LastSeenUtc) ?? nowUtc;

            // Sistem saati 15 dakikadan fazla geri alınmışsa kurcalama tespit et
            if (nowUtc < latestSeen.AddMinutes(-15))
            {
                return new LicenseStatus
                {
                    Mode = LicenseMode.ClockTampered,
                    TrialDaysRemaining = 0,
                    HardwareId = currentHwid,
                    SummaryMessage = "Sistem saati geri alınmış! Deneme süresi kilitlendi. Lütfen saati düzeltin veya geçerli bir lisans anahtarı girin."
                };
            }

            state = new TrialStateRecord
            {
                FirstRunUtc = earliestStart,
                LastSeenUtc = nowUtc > latestSeen ? nowUtc : latestSeen,
                HardwareId = currentHwid
            };
        }

        PersistTrialState(state, currentHwid);

        TimeSpan elapsed = nowUtc - state.FirstRunUtc;
        double remainingDaysExact = TrialDurationDays - elapsed.TotalDays;
        int remainingDays = Math.Max(0, (int)Math.Ceiling(remainingDaysExact));

        if (remainingDaysExact > 0)
        {
            return new LicenseStatus
            {
                Mode = LicenseMode.TrialActive,
                TrialDaysRemaining = remainingDays,
                HardwareId = currentHwid,
                SummaryMessage = $"7 Günlük Deneme Sürümü ({remainingDays} gün kaldı)"
            };
        }

        return new LicenseStatus
        {
            Mode = LicenseMode.TrialExpired,
            TrialDaysRemaining = 0,
            HardwareId = currentHwid,
            SummaryMessage = "7 günlük deneme süresi doldu. Devam etmek için geçerli bir KrioPC lisans anahtarı girin."
        };
    }

    public OperationResult ActivateLicenseKey(string licenseKey)
    {
        string trimmed = licenseKey.Trim();
        var (valid, payload, error) = VerifyLicenseKey(trimmed, _hwidProvider(), _utcNowProvider());
        if (!valid || payload is null)
            return new OperationResult(false, error);

        KrioSettings settings = _settingsService.Load();
        settings.LicenseKey = trimmed;
        _settingsService.Save(settings);

        return new OperationResult(true, $"Lisans başarıyla etkinleştirildi! Lisans sahibi: {payload.LicensedTo}");
    }

    public (bool Valid, LicensePayload? Payload, string ErrorMessage) VerifyLicenseKey(
        string licenseKey,
        string? expectedHardwareId = null,
        DateTime? utcNow = null)
    {
        if (string.IsNullOrWhiteSpace(licenseKey))
            return (false, null, "Lisans anahtarı boş olamaz.");

        string cleaned = licenseKey.Trim();
        if (!cleaned.StartsWith("KRIOPC-", StringComparison.OrdinalIgnoreCase))
            return (false, null, "Geçersiz lisans anahtarı biçimi (KRIOPC- ile başlamalıdır).");

        string body = cleaned["KRIOPC-".Length..];
        string[] parts = body.Split('.');
        if (parts.Length != 2)
            return (false, null, "Lisans anahtarı eksik veya bozuk.");

        byte[] payloadBytes;
        byte[] signatureBytes;
        try
        {
            payloadBytes = Base64UrlDecode(parts[0]);
            signatureBytes = Base64UrlDecode(parts[1]);
        }
        catch
        {
            return (false, null, "Lisans anahtarı çözümlenemedi.");
        }

        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(_publicKeyPem);
            bool signatureOk = ecdsa.VerifyData(payloadBytes, signatureBytes, HashAlgorithmName.SHA256);
            if (!signatureOk)
                return (false, null, "Lisans imzası geçersiz! Sahte veya değiştirilmiş anahtar.");
        }
        catch (Exception ex)
        {
            return (false, null, $"İmza doğrulama hatası: {ex.Message}");
        }

        LicensePayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<LicensePayload>(payloadBytes, JsonOptions);
        }
        catch
        {
            return (false, null, "Lisans içeriği okunamadı.");
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.LicensedTo))
            return (false, null, "Lisans bilgileri eksik.");

        string machineHwid = expectedHardwareId ?? _hwidProvider();
        if (!string.Equals(payload.HardwareId, "*", StringComparison.Ordinal) &&
            !string.Equals(payload.HardwareId, machineHwid, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, $"Bu lisans anahtarı farklı bir bilgisayar (HWID: {payload.HardwareId}) için üretilmiştir.");
        }

        DateTime now = utcNow ?? _utcNowProvider();
        if (payload.ExpiresUtc.HasValue && now > payload.ExpiresUtc.Value)
        {
            return (false, null, $"Bu lisans anahtarının süresi dolmuştur ({payload.ExpiresUtc.Value:dd.MM.yyyy}).");
        }

        return (true, payload, string.Empty);
    }

    /// <summary>
    /// Yalnızca çevrimdışı yönetici aracı (KrioPC.LicenseGen) ve testler tarafından özel anahtar ile lisans imzalar.
    /// </summary>
    public static string SignLicense(LicensePayload payload, string privateKeyPem)
    {
        byte[] payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privateKeyPem);
        byte[] signatureBytes = ecdsa.SignData(payloadBytes, HashAlgorithmName.SHA256);
        return $"KRIOPC-{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(signatureBytes)}";
    }

    private void PersistTrialState(TrialStateRecord state, string hwid)
    {
        byte[] encrypted = EncryptTrialState(state, hwid);

        try
        {
            string? dir = Path.GetDirectoryName(_trialFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            if (File.Exists(_trialFilePath))
                File.SetAttributes(_trialFilePath, FileAttributes.Normal);
            File.WriteAllBytes(_trialFilePath, encrypted);
            File.SetAttributes(_trialFilePath, FileAttributes.Hidden | FileAttributes.System);
        }
        catch { /* yazma izni yoksa yok say */ }

        if (_useRegistryMirror)
        {
            try
            {
                using RegistryKey? key = Registry.LocalMachine.CreateSubKey(RegistryTrialPath, writable: true);
                key?.SetValue(RegistryTrialValueName, encrypted, RegistryValueKind.Binary);
            }
            catch { /* yönetici değilse yok say */ }
        }
    }

    private TrialStateRecord? ReadEncryptedTrialFromFile(string hwid)
    {
        try
        {
            if (!File.Exists(_trialFilePath))
                return null;
            return DecryptTrialState(File.ReadAllBytes(_trialFilePath), hwid);
        }
        catch
        {
            return null;
        }
    }

    private TrialStateRecord? ReadEncryptedTrialFromRegistry(string hwid)
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(RegistryTrialPath, writable: false);
            if (key?.GetValue(RegistryTrialValueName) is byte[] bytes)
                return DecryptTrialState(bytes, hwid);
        }
        catch { /* yok say */ }
        return null;
    }

    private static byte[] EncryptTrialState(TrialStateRecord state, string hwid)
    {
        byte[] key = DeriveTrialKey(hwid);
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] plaintext = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(state, JsonOptions));
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[16];

        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);

        byte[] combined = new byte[12 + 16 + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(tag, 0, combined, 12, 16);
        Buffer.BlockCopy(ciphertext, 0, combined, 28, ciphertext.Length);
        return combined;
    }

    private static TrialStateRecord? DecryptTrialState(byte[] combined, string hwid)
    {
        if (combined.Length <= 28)
            return null;

        byte[] key = DeriveTrialKey(hwid);
        byte[] nonce = combined[..12];
        byte[] tag = combined[12..28];
        byte[] ciphertext = combined[28..];
        byte[] plaintext = new byte[ciphertext.Length];

        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, ciphertext, tag, plaintext);
        return JsonSerializer.Deserialize<TrialStateRecord>(plaintext, JsonOptions);
    }

    private static byte[] DeriveTrialKey(string hwid)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes($"KrioPC::TrialVault::2026::{hwid}"));
    }

    private static DateTime? MinDate(DateTime? a, DateTime? b)
    {
        if (a.HasValue && b.HasValue) return a.Value < b.Value ? a.Value : b.Value;
        return a ?? b;
    }

    private static DateTime? MaxDate(DateTime? a, DateTime? b)
    {
        if (a.HasValue && b.HasValue) return a.Value > b.Value ? a.Value : b.Value;
        return a ?? b;
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string input)
    {
        string padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }
}
