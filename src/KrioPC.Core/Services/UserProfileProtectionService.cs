using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace KrioPC.Core.Services;

/// <summary>
/// Windows kullanıcı profillerini (SID + Profil Klasörü) keşfeder ve
/// masaüstü arka planı, tema, görev çubuğu, başlat menüsü, fare/klavye ve diğer tüm
/// Windows kullanıcı ayarlarını tutan kayıt defteri yığınlarını (NTUSER.DAT, UsrClass.dat)
/// yedekleyip açılış/kapanışta geri yükler.
/// </summary>
public sealed class UserProfileProtectionService
{
    private const string ProfileListKeyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
    private const string TempHiveKeyName = "KrioPC_BaselineTmp";

    private static readonly string[] PriorityProfileSubFolders =
    [
        @"AppData\Roaming\Microsoft\Windows\Themes",
        @"AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned",
        @"AppData\Roaming\Microsoft\Windows\Start Menu",
        "Desktop"
    ];

    private static readonly string[] StandardProfileSubFolders =
    [
        "Documents",
        "Downloads",
        "Pictures",
        "Videos",
        "Music",
        "Favorites"
    ];

    /// <summary>
    /// Hızlı otomatik oturum açma (Auto-Logon) nedeniyle NTUSER.DAT erken kilitlendiyse
    /// canlı HKU\&lt;SID&gt; üzerine geri uygulanacak kritik Windows ayar anahtarları.
    /// </summary>
    private static readonly string[] LiveFallbackSubKeys =
    [
        @"Control Panel\Desktop",
        @"Control Panel\Colors",
        @"Control Panel\Cursors",
        @"Control Panel\Mouse",
        @"Control Panel\Keyboard",
        @"Control Panel\Accessibility",
        @"Software\Microsoft\Windows\CurrentVersion\Themes",
        @"Software\Microsoft\Windows\DWM",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband",
        @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
        @"Software\Microsoft\Windows\CurrentVersion\Run"
    ];

    private static readonly string[] ClearBeforeCopySubKeys =
    [
        @"Software\Microsoft\Windows\CurrentVersion\Run",
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers",
        @"Software\Microsoft\Windows\CurrentVersion\Themes"
    ];

    private readonly string _hivesRoot;

    public UserProfileProtectionService(string baselineRoot)
    {
        _hivesRoot = Path.Combine(baselineRoot, "RegistryHives");
    }

    public sealed record UserProfileEntry(string Sid, string ProfilePath);

    private sealed class ProfileSnapshotMetadata
    {
        public string Sid { get; set; } = string.Empty;
        public string ProfilePath { get; set; } = string.Empty;
        public string? WallpaperSourcePath { get; set; }
        public string? WallpaperBackupFileName { get; set; }
        public DateTime CapturedUtc { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// Bilgisayardaki tüm gerçek kullanıcı profillerini (S-1-5-21-...) keşfeder.
    /// </summary>
    public static List<UserProfileEntry> DiscoverRealUserProfiles()
    {
        var profiles = new List<UserProfileEntry>();
        try
        {
            using RegistryKey? profileList = Registry.LocalMachine.OpenSubKey(ProfileListKeyPath);
            if (profileList is null)
                return profiles;

            foreach (string sid in profileList.GetSubKeyNames())
            {
                if (!sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase))
                    continue;

                using RegistryKey? sub = profileList.OpenSubKey(sid);
                string? rawPath = sub?.GetValue("ProfileImagePath")?.ToString();
                if (string.IsNullOrWhiteSpace(rawPath))
                    continue;

                string expanded = Environment.ExpandEnvironmentVariables(rawPath).TrimEnd('\\');
                if (!Directory.Exists(expanded))
                    continue;

                if (!File.Exists(Path.Combine(expanded, "NTUSER.DAT")))
                    continue;

                profiles.Add(new UserProfileEntry(sid, expanded));
            }
        }
        catch
        {
            // Kayıt defteri okunamazsa boş liste dön
        }

        return profiles;
    }

    /// <summary>
    /// Tüm kullanıcı profilleri için öncelikli (Themes, Taskbar, Start Menu, Desktop) ve standart klasörleri döner.
    /// </summary>
    public static (List<string> PriorityFolders, List<string> StandardFolders) GetDefaultSystemProtectedFolders()
    {
        var priority = new List<string>();
        var standard = new List<string>();

        string commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        if (!string.IsNullOrWhiteSpace(commonDesktop) && Directory.Exists(commonDesktop))
            AddUnique(priority, commonDesktop);

        List<UserProfileEntry> profiles = DiscoverRealUserProfiles();
        foreach (UserProfileEntry profile in profiles)
        {
            foreach (string rel in PriorityProfileSubFolders)
            {
                string full = Path.Combine(profile.ProfilePath, rel);
                if (Directory.Exists(full))
                    AddUnique(priority, full);
            }

            foreach (string rel in StandardProfileSubFolders)
            {
                string full = Path.Combine(profile.ProfilePath, rel);
                if (Directory.Exists(full))
                    AddUnique(standard, full);
            }
        }

        // Fallback: profil listesi boşsa geçerli kullanıcının klasörlerini ekle
        if (profiles.Count == 0)
        {
            string[] fallback =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            ];
            foreach (string folder in fallback)
            {
                if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                    AddUnique(priority, folder);
            }
        }

        return (priority, standard);
    }

    /// <summary>
    /// Tüm kullanıcı profillerinin NTUSER.DAT, UsrClass.dat ve özel duvar kağıdı kaynağını yedekler.
    /// Yüklü profiller için native "reg.exe save" (RegSaveKeyEx) kullanılır; yüksüz profiller doğrudan kopyalanır.
    /// </summary>
    public int CaptureAllProfiles(CancellationToken cancellationToken = default)
    {
        return CaptureProfiles(DiscoverRealUserProfiles(), cancellationToken);
    }

    public int CaptureProfiles(IEnumerable<UserProfileEntry> profiles, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_hivesRoot);
        int captured = 0;

        foreach (UserProfileEntry profile in profiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(profile.ProfilePath))
                continue;

            string snapDir = Path.Combine(_hivesRoot, SanitizeKey(profile.Sid));
            Directory.CreateDirectory(snapDir);

            bool ntUserOk = CaptureSingleHive(
                registryHivePath: $@"HKU\{profile.Sid}",
                sourceFilePath: Path.Combine(profile.ProfilePath, "NTUSER.DAT"),
                targetFilePath: Path.Combine(snapDir, "NTUSER.DAT"),
                isLoaded: IsUserHiveLoaded(profile.Sid));

            CaptureSingleHive(
                registryHivePath: $@"HKU\{profile.Sid}_Classes",
                sourceFilePath: Path.Combine(profile.ProfilePath, @"AppData\Local\Microsoft\Windows\UsrClass.dat"),
                targetFilePath: Path.Combine(snapDir, "UsrClass.dat"),
                isLoaded: IsUserHiveLoaded($"{profile.Sid}_Classes"));

            var meta = new ProfileSnapshotMetadata
            {
                Sid = profile.Sid,
                ProfilePath = profile.ProfilePath,
                CapturedUtc = DateTime.UtcNow
            };

            CaptureExternalWallpaperIfAny(profile.Sid, snapDir, meta);

            try
            {
                string metaPath = Path.Combine(snapDir, "profile_meta.json");
                File.WriteAllText(metaPath, JsonSerializer.Serialize(meta));
            }
            catch
            {
                // Meta yazılamazsa devam et
            }

            if (ntUserOk)
                captured++;
        }

        return captured;
    }

    /// <summary>
    /// Yedeklenen tüm kullanıcı kayıt defteri yığınlarını (NTUSER.DAT, UsrClass.dat) ve
    /// duvar kağıdı kaynak dosyasını geri yükler.
    /// </summary>
    public int RestoreAllProfiles(IReadOnlyList<string> exclusions, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_hivesRoot))
            return 0;

        int restored = 0;

        foreach (string snapDir in Directory.EnumerateDirectories(_hivesRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string metaPath = Path.Combine(snapDir, "profile_meta.json");
            if (!File.Exists(metaPath))
                continue;

            ProfileSnapshotMetadata? meta;
            try
            {
                meta = JsonSerializer.Deserialize<ProfileSnapshotMetadata>(File.ReadAllText(metaPath));
            }
            catch
            {
                continue;
            }

            if (meta is null || string.IsNullOrWhiteSpace(meta.ProfilePath) || !Directory.Exists(meta.ProfilePath))
                continue;

            // 1. Harici duvar kağıdı kaynağı yedeklendiyse geri yükle
            if (!string.IsNullOrWhiteSpace(meta.WallpaperSourcePath) &&
                !string.IsNullOrWhiteSpace(meta.WallpaperBackupFileName) &&
                !IsExcludedPath(meta.WallpaperSourcePath, exclusions))
            {
                string backupWallpaper = Path.Combine(snapDir, meta.WallpaperBackupFileName);
                if (File.Exists(backupWallpaper))
                {
                    try
                    {
                        string? parent = Path.GetDirectoryName(meta.WallpaperSourcePath);
                        if (!string.IsNullOrWhiteSpace(parent))
                            Directory.CreateDirectory(parent);

                        if (File.Exists(meta.WallpaperSourcePath))
                            File.SetAttributes(meta.WallpaperSourcePath, FileAttributes.Normal);

                        File.Copy(backupWallpaper, meta.WallpaperSourcePath, overwrite: true);
                        restored++;
                    }
                    catch
                    {
                        // Kilitli veya erişilemeyen dosya varsa atla
                    }
                }
            }

            // 2. NTUSER.DAT geri yükle (oturum kapalıysa tam dosya değişimi; açıksa canlı anahtar geri yükleme)
            string snapNtUser = Path.Combine(snapDir, "NTUSER.DAT");
            string targetNtUser = Path.Combine(meta.ProfilePath, "NTUSER.DAT");
            if (File.Exists(snapNtUser))
            {
                if (!IsUserHiveLoaded(meta.Sid) && TryReplaceHiveFile(snapNtUser, targetNtUser))
                {
                    restored++;
                }
                else if (IsUserHiveLoaded(meta.Sid))
                {
                    restored += RestoreLiveUserSettingsFromSnapshot(snapNtUser, meta.Sid);
                }
            }

            // 3. UsrClass.dat geri yükle (oturum kapalıysa tam dosya değişimi)
            string snapUsrClass = Path.Combine(snapDir, "UsrClass.dat");
            string targetUsrClass = Path.Combine(meta.ProfilePath, @"AppData\Local\Microsoft\Windows\UsrClass.dat");
            if (File.Exists(snapUsrClass) && !IsUserHiveLoaded($"{meta.Sid}_Classes"))
            {
                if (TryReplaceHiveFile(snapUsrClass, targetUsrClass))
                    restored++;
            }
        }

        return restored;
    }

    /// <summary>
    /// Yüklü veya yüksüz bir kayıt defteri yığınını güvenli şekilde yedekler.
    /// </summary>
    internal static bool CaptureSingleHive(string registryHivePath, string sourceFilePath, string targetFilePath, bool isLoaded)
    {
        string tmpTarget = targetFilePath + ".tmp";
        try
        {
            if (File.Exists(tmpTarget))
            {
                File.SetAttributes(tmpTarget, FileAttributes.Normal);
                File.Delete(tmpTarget);
            }

            if (isLoaded)
            {
                int exitCode = RunRegExe($"save \"{registryHivePath}\" \"{tmpTarget}\" /y", timeoutMs: 20_000);
                if (exitCode == 0 && File.Exists(tmpTarget) && new FileInfo(tmpTarget).Length > 0)
                {
                    if (File.Exists(targetFilePath))
                        File.SetAttributes(targetFilePath, FileAttributes.Normal);
                    File.Move(tmpTarget, targetFilePath, overwrite: true);
                    return true;
                }
            }

            if (File.Exists(sourceFilePath))
            {
                File.Copy(sourceFilePath, tmpTarget, overwrite: true);
                if (File.Exists(targetFilePath))
                    File.SetAttributes(targetFilePath, FileAttributes.Normal);
                File.Move(tmpTarget, targetFilePath, overwrite: true);
                return true;
            }
        }
        catch
        {
            try
            {
                if (File.Exists(tmpTarget))
                    File.Delete(tmpTarget);
            }
            catch { /* yok say */ }
        }

        return false;
    }

    /// <summary>
    /// Yüksüz bir kayıt defteri yığın dosyasını (NTUSER.DAT / UsrClass.dat) işlem günlüklerini temizleyerek
    /// temiz referans kopyasıyla atomik olarak değiştirir.
    /// </summary>
    internal static bool TryReplaceHiveFile(string snapshotHivePath, string targetHivePath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(targetHivePath);
            string baseName = Path.GetFileName(targetHivePath);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return false;

            // Eski işlem günlüklerini (LOG1, LOG2, regtrans-ms, TM.blf) temizle ki Windows eski değişiklikleri tekrar oynatmasın
            foreach (string logFile in Directory.EnumerateFiles(dir, baseName + "*"))
            {
                string fileName = Path.GetFileName(logFile);
                if (fileName.Equals(baseName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (fileName.EndsWith(".LOG", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".LOG1", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".LOG2", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".regtrans-ms", StringComparison.OrdinalIgnoreCase) ||
                    fileName.EndsWith(".blf", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        File.SetAttributes(logFile, FileAttributes.Normal);
                        File.Delete(logFile);
                    }
                    catch
                    {
                        // Kilitliyse yığın da kilitlidir
                    }
                }
            }

            if (File.Exists(targetHivePath))
                File.SetAttributes(targetHivePath, FileAttributes.Normal);

            File.Copy(snapshotHivePath, targetHivePath, overwrite: true);
            File.SetAttributes(targetHivePath, FileAttributes.Hidden | FileAttributes.System);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Oturum zaten açıksa (hızlı Auto-Logon durumunda) referans NTUSER.DAT geçici anahtara bağlanır
    /// ve duvar kağıdı, tema, görev çubuğu, başlangıç uygulamaları gibi kritik Windows ayarları canlı HKU\&lt;SID&gt; üzerine uygulanır.
    /// </summary>
    private static int RestoreLiveUserSettingsFromSnapshot(string snapshotNtUserPath, string sid)
    {
        int restoredKeys = 0;
        string tempKey = $@"HKLM\{TempHiveKeyName}";

        // Önceki bir çalışmadan kalma geçici bağ varsa temizle
        RunRegExe($"unload \"{tempKey}\"", timeoutMs: 5_000);

        int loadCode = RunRegExe($"load \"{tempKey}\" \"{snapshotNtUserPath}\"", timeoutMs: 10_000);
        if (loadCode != 0)
            return 0;

        try
        {
            foreach (string subKey in LiveFallbackSubKeys)
            {
                string src = $@"{tempKey}\{subKey}";
                string dst = $@"HKU\{sid}\{subKey}";

                // Kaynakta anahtar yoksa atla
                if (RunRegExe($"query \"{src}\"", timeoutMs: 5_000) != 0)
                    continue;

                if (ClearBeforeCopySubKeys.Contains(subKey, StringComparer.OrdinalIgnoreCase))
                {
                    RunRegExe($"delete \"{dst}\" /f", timeoutMs: 5_000);
                }

                if (RunRegExe($"copy \"{src}\" \"{dst}\" /s /f", timeoutMs: 8_000) == 0)
                    restoredKeys++;
            }
        }
        finally
        {
            RunRegExe($"unload \"{tempKey}\"", timeoutMs: 5_000);
        }

        return restoredKeys;
    }

    private static void CaptureExternalWallpaperIfAny(string sid, string snapDir, ProfileSnapshotMetadata meta)
    {
        try
        {
            using RegistryKey? desktopKey = Registry.Users.OpenSubKey($@"{sid}\Control Panel\Desktop");
            string? wallpaperPath = desktopKey?.GetValue("Wallpaper")?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(wallpaperPath) || !File.Exists(wallpaperPath))
                return;

            string ext = Path.GetExtension(wallpaperPath);
            if (string.IsNullOrWhiteSpace(ext))
                ext = ".jpg";

            string backupName = "WallpaperBackup" + ext;
            string backupTarget = Path.Combine(snapDir, backupName);
            File.Copy(wallpaperPath, backupTarget, overwrite: true);

            meta.WallpaperSourcePath = wallpaperPath;
            meta.WallpaperBackupFileName = backupName;
        }
        catch
        {
            // Duvar kağıdı okunamazsa sessizce atla
        }
    }

    private static bool IsUserHiveLoaded(string subKeyName)
    {
        try
        {
            using RegistryKey? key = Registry.Users.OpenSubKey(subKeyName);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    private static int RunRegExe(string arguments, int timeoutMs)
    {
        try
        {
            string regExe = Path.Combine(Environment.SystemDirectory, "reg.exe");
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = regExe,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });

            if (proc is null)
                return -1;

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* yok say */ }
                return -1;
            }

            return proc.ExitCode;
        }
        catch
        {
            return -1;
        }
    }

    private static string SanitizeKey(string sid)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        return new string(sid.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    private static void AddUnique(List<string> list, string path)
    {
        if (!list.Contains(path, StringComparer.OrdinalIgnoreCase))
            list.Add(path);
    }

    private static bool IsExcludedPath(string path, IReadOnlyList<string> exclusions)
    {
        foreach (string excl in exclusions)
        {
            if (string.IsNullOrWhiteSpace(excl))
                continue;

            string normalized = excl.TrimEnd('\\');
            if (path.Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(normalized + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
