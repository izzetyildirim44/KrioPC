using KrioPC.Core.Localization;

namespace KrioPC.Core.Models;

/// <summary>
/// Bir yerel disk sürücüsünün mevcut ve sonraki oturum koruma bilgilerini temsil eder.
/// </summary>
public sealed class DriveProtectionInfo
{
    public string DriveLetter { get; set; } = string.Empty;
    public string VolumeLabel { get; set; } = string.Empty;
    public string FileSystem { get; set; } = string.Empty;
    public double TotalSizeGb { get; set; }
    public double FreeSpaceGb { get; set; }
    public bool IsSystemDrive { get; set; }
    public bool CanProtect { get; set; } = true;
    public bool IsProtectedCurrent { get; set; }
    public bool IsProtectedNextBoot { get; set; }

    private static readonly string[] LocalFileSystems = ["NTFS", "FAT32", "FAT", "EXFAT", "REFS"];
    private static readonly string[] CloudOrOpticalKeywords =
    [
        "google drive", "onedrive", "dropbox", "icloud", "yandex", "pcloud",
        "mega", "box drive", "nextcloud", "owncloud", "airlivedrive", "raidrive",
        "cloud drive", "drivefs", "cd-rom", "dvd", "bd-rom"
    ];

    public static bool IsProtectableDrive(DriveType driveType, string? fileSystem, string? volumeLabel)
    {
        if (driveType is DriveType.CDRom or DriveType.Network or DriveType.Ram or DriveType.Unknown or DriveType.NoRootDirectory)
            return false;

        string fs = (fileSystem ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(fs))
            return false;

        if (fs.Equals("CDFS", StringComparison.OrdinalIgnoreCase) || fs.Equals("UDF", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!LocalFileSystems.Any(x => x.Equals(fs, StringComparison.OrdinalIgnoreCase)))
            return false;

        string label = (volumeLabel ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(label) &&
            CloudOrOpticalKeywords.Any(k => label.Contains(k, StringComparison.OrdinalIgnoreCase)))
            return false;

        return true;
    }

    public string DisplayName => string.IsNullOrWhiteSpace(VolumeLabel)
        ? LocalizationService.Instance.Format("DriveLocalDisk", DriveLetter)
        : $"{VolumeLabel} ({DriveLetter})";

    public string CapacityText => LocalizationService.Instance.Format("DriveCapacity", FreeSpaceGb, TotalSizeGb);

    public string StatusText
    {
        get
        {
            var loc = LocalizationService.Instance;
            if (!CanProtect)
                return loc["DriveStatusUnsupported"];
            if (IsProtectedCurrent && IsProtectedNextBoot)
                return loc["DriveStatusProtected"];
            if (!IsProtectedCurrent && IsProtectedNextBoot)
                return loc["DriveStatusPendingProtect"];
            if (IsProtectedCurrent && !IsProtectedNextBoot)
                return loc["DriveStatusPendingUnprotect"];
            return loc["DriveStatusUnprotected"];
        }
    }

    public bool HasPendingChange => IsProtectedCurrent != IsProtectedNextBoot;
}

/// <summary>
/// UWF yazma önbelleği (overlay) kullanım durumunu temsil eder.
/// </summary>
public sealed class OverlayStatus
{
    public string OverlayType { get; set; } = "RAM";
    public int MaxSizeMb { get; set; } = 1024;
    public int ConsumptionMb { get; set; }
    public int AvailableSpaceMb { get; set; }
    public int WarningThresholdMb { get; set; } = 512;
    public int CriticalThresholdMb { get; set; } = 1024;

    public double UsagePercentage => MaxSizeMb > 0
        ? Math.Clamp((double)ConsumptionMb / MaxSizeMb * 100.0, 0.0, 100.0)
        : 0.0;

    public string SummaryText => LocalizationService.Instance.Format("OverlaySummaryFormat", ConsumptionMb, MaxSizeMb, OverlayType);
}

/// <summary>
/// Korumadan hariç tutulan dosya veya klasör bilgisini temsil eder.
/// </summary>
public sealed class ExclusionItem
{
    public string Volume { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;

    public string FullPath => string.IsNullOrWhiteSpace(Volume)
        ? Path
        : $"{Volume.TrimEnd('\\')}{Path}";
}

/// <summary>
/// Sistemin genel UWF ve sürücü koruma özetini taşır.
/// </summary>
public sealed class ProtectionOverview
{
    public string EngineMode { get; set; } = LocalizationService.Instance["EngineModeUwf"];
    public bool IsUwfEngine { get; set; } = true;
    public bool IsUwfInstalled { get; set; }
    public bool IsFilterEnabledCurrent { get; set; }
    public bool IsFilterEnabledNextBoot { get; set; }
    public string WindowsCaption { get; set; } = string.Empty;
    public OverlayStatus Overlay { get; set; } = new();
    public List<DriveProtectionInfo> Drives { get; set; } = [];
    public List<ExclusionItem> Exclusions { get; set; } = [];

    public bool IsRestartRequired =>
        IsFilterEnabledCurrent != IsFilterEnabledNextBoot ||
        Drives.Any(d => d.HasPendingChange);

    public string OverallStatusText
    {
        get
        {
            var loc = LocalizationService.Instance;
            if (IsUwfEngine && !IsUwfInstalled)
                return loc["OverviewUwfNotInstalled"];
            if (IsFilterEnabledCurrent && IsFilterEnabledNextBoot)
                return loc["OverviewProtected"];
            if (!IsFilterEnabledCurrent && IsFilterEnabledNextBoot)
                return loc["OverviewPendingProtect"];
            if (IsFilterEnabledCurrent && !IsFilterEnabledNextBoot)
                return loc["OverviewPendingUnprotect"];
            return loc["OverviewUnprotected"];
        }
    }
}

/// <summary>
/// Koruma motoru işlemlerinin sonucunu temsil eder.
/// </summary>
public sealed record OperationResult(
    bool Success,
    string Message,
    bool RequiresRestart = false,
    string RawOutput = "");

/// <summary>
/// Haftalık otomatik bakım ve güncelleme takvimi.
/// </summary>
public sealed class MaintenanceSchedule
{
    public bool Enabled { get; set; }
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Friday;
    public string StartTime { get; set; } = "17:00";
    public int DurationMinutes { get; set; } = 60;
}

/// <summary>
/// KrioPC yerel yapılandırma ayarları.
/// </summary>
public sealed class KrioSettings
{
    public string? PasswordHash { get; set; }
    public string? PasswordSalt { get; set; }
    public int PreferredOverlaySizeMb { get; set; } = 2048;
    public string PreferredOverlayType { get; set; } = "RAM";
    public bool SmartShieldEnabled { get; set; }
    public List<string> SmartShieldProtectedDrives { get; set; } = [];
    public List<string> SmartShieldProtectedFolders { get; set; } = [];
    public List<string> SmartShieldExclusions { get; set; } = [];
    public bool LanAgentEnabled { get; set; }
    public string LanSharedSecret { get; set; } = string.Empty;
    public int LanAgentPort { get; set; } = 47470;
    public List<string> SavedLabHosts { get; set; } = [];
    public Dictionary<string, string> SavedLabMacs { get; set; } = [];
    public Dictionary<string, string> SavedLabGroups { get; set; } = [];
    public bool PendingOneTimeRefreeze { get; set; }
    public MaintenanceSchedule Maintenance { get; set; } = new();
    public bool AutoShutdownEnabled { get; set; }
    public string AutoShutdownTime { get; set; } = "17:30";
    public string LanguageCode { get; set; } = "en";
    public string UpdateManifestUrl { get; set; } = "https://evrakhane.com.tr/kriopc/version.json";
    public string? LicenseKey { get; set; }
    public DateTime? TrialStartedUtc { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;

    public bool HasPassword =>
        !string.IsNullOrWhiteSpace(PasswordHash) &&
        !string.IsNullOrWhiteSpace(PasswordSalt);
}
