using KrioPC.Core.Localization;
using KrioPC.Core.Models;

namespace KrioPC.Core.Services;

/// <summary>
/// Windows 10/11 Home ve standart Pro sürümleri için Akıllı Kalkan koruma motoru.
/// Seçilen klasörlerin ve kullanıcı profili alanlarının temiz referans görüntüsünü (baseline) alır
/// ve bilgisayar yeniden başlatıldığında (KrioPC.Service aracılığıyla) değişiklikleri geri alır.
/// </summary>
public sealed class SmartShieldEngine : IProtectionEngine
{
    private static readonly EnumerationOptions SafeEnumerateOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    private static readonly EnumerationOptions SafeRecursiveEnumerateOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    private readonly SettingsService _settingsService;
    private readonly string _baselineRoot;
    private readonly bool _includeSystemUserProfiles;
    private readonly UserProfileProtectionService _profileService;

    public SmartShieldEngine(
        SettingsService settingsService,
        string? customBaselineRoot = null,
        bool? includeSystemUserProfiles = null)
    {
        _settingsService = settingsService;
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        _baselineRoot = customBaselineRoot ?? Path.Combine(programData, "KrioPC", "Baseline");
        _includeSystemUserProfiles = includeSystemUserProfiles ?? (customBaselineRoot is null);
        _profileService = new UserProfileProtectionService(_baselineRoot);
    }

    public Task<ProtectionOverview> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        KrioSettings settings = _settingsService.Load();
        WindowsEditionInfo edition = WindowsEditionDetector.DetectCurrent();
        List<DriveProtectionInfo> drives = EnumerateFixedDrives(settings);

        var exclusions = settings.SmartShieldExclusions
            .Select(p =>
            {
                string volume = p.Length >= 2 && p[1] == ':' ? p[..2].ToUpperInvariant() : string.Empty;
                string rel = p.Length > 2 && p[1] == ':' ? p[2..] : p;
                return new ExclusionItem { Volume = volume, Path = rel };
            })
            .ToList();

        long baselineBytes = CalculateDirectorySize(_baselineRoot);
        int baselineMb = (int)(baselineBytes / (1024 * 1024));

        var loc = LocalizationService.Instance;
        var overview = new ProtectionOverview
        {
            EngineMode = loc["EngineModeSmartShield"],
            IsUwfEngine = false,
            IsUwfInstalled = true, // Akıllı Kalkan ek Windows özelliği gerektirmez
            IsFilterEnabledCurrent = settings.SmartShieldEnabled,
            IsFilterEnabledNextBoot = settings.SmartShieldEnabled,
            WindowsCaption = edition.ProductName,
            Drives = drives,
            Exclusions = exclusions,
            Overlay = new OverlayStatus
            {
                OverlayType = loc["OverlayTypeDiskRef"],
                MaxSizeMb = Math.Max(settings.PreferredOverlaySizeMb, Math.Max(512, baselineMb)),
                ConsumptionMb = baselineMb,
                AvailableSpaceMb = Math.Max(0, settings.PreferredOverlaySizeMb - baselineMb)
            }
        };

        return Task.FromResult(overview);
    }

    public Task<OperationResult> EnableUwfFeatureAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new OperationResult(
            true,
            LocalizationService.Instance["OpSmartShieldNoUwfNeeded"]));
    }

    public async Task<OperationResult> EnableFilterAsync(CancellationToken cancellationToken = default)
    {
        var loc = LocalizationService.Instance;
        KrioSettings settings = _settingsService.Load();
        if (settings.SmartShieldProtectedDrives.Count == 0)
        {
            string sysDrive = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
            settings.SmartShieldProtectedDrives.Add(sysDrive);
        }

        EnsureDefaultProtectedFolders(settings);

        try
        {
            await Task.Run(() => CaptureBaseline(settings, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new OperationResult(
                false,
                loc.Format("OpSmartShieldBaselineErr", ex.Message));
        }

        settings.SmartShieldEnabled = true;
        _settingsService.Save(settings);

        // Masaüstü gelmeden önce (ONSTART, SYSTEM yetkisiyle) geri yükleme görevini otomatik kur
        string serviceExe = Path.Combine(AppContext.BaseDirectory, "KrioPC.Service.exe");
        if (File.Exists(serviceExe))
        {
            ProcessExecutionResult installResult = await ProcessRunner.RunAsync(serviceExe, "--install", 15_000, cancellationToken);
            if (installResult.ExitCode != 0)
            {
                return new OperationResult(
                    true,
                    loc.Format("OpSmartShieldEnabledTaskWarn", installResult.CombinedOutput),
                    RequiresRestart: false);
            }
        }

        return new OperationResult(
            true,
            loc["OpSmartShieldEnabled"],
            RequiresRestart: false);
    }

    public Task<OperationResult> DisableFilterAsync(CancellationToken cancellationToken = default)
    {
        KrioSettings settings = _settingsService.Load();
        settings.SmartShieldEnabled = false;
        _settingsService.Save(settings);

        return Task.FromResult(new OperationResult(
            true,
            LocalizationService.Instance["OpSmartShieldDisabled"]));
    }

    public Task<OperationResult> ProtectDriveAsync(string driveLetter, CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeDriveLetter(driveLetter);
        KrioSettings settings = _settingsService.Load();

        if (!settings.SmartShieldProtectedDrives.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            settings.SmartShieldProtectedDrives.Add(normalized);
            _settingsService.Save(settings);
        }

        return Task.FromResult(new OperationResult(
            true,
            LocalizationService.Instance.Format("OpSmartShieldDriveAdded", normalized)));
    }

    public Task<OperationResult> UnprotectDriveAsync(string driveLetter, CancellationToken cancellationToken = default)
    {
        string normalized = NormalizeDriveLetter(driveLetter);
        KrioSettings settings = _settingsService.Load();

        settings.SmartShieldProtectedDrives.RemoveAll(d => d.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        _settingsService.Save(settings);

        return Task.FromResult(new OperationResult(
            true,
            LocalizationService.Instance.Format("OpSmartShieldDriveRemoved", normalized)));
    }

    public Task<OperationResult> ConfigureOverlayAsync(string overlayType, int maxSizeMb, CancellationToken cancellationToken = default)
    {
        KrioSettings settings = _settingsService.Load();
        settings.PreferredOverlayType = overlayType;
        settings.PreferredOverlaySizeMb = Math.Clamp(maxSizeMb, 512, 32768);
        _settingsService.Save(settings);

        return Task.FromResult(new OperationResult(true, LocalizationService.Instance["OpSmartShieldOverlaySaved"]));
    }

    public Task<OperationResult> AddExclusionAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        string cleaned = fullPath.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned.Length < 3 || cleaned[1] != ':')
            return Task.FromResult(new OperationResult(false, LocalizationService.Instance["OpInvalidPath"]));

        KrioSettings settings = _settingsService.Load();
        if (!settings.SmartShieldExclusions.Contains(cleaned, StringComparer.OrdinalIgnoreCase))
        {
            settings.SmartShieldExclusions.Add(cleaned);
            _settingsService.Save(settings);
        }

        return Task.FromResult(new OperationResult(true, LocalizationService.Instance.Format("OpExclusionAdded", cleaned)));
    }

    public Task<OperationResult> RemoveExclusionAsync(string fullPath, CancellationToken cancellationToken = default)
    {
        string cleaned = fullPath.Trim().Trim('"');
        KrioSettings settings = _settingsService.Load();
        settings.SmartShieldExclusions.RemoveAll(p => p.Equals(cleaned, StringComparison.OrdinalIgnoreCase));
        _settingsService.Save(settings);

        return Task.FromResult(new OperationResult(true, LocalizationService.Instance.Format("OpExclusionRemoved", cleaned)));
    }

    public async Task<OperationResult> RestartComputerAsync(CancellationToken cancellationToken = default)
    {
        string shutdownPath = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
        ProcessExecutionResult result = await ProcessRunner.RunAsync(
            shutdownPath,
            "/r /t 3 /c \"KrioPC\"",
            15_000,
            cancellationToken);

        return result.ExitCode == 0
            ? new OperationResult(true, LocalizationService.Instance["OpRestartScheduled"])
            : new OperationResult(false, LocalizationService.Instance.Format("OpRestartFailed", result.CombinedOutput));
    }

    /// <summary>
    /// Bilgisayar açılışında ve kapanışında KrioPC.Service tarafından çağrılır;
    /// önce kayıt defteri yığınlarını (NTUSER.DAT, UsrClass.dat) ve duvar kağıdı/tema ayarlarını,
    /// ardından korunan tüm klasörleri temiz referansa döndürür.
    /// </summary>
    public int RestoreAllFromBaseline(CancellationToken cancellationToken = default)
    {
        KrioSettings settings = _settingsService.Load();
        if (!settings.SmartShieldEnabled)
            return 0;

        int restoredCount = 0;
        List<string> effectiveExclusions = BuildEffectiveExclusions(settings.SmartShieldExclusions);

        // 1. Öncelikli olarak kullanıcı kayıt defteri yığınlarını (masaüstü arka planı, tema, görev çubuğu, Windows ayarları) geri yükle
        if (_includeSystemUserProfiles)
        {
            restoredCount += _profileService.RestoreAllProfiles(effectiveExclusions, cancellationToken);
        }

        // 2. Korunan klasörleri temiz referansa döndür (öncelikli shell/tema klasörleri listenin başındadır)
        foreach (string folder in settings.SmartShieldProtectedFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsExcluded(folder, effectiveExclusions))
                continue;

            string snapshotDir = GetSnapshotPathFor(folder);
            if (!Directory.Exists(snapshotDir))
                continue;

            if (!Directory.Exists(folder))
            {
                try { Directory.CreateDirectory(folder); } catch { continue; }
            }

            restoredCount += SyncDirectory(snapshotDir, folder, effectiveExclusions, checkSourceForExclusions: false, cancellationToken);
        }

        return restoredCount;
    }

    /// <summary>
    /// Korunan klasörlerin ve kullanıcı kayıt defteri yığınlarının anlık temiz kopyasını (baseline) oluşturur.
    /// </summary>
    public void CaptureBaseline(KrioSettings settings, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_baselineRoot);
        List<string> effectiveExclusions = BuildEffectiveExclusions(settings.SmartShieldExclusions);

        // 1. Tüm gerçek kullanıcı profillerinin NTUSER.DAT, UsrClass.dat ve duvar kağıdı kaynağını yedekle
        if (_includeSystemUserProfiles)
        {
            _profileService.CaptureAllProfiles(cancellationToken);
        }

        // 2. Korunan klasörleri yedekle
        foreach (string folder in settings.SmartShieldProtectedFolders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(folder) || IsExcluded(folder, effectiveExclusions))
                continue;

            string snapshotDir = GetSnapshotPathFor(folder);
            SyncDirectory(folder, snapshotDir, effectiveExclusions, checkSourceForExclusions: true, cancellationToken);
        }
    }

    /// <summary>
    /// Kullanıcı istisnalarına ek olarak KrioPC'nin kendi kurulum ve veri klasörlerini
    /// koruma kalkanı geri yüklemesinden her zaman hariç tutar; böylece KrioPC güncellemeleri kalıcı kalır.
    /// </summary>
    private List<string> BuildEffectiveExclusions(IReadOnlyList<string> userExclusions)
    {
        var list = new List<string>(userExclusions.Count + 3);
        list.AddRange(userExclusions);

        string[] protectedSystemPaths =
        [
            AppContext.BaseDirectory.TrimEnd('\\'),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KrioPC"),
            _baselineRoot.TrimEnd('\\')
        ];

        foreach (string path in protectedSystemPaths)
        {
            if (!string.IsNullOrWhiteSpace(path) &&
                !list.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(path);
            }
        }

        return list;
    }

    private string GetSnapshotPathFor(string sourceFolder)
    {
        string safeKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(sourceFolder.ToUpperInvariant())))[..16];
        return Path.Combine(_baselineRoot, safeKey);
    }

    /// <summary>
    /// Hedef klasörü kaynak klasörle birebir eşitler (istisna yollarına dokunmaz).
    /// </summary>
    internal static int SyncDirectory(
        string sourceDir,
        string targetDir,
        IReadOnlyList<string> exclusions,
        bool checkSourceForExclusions = false,
        CancellationToken cancellationToken = default)
    {
        if (IsReparsePoint(sourceDir) || IsReparsePoint(targetDir))
            return 0;

        int changes = 0;
        try
        {
            Directory.CreateDirectory(targetDir);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return 0;
        }

        // 1. Hedefte olup kaynakta olmayan dosya ve klasörleri sil (istisnalar hariç)
        try
        {
            foreach (string targetFile in Directory.EnumerateFiles(targetDir, "*", SafeEnumerateOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string fileName = Path.GetFileName(targetFile);
                string expectedSource = Path.Combine(sourceDir, fileName);
                string exclusionCheckPath = checkSourceForExclusions ? expectedSource : targetFile;
                if (IsExcluded(exclusionCheckPath, exclusions))
                    continue;

                if (!File.Exists(expectedSource))
                {
                    try
                    {
                        File.SetAttributes(targetFile, FileAttributes.Normal);
                        File.Delete(targetFile);
                        changes++;
                    }
                    catch { /* kilitli dosya varsa atla */ }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            /* erişilemeyen hedef klasörü atla */
        }

        try
        {
            foreach (string targetSubDir in Directory.EnumerateDirectories(targetDir, "*", SafeEnumerateOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsReparsePoint(targetSubDir))
                    continue;

                string dirName = Path.GetFileName(targetSubDir);
                string expectedSource = Path.Combine(sourceDir, dirName);
                string exclusionCheckPath = checkSourceForExclusions ? expectedSource : targetSubDir;
                if (IsExcluded(exclusionCheckPath, exclusions))
                    continue;

                if (!Directory.Exists(expectedSource))
                {
                    try
                    {
                        ClearReadOnlyAttributesRecursive(targetSubDir);
                        Directory.Delete(targetSubDir, recursive: true);
                        changes++;
                    }
                    catch { /* kilitli klasör varsa atla */ }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            /* erişilemeyen hedef alt klasörünü atla */
        }

        // 2. Kaynaktaki dosyaları hedefe kopyala (yalnızca eksik veya değişmişse)
        try
        {
            foreach (string sourceFile in Directory.EnumerateFiles(sourceDir, "*", SafeEnumerateOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string fileName = Path.GetFileName(sourceFile);
                string targetFile = Path.Combine(targetDir, fileName);
                string exclusionCheckPath = checkSourceForExclusions ? sourceFile : targetFile;

                if (IsExcluded(exclusionCheckPath, exclusions))
                    continue;

                try
                {
                    var srcInfo = new FileInfo(sourceFile);
                    var dstInfo = new FileInfo(targetFile);

                    if (!dstInfo.Exists ||
                        srcInfo.Length != dstInfo.Length ||
                        srcInfo.LastWriteTimeUtc != dstInfo.LastWriteTimeUtc)
                    {
                        if (dstInfo.Exists)
                        {
                            try { File.SetAttributes(targetFile, FileAttributes.Normal); } catch { /* yok say */ }
                        }

                        File.Copy(sourceFile, targetFile, overwrite: true);
                        File.SetLastWriteTimeUtc(targetFile, srcInfo.LastWriteTimeUtc);
                        try
                        {
                            FileAttributes safeAttrs = srcInfo.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReadOnly | FileAttributes.Archive);
                            if (safeAttrs != 0)
                                File.SetAttributes(targetFile, safeAttrs);
                        }
                        catch { /* yok say */ }
                        changes++;
                    }
                }
                catch { /* erişim hatasında atla */ }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            /* erişilemeyen kaynak klasörünü atla */
        }

        // 3. Alt klasörleri özyinelemeli eşitle (kavşak noktaları / sembolik bağlar hariç)
        try
        {
            foreach (string sourceSubDir in Directory.EnumerateDirectories(sourceDir, "*", SafeEnumerateOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsReparsePoint(sourceSubDir))
                    continue;

                string dirName = Path.GetFileName(sourceSubDir);
                string targetSubDir = Path.Combine(targetDir, dirName);
                string exclusionCheckPath = checkSourceForExclusions ? sourceSubDir : targetSubDir;

                if (IsExcluded(exclusionCheckPath, exclusions))
                    continue;

                changes += SyncDirectory(sourceSubDir, targetSubDir, exclusions, checkSourceForExclusions, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            /* erişilemeyen kaynak alt klasörünü atla */
        }

        return changes;
    }

    private static bool IsReparsePoint(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsExcluded(string path, IReadOnlyList<string> exclusions)
    {
        foreach (string excl in exclusions)
        {
            if (string.IsNullOrWhiteSpace(excl))
                continue;

            string normalizedExcl = excl.TrimEnd('\\');
            if (path.Equals(normalizedExcl, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(normalizedExcl + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void ClearReadOnlyAttributesRecursive(string rootDir)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(rootDir, "*", SafeRecursiveEnumerateOptions))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { /* yok say */ }
            }
        }
        catch { /* yok say */ }
    }

    private void EnsureDefaultProtectedFolders(KrioSettings settings)
    {
        if (!_includeSystemUserProfiles)
        {
            if (settings.SmartShieldProtectedFolders.Count > 0)
                return;

            string[] defaults =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            ];

            foreach (string folder in defaults)
            {
                if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) &&
                    !settings.SmartShieldProtectedFolders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                {
                    settings.SmartShieldProtectedFolders.Add(folder);
                }
            }
            return;
        }

        // Tüm kullanıcı profillerinin öncelikli shell/tema/masaüstü klasörlerini listenin başına,
        // standart içerik klasörlerini ve mevcut özel klasörleri devamına yerleştir.
        var (priorityFolders, standardFolders) = UserProfileProtectionService.GetDefaultSystemProtectedFolders();
        var merged = new List<string>();

        void AddIfMissing(string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path) &&
                !merged.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                merged.Add(path);
            }
        }

        foreach (string p in priorityFolders) AddIfMissing(p);
        foreach (string existing in settings.SmartShieldProtectedFolders) AddIfMissing(existing);
        foreach (string s in standardFolders) AddIfMissing(s);

        settings.SmartShieldProtectedFolders = merged;
    }

    private static List<DriveProtectionInfo> EnumerateFixedDrives(KrioSettings settings)
    {
        string systemDrive = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:";
        var list = new List<DriveProtectionInfo>();

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if ((drive.DriveType != DriveType.Fixed && drive.DriveType != DriveType.CDRom) || !drive.IsReady)
                continue;

            string letter = drive.Name.TrimEnd('\\');
            bool canProtect = DriveProtectionInfo.IsProtectableDrive(drive.DriveType, drive.DriveFormat, drive.VolumeLabel);
            bool isProtected = canProtect && settings.SmartShieldProtectedDrives.Any(d => d.Equals(letter, StringComparison.OrdinalIgnoreCase));

            list.Add(new DriveProtectionInfo
            {
                DriveLetter = letter,
                VolumeLabel = drive.VolumeLabel,
                FileSystem = drive.DriveFormat,
                TotalSizeGb = drive.TotalSize / 1_073_741_824.0,
                FreeSpaceGb = drive.AvailableFreeSpace / 1_073_741_824.0,
                IsSystemDrive = letter.Equals(systemDrive, StringComparison.OrdinalIgnoreCase),
                CanProtect = canProtect,
                IsProtectedCurrent = settings.SmartShieldEnabled && isProtected,
                IsProtectedNextBoot = settings.SmartShieldEnabled && isProtected
            });
        }

        return list;
    }

    private static long CalculateDirectorySize(string path)
    {
        if (!Directory.Exists(path))
            return 0;

        long total = 0;
        try
        {
            foreach (string file in Directory.EnumerateFiles(path, "*", SafeRecursiveEnumerateOptions))
            {
                try { total += new FileInfo(file).Length; } catch { /* yok say */ }
            }
        }
        catch { /* yok say */ }

        return total;
    }

    private static string NormalizeDriveLetter(string driveLetter)
    {
        string trimmed = driveLetter.Trim().TrimEnd('\\').ToUpperInvariant();
        if (trimmed.Length == 1 && char.IsLetter(trimmed[0]))
            return $"{trimmed}:";
        return trimmed;
    }
}
