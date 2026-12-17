using System.Text.RegularExpressions;
using KrioPC.Core.Models;
using Microsoft.Win32;

namespace KrioPC.Core.Services;

/// <summary>
/// Windows Unified Write Filter (UWF) çekirdek sürücüsünü yöneten koruma motoru.
/// </summary>
public sealed partial class UwfProtectionEngine : IProtectionEngine
{
    private static readonly string UwfMgrPath = Path.Combine(Environment.SystemDirectory, "uwfmgr.exe");
    private static readonly string DismPath = Path.Combine(Environment.SystemDirectory, "dism.exe");
    private static readonly string ShutdownPath = Path.Combine(Environment.SystemDirectory, "shutdown.exe");

    [GeneratedRegex(@"^[A-Za-z]:$")]
    private static partial Regex DriveLetterRegex();

    [GeneratedRegex(@"([A-Za-z]:)")]
    private static partial Regex ExtractDriveRegex();

    [GeneratedRegex(@"(\d+)")]
    private static partial Regex NumberRegex();

    public async Task<ProtectionOverview> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        var overview = new ProtectionOverview
        {
            IsUwfInstalled = File.Exists(UwfMgrPath),
            WindowsCaption = GetWindowsProductName(),
            Drives = EnumerateFixedDrives()
        };

        if (!overview.IsUwfInstalled)
            return overview;

        ProcessExecutionResult configResult = await ProcessRunner.RunAsync(UwfMgrPath, "get-config", 30_000, cancellationToken);
        if (configResult.ExitCode == 0)
        {
            ParseUwfConfig(configResult.StandardOutput, overview);
        }

        // Aktif oturumda önbellek tüketimini oku
        ProcessExecutionResult consumptionResult = await ProcessRunner.RunAsync(
            UwfMgrPath, "overlay get-consumption", 15_000, cancellationToken);
        if (consumptionResult.ExitCode == 0)
        {
            overview.Overlay.ConsumptionMb = ExtractFirstInt(consumptionResult.StandardOutput);
        }

        ProcessExecutionResult availableResult = await ProcessRunner.RunAsync(
            UwfMgrPath, "overlay get-availablespace", 15_000, cancellationToken);
        if (availableResult.ExitCode == 0)
        {
            overview.Overlay.AvailableSpaceMb = ExtractFirstInt(availableResult.StandardOutput);
        }

        // Korunan veya sonraki açılışta korunacak sürücülerin istisnalarını topla
        foreach (DriveProtectionInfo drive in overview.Drives.Where(d => d.IsProtectedCurrent || d.IsProtectedNextBoot))
        {
            ProcessExecutionResult exclResult = await ProcessRunner.RunAsync(
                UwfMgrPath, $"file get-exclusions {drive.DriveLetter}", 15_000, cancellationToken);
            if (exclResult.ExitCode == 0)
            {
                ParseExclusions(drive.DriveLetter, exclResult.StandardOutput, overview.Exclusions);
            }
        }

        return overview;
    }

    public async Task<OperationResult> EnableUwfFeatureAsync(CancellationToken cancellationToken = default)
    {
        if (File.Exists(UwfMgrPath))
        {
            return new OperationResult(true, "Unified Write Filter (UWF) özelliği sistemde zaten etkin.");
        }

        ProcessExecutionResult result = await ProcessRunner.RunAsync(
            DismPath,
            "/Online /Enable-Feature /FeatureName:Client-UnifiedWriteFilter /All /NoRestart",
            180_000,
            cancellationToken);

        // DISM çıkış kodu 0 (başarılı) veya 3010 (başarılı, yeniden başlatma gerekli)
        if (result.ExitCode is 0 or 3010)
        {
            return new OperationResult(
                true,
                "Unified Write Filter (UWF) özelliği başarıyla etkinleştirildi. Özelliğin aktif olması için bilgisayarı yeniden başlatın.",
                RequiresRestart: true,
                RawOutput: result.CombinedOutput);
        }

        return new OperationResult(
            false,
            "UWF özelliği etkinleştirilemedi. Windows sürümünüzün (Education / Enterprise) bu özelliği desteklediğinden ve uygulamanın yönetici olarak çalıştığından emin olun.",
            RawOutput: result.CombinedOutput);
    }

    public async Task<OperationResult> EnableFilterAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, "UWF özelliği kurulu değil. Önce özelliği etkinleştirin.");

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, "filter enable", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, "Sistem koruması etkinleştirildi. Değişiklik yeniden başlatma sonrasında geçerli olacaktır.", true, result.CombinedOutput)
            : new OperationResult(false, $"Koruma etkinleştirilemedi: {result.CombinedOutput}", false, result.CombinedOutput);
    }

    public async Task<OperationResult> DisableFilterAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, "UWF özelliği kurulu değil.");

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, "filter disable", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, "Sistem koruması devre dışı bırakıldı. Değişiklik yeniden başlatma sonrasında geçerli olacaktır.", true, result.CombinedOutput)
            : new OperationResult(false, $"Koruma devre dışı bırakılamadı: {result.CombinedOutput}", false, result.CombinedOutput);
    }

    public async Task<OperationResult> ProtectDriveAsync(string driveLetter, CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeDriveLetter(driveLetter);
        if (!DriveLetterRegex().IsMatch(normalized))
            return new OperationResult(false, "Geçersiz sürücü harfi.");

        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, "UWF özelliği kurulu değil.");

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, $"volume protect {normalized}", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, $"{normalized} sürücüsü koruma kapsamına alındı. Yeniden başlatma sonrasında geçerli olacaktır.", true, result.CombinedOutput)
            : new OperationResult(false, $"{normalized} sürücüsü korumaya alınamadı: {result.CombinedOutput}", false, result.CombinedOutput);
    }

    public async Task<OperationResult> UnprotectDriveAsync(string driveLetter, CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeDriveLetter(driveLetter);
        if (!DriveLetterRegex().IsMatch(normalized))
            return new OperationResult(false, "Geçersiz sürücü harfi.");

        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, "UWF özelliği kurulu değil.");

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, $"volume unprotect {normalized}", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, $"{normalized} sürücüsünün koruması kaldırıldı. Yeniden başlatma sonrasında geçerli olacaktır.", true, result.CombinedOutput)
            : new OperationResult(false, $"{normalized} sürücüsünün koruması kaldırılamadı: {result.CombinedOutput}", false, result.CombinedOutput);
    }

    public async Task<OperationResult> ConfigureOverlayAsync(string overlayType, int maxSizeMb, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, "UWF özelliği kurulu değil.");

        string normalizedType = overlayType.Equals("Disk", StringComparison.OrdinalIgnoreCase) ? "Disk" : "RAM";
        int clampedSize = Math.Clamp(maxSizeMb, 512, 32768);

        ProcessExecutionResult typeRes = await ProcessRunner.RunAsync(UwfMgrPath, $"overlay set-type {normalizedType}", 30_000, cancellationToken);
        if (typeRes.ExitCode != 0)
            return new OperationResult(false, $"Önbellek türü ayarlanamadı: {typeRes.CombinedOutput}", false, typeRes.CombinedOutput);

        ProcessExecutionResult sizeRes = await ProcessRunner.RunAsync(UwfMgrPath, $"overlay set-size {clampedSize}", 30_000, cancellationToken);
        if (sizeRes.ExitCode != 0)
            return new OperationResult(false, $"Önbellek boyutu ayarlanamadı: {sizeRes.CombinedOutput}", false, sizeRes.CombinedOutput);

        return new OperationResult(
            true,
            $"Önbellek ayarları güncellendi ({normalizedType}, {clampedSize} MB). Değişiklik yeniden başlatma sonrasında uygulanacaktır.",
            RequiresRestart: true);
    }

    public async Task<OperationResult> AddExclusionAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, "UWF özelliği kurulu değil.");

        string cleaned = fullPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Length < 3 || cleaned[1] != ':')
            return new OperationResult(false, "Lütfen geçerli bir dosya veya klasör yolu girin (örnek: C:\\OgrenciBelgeleri).");

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, $"file add-exclusion \"{cleaned}\"", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, $"'{cleaned}' yolu istisna listesine eklendi. Yeniden başlatma sonrasında geçerli olacaktır.", true, result.CombinedOutput)
            : new OperationResult(false, $"İstisna eklenemedi: {result.CombinedOutput}", false, result.CombinedOutput);
    }

    public async Task<OperationResult> RemoveExclusionAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, "UWF özelliği kurulu değil.");

        string cleaned = fullPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(cleaned))
            return new OperationResult(false, "Geçersiz istisna yolu.");

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, $"file remove-exclusion \"{cleaned}\"", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, $"'{cleaned}' yolu istisna listesinden kaldırıldı. Yeniden başlatma sonrasında geçerli olacaktır.", true, result.CombinedOutput)
            : new OperationResult(false, $"İstisna kaldırılamadı: {result.CombinedOutput}", false, result.CombinedOutput);
    }

    public async Task<OperationResult> RestartComputerAsync(CancellationToken cancellationToken = default)
    {
        ProcessExecutionResult result = await ProcessRunner.RunAsync(
            ShutdownPath,
            "/r /t 3 /c \"KrioPC koruma ayarlarının uygulanması için bilgisayar yeniden başlatılıyor.\"",
            15_000,
            cancellationToken);

        return result.ExitCode == 0
            ? new OperationResult(true, "Bilgisayar 3 saniye içinde yeniden başlatılacak.")
            : new OperationResult(false, $"Yeniden başlatma komutu gönderilemedi: {result.CombinedOutput}");
    }

    private static List<DriveProtectionInfo> EnumerateFixedDrives()
    {
        string systemDrive = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
        var list = new List<DriveProtectionInfo>();

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;

            string letter = drive.Name.TrimEnd('\\');
            list.Add(new DriveProtectionInfo
            {
                DriveLetter = letter,
                VolumeLabel = drive.VolumeLabel,
                FileSystem = drive.DriveFormat,
                TotalSizeGb = drive.TotalSize / 1_073_741_824.0,
                FreeSpaceGb = drive.AvailableFreeSpace / 1_073_741_824.0,
                IsSystemDrive = letter.Equals(systemDrive, StringComparison.OrdinalIgnoreCase)
            });
        }

        return list;
    }

    private static void ParseUwfConfig(string output, ProtectionOverview overview)
    {
        bool inNextSession = false;
        DriveProtectionInfo? activeDrive = null;

        string[] lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();

            if (line.Contains("Next Session Settings", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Sonraki Oturum", StringComparison.OrdinalIgnoreCase))
            {
                inNextSession = true;
                activeDrive = null;
                continue;
            }

            if (line.Contains("Current Session Settings", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Geçerli Oturum", StringComparison.OrdinalIgnoreCase))
            {
                inNextSession = false;
                activeDrive = null;
                continue;
            }

            // Filtre durumu
            if (line.StartsWith("Filter state:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Filtre durumu:", StringComparison.OrdinalIgnoreCase))
            {
                bool isOn = line.Contains("ON", StringComparison.OrdinalIgnoreCase) ||
                            line.Contains("AÇIK", StringComparison.OrdinalIgnoreCase);
                if (inNextSession)
                    overview.IsFilterEnabledNextBoot = isOn;
                else
                    overview.IsFilterEnabledCurrent = isOn;
                continue;
            }

            // Overlay ayarları (geçerli oturumdan veya yoksa sonrakinden oku)
            if (!inNextSession || overview.Overlay.MaxSizeMb == 1024)
            {
                if (line.StartsWith("Type:", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Tür:", StringComparison.OrdinalIgnoreCase))
                {
                    if (line.Contains("DISK", StringComparison.OrdinalIgnoreCase))
                        overview.Overlay.OverlayType = "Disk";
                    else if (line.Contains("RAM", StringComparison.OrdinalIgnoreCase))
                        overview.Overlay.OverlayType = "RAM";
                }
                else if (line.StartsWith("Maximum size:", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("En fazla boyut:", StringComparison.OrdinalIgnoreCase))
                {
                    int val = ExtractFirstInt(line);
                    if (val > 0) overview.Overlay.MaxSizeMb = val;
                }
                else if (line.StartsWith("Warning threshold:", StringComparison.OrdinalIgnoreCase))
                {
                    int val = ExtractFirstInt(line);
                    if (val > 0) overview.Overlay.WarningThresholdMb = val;
                }
                else if (line.StartsWith("Critical threshold:", StringComparison.OrdinalIgnoreCase))
                {
                    int val = ExtractFirstInt(line);
                    if (val > 0) overview.Overlay.CriticalThresholdMb = val;
                }
            }

            // Sürücü bloğu tespiti ("Volume <guid> [C:]")
            if (line.StartsWith("Volume ", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Birim ", StringComparison.OrdinalIgnoreCase))
            {
                Match match = ExtractDriveRegex().Match(line);
                if (match.Success)
                {
                    string letter = match.Groups[1].Value.ToUpperInvariant();
                    activeDrive = overview.Drives.FirstOrDefault(d =>
                        d.DriveLetter.Equals(letter, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    activeDrive = null;
                }
                continue;
            }

            if (activeDrive is not null &&
                (line.StartsWith("Volume state:", StringComparison.OrdinalIgnoreCase) ||
                 line.StartsWith("Birim durumu:", StringComparison.OrdinalIgnoreCase)))
            {
                bool isProtected = line.Contains("Protected", StringComparison.OrdinalIgnoreCase) &&
                                   !line.Contains("Unprotected", StringComparison.OrdinalIgnoreCase);

                if (!isProtected && line.Contains("Korumalı", StringComparison.OrdinalIgnoreCase))
                    isProtected = true;

                if (inNextSession)
                    activeDrive.IsProtectedNextBoot = isProtected;
                else
                    activeDrive.IsProtectedCurrent = isProtected;
            }
        }
    }

    private static void ParseExclusions(string driveLetter, string output, List<ExclusionItem> target)
    {
        bool capture = false;
        string[] lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Contains("Current Session", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Next Session", StringComparison.OrdinalIgnoreCase))
            {
                capture = true;
                continue;
            }

            if (capture && line.StartsWith('\\'))
            {
                if (!target.Any(x =>
                        x.Volume.Equals(driveLetter, StringComparison.OrdinalIgnoreCase) &&
                        x.Path.Equals(line, StringComparison.OrdinalIgnoreCase)))
                {
                    target.Add(new ExclusionItem { Volume = driveLetter, Path = line });
                }
            }
        }
    }

    private static int ExtractFirstInt(string text)
    {
        Match match = NumberRegex().Match(text);
        return match.Success && int.TryParse(match.Groups[1].Value, out int value) ? value : 0;
    }

    private static string NormalizeDriveLetter(string driveLetter)
    {
        string trimmed = driveLetter.Trim().TrimEnd('\\').ToUpperInvariant();
        if (trimmed.Length == 1 && char.IsLetter(trimmed[0]))
            return $"{trimmed}:";
        return trimmed;
    }

    private static string GetWindowsProductName()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string? product = key?.GetValue("ProductName")?.ToString();
            string? build = key?.GetValue("CurrentBuildNumber")?.ToString();
            if (!string.IsNullOrWhiteSpace(product))
            {
                // Windows 11'de kayıt defteri ProductName bazen Windows 10 olarak kalabiliyor; build >= 22000 ise düzelt
                if (int.TryParse(build, out int buildNum) && buildNum >= 22000)
                    product = product.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
                return product;
            }
        }
        catch
        {
            // Yok say
        }

        return Environment.OSVersion.VersionString;
    }
}
