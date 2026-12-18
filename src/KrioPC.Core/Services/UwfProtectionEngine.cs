using System.Text.RegularExpressions;
using KrioPC.Core.Localization;
using KrioPC.Core.Models;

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

    public async Task<ProtectionOverview> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        WindowsEditionInfo edition = WindowsEditionDetector.DetectCurrent();
        var overview = new ProtectionOverview
        {
            EngineMode = LocalizationService.Instance["EngineModeUwf"],
            IsUwfEngine = true,
            IsUwfInstalled = File.Exists(UwfMgrPath),
            WindowsCaption = edition.ProductName,
            Drives = EnumerateFixedDrives()
        };

        if (!overview.IsUwfInstalled)
            return overview;

        ProcessExecutionResult configResult = await ProcessRunner.RunAsync(UwfMgrPath, "get-config", 30_000, cancellationToken);
        if (configResult.ExitCode == 0)
        {
            UwfOutputParser.ParseConfig(configResult.StandardOutput, overview);
        }

        // Aktif oturumda önbellek tüketimini oku
        ProcessExecutionResult consumptionResult = await ProcessRunner.RunAsync(
            UwfMgrPath, "overlay get-consumption", 15_000, cancellationToken);
        if (consumptionResult.ExitCode == 0)
        {
            overview.Overlay.ConsumptionMb = UwfOutputParser.ExtractFirstInt(consumptionResult.StandardOutput);
        }

        ProcessExecutionResult availableResult = await ProcessRunner.RunAsync(
            UwfMgrPath, "overlay get-availablespace", 15_000, cancellationToken);
        if (availableResult.ExitCode == 0)
        {
            overview.Overlay.AvailableSpaceMb = UwfOutputParser.ExtractFirstInt(availableResult.StandardOutput);
        }

        // Korunan veya sonraki açılışta korunacak sürücülerin istisnalarını topla
        foreach (DriveProtectionInfo drive in overview.Drives.Where(d => d.IsProtectedCurrent || d.IsProtectedNextBoot))
        {
            ProcessExecutionResult exclResult = await ProcessRunner.RunAsync(
                UwfMgrPath, $"file get-exclusions {drive.DriveLetter}", 15_000, cancellationToken);
            if (exclResult.ExitCode == 0)
            {
                UwfOutputParser.ParseExclusions(drive.DriveLetter, exclResult.StandardOutput, overview.Exclusions);
            }
        }

        return overview;
    }

    public async Task<OperationResult> EnableUwfFeatureAsync(CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        if (File.Exists(UwfMgrPath))
            return new OperationResult(true, loc["OpUwfAlreadyEnabled"]);

        ProcessExecutionResult result = await ProcessRunner.RunAsync(
            DismPath,
            "/Online /Enable-Feature /FeatureName:Client-UnifiedWriteFilter /All /NoRestart",
            180_000,
            cancellationToken);

        if (result.ExitCode is 0 or 3010)
            return new OperationResult(true, loc["OpUwfEnabled"], RequiresRestart: true, RawOutput: result.CombinedOutput);

        return new OperationResult(false, loc["OpUwfEnableFailed"], RawOutput: result.CombinedOutput);
    }

    public async Task<OperationResult> EnableFilterAsync(CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, loc["OpUwfNotInstalled"]);

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, "filter enable", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, loc["OpUwfFilterEnabled"], true, result.CombinedOutput)
            : new OperationResult(false, loc.Format("OpUwfFilterEnableFailed", result.CombinedOutput), false, result.CombinedOutput);
    }

    public async Task<OperationResult> DisableFilterAsync(CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, loc["OpUwfNotInstalled"]);

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, "filter disable", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, loc["OpUwfFilterDisabled"], true, result.CombinedOutput)
            : new OperationResult(false, loc.Format("OpUwfFilterDisableFailed", result.CombinedOutput), false, result.CombinedOutput);
    }

    public async Task<OperationResult> ProtectDriveAsync(string driveLetter, CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        string normalized = NormalizeDriveLetter(driveLetter);
        if (!DriveLetterRegex().IsMatch(normalized))
            return new OperationResult(false, loc["OpInvalidDriveLetter"]);

        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, loc["OpUwfNotInstalled"]);

        await ProcessRunner.RunAsync(UwfMgrPath, "filter enable", 30_000, cancellationToken);

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, $"volume protect {normalized}", 30_000, cancellationToken);
        if (result.ExitCode == 0)
            return new OperationResult(true, loc.Format("OpUwfDriveProtected", normalized), true, result.CombinedOutput);

        string detail = string.IsNullOrWhiteSpace(result.CombinedOutput)
            ? $"0x{result.ExitCode:X8}"
            : result.CombinedOutput;
        return new OperationResult(false, loc.Format("OpUwfDriveProtectFailed", normalized, detail), false, detail);
    }

    public async Task<OperationResult> UnprotectDriveAsync(string driveLetter, CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        string normalized = NormalizeDriveLetter(driveLetter);
        if (!DriveLetterRegex().IsMatch(normalized))
            return new OperationResult(false, loc["OpInvalidDriveLetter"]);

        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, loc["OpUwfNotInstalled"]);

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, $"volume unprotect {normalized}", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, loc.Format("OpUwfDriveUnprotected", normalized), true, result.CombinedOutput)
            : new OperationResult(false, loc.Format("OpUwfDriveUnprotectFailed", normalized, result.CombinedOutput), false, result.CombinedOutput);
    }

    public async Task<OperationResult> ConfigureOverlayAsync(string overlayType, int maxSizeMb, CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, loc["OpUwfNotInstalled"]);

        string normalizedType = overlayType.Equals("Disk", StringComparison.OrdinalIgnoreCase) ? "Disk" : "RAM";
        int clampedSize = Math.Clamp(maxSizeMb, 512, 32768);

        ProcessExecutionResult typeRes = await ProcessRunner.RunAsync(UwfMgrPath, $"overlay set-type {normalizedType}", 30_000, cancellationToken);
        if (typeRes.ExitCode != 0)
            return new OperationResult(false, loc.Format("OpUwfOverlayFailed", typeRes.CombinedOutput), false, typeRes.CombinedOutput);

        ProcessExecutionResult sizeRes = await ProcessRunner.RunAsync(UwfMgrPath, $"overlay set-size {clampedSize}", 30_000, cancellationToken);
        if (sizeRes.ExitCode != 0)
            return new OperationResult(false, loc.Format("OpUwfOverlayFailed", sizeRes.CombinedOutput), false, sizeRes.CombinedOutput);

        return new OperationResult(true, loc.Format("OpUwfOverlayUpdated", normalizedType, clampedSize), RequiresRestart: true);
    }

    public async Task<OperationResult> AddExclusionAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, loc["OpUwfNotInstalled"]);

        string cleaned = fullPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Length < 3 || cleaned[1] != ':')
            return new OperationResult(false, loc["OpInvalidPath"]);

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, $"file add-exclusion \"{cleaned}\"", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, loc.Format("OpUwfExclAdded", cleaned), true, result.CombinedOutput)
            : new OperationResult(false, loc.Format("OpUwfExclAddFailed", result.CombinedOutput), false, result.CombinedOutput);
    }

    public async Task<OperationResult> RemoveExclusionAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        if (!File.Exists(UwfMgrPath))
            return new OperationResult(false, loc["OpUwfNotInstalled"]);

        string cleaned = fullPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(cleaned))
            return new OperationResult(false, loc["OpInvalidPath"]);

        ProcessExecutionResult result = await ProcessRunner.RunAsync(UwfMgrPath, $"file remove-exclusion \"{cleaned}\"", 30_000, cancellationToken);
        return result.ExitCode == 0
            ? new OperationResult(true, loc.Format("OpUwfExclRemoved", cleaned), true, result.CombinedOutput)
            : new OperationResult(false, loc.Format("OpUwfExclRemoveFailed", result.CombinedOutput), false, result.CombinedOutput);
    }

    public async Task<OperationResult> RestartComputerAsync(CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        ProcessExecutionResult result = await ProcessRunner.RunAsync(
            ShutdownPath,
            "/r /t 3 /c \"KrioPC\"",
            15_000,
            cancellationToken);

        return result.ExitCode == 0
            ? new OperationResult(true, loc["OpRestartScheduled"])
            : new OperationResult(false, loc.Format("OpRestartFailed", result.CombinedOutput));
    }

    private static List<DriveProtectionInfo> EnumerateFixedDrives()
    {
        string systemDrive = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
        var list = new List<DriveProtectionInfo>();

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if ((drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.CDRom) || !drive.IsReady)
                continue;

            string letter = drive.Name.TrimEnd('\\');
            bool canProtect = DriveProtectionInfo.IsProtectableDrive(drive.DriveType, drive.DriveFormat, drive.VolumeLabel);
            list.Add(new DriveProtectionInfo
            {
                DriveLetter = letter,
                VolumeLabel = drive.VolumeLabel,
                FileSystem = drive.DriveFormat,
                TotalSizeGb = drive.TotalSize / 1_073_741_824.0,
                FreeSpaceGb = drive.AvailableFreeSpace / 1_073_741_824.0,
                IsSystemDrive = letter.Equals(systemDrive, StringComparison.OrdinalIgnoreCase),
                CanProtect = canProtect
            });
        }

        return list;
    }

    private static string NormalizeDriveLetter(string driveLetter)
    {
        string trimmed = driveLetter.Trim().TrimEnd('\\').ToUpperInvariant();
        if (trimmed.Length == 1 && char.IsLetter(trimmed[0]))
            return $"{trimmed}:";
        return trimmed;
    }
}
