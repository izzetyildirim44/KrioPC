using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KrioPC.Core.Localization;

namespace KrioPC.Core.Services;

public sealed class UpdateManifest
{
    public string Version { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string PatchUrl { get; set; } = string.Empty;
    public string PatchSha256 { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string PublishedAt { get; set; } = string.Empty;

    public bool HasPatchPackage => !string.IsNullOrWhiteSpace(PatchUrl);
}

public sealed record UpdateCheckResult(
    bool Success,
    bool UpdateAvailable,
    string CurrentVersion,
    UpdateManifest? Latest,
    string Message);

/// <summary>
/// evrakhane.com.tr/kriopc/version.json üzerinden sürüm denetimi yapan,
/// öncelikle yalnızca değişen dosyaları güncelleyen (yerinde yama) ve SHA-256 doğrulayan servis.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string DefaultManifestUrl = "https://evrakhane.com.tr/kriopc/version.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;

    public UpdateService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("KrioPC-Updater/0.8");
    }

    public static Version GetCurrentVersion()
    {
        Version? v = Assembly.GetEntryAssembly()?.GetName().Version
                     ?? typeof(UpdateService).Assembly.GetName().Version;
        return v is not null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 8, 0);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string? manifestUrl = null,
        CancellationToken cancellationToken = default)
    {
        Version current = GetCurrentVersion();
        string url = string.IsNullOrWhiteSpace(manifestUrl) ? DefaultManifestUrl : manifestUrl.Trim();

        try
        {
            string json = await _httpClient.GetStringAsync(url, cancellationToken);
            UpdateManifest? manifest = JsonSerializer.Deserialize<UpdateManifest>(json, JsonOptions);
            if (manifest is null || !Version.TryParse(manifest.Version, out Version? latest))
            {
                return new UpdateCheckResult(false, false, current.ToString(), null, LocalizationService.Instance["UpdManifestError"]);
            }

            bool isNewer = latest > current;
            string msg = isNewer
                ? LocalizationService.Instance.Format("UpdNewAvailable", latest, current)
                : LocalizationService.Instance.Format("UpdUpToDate", current);

            return new UpdateCheckResult(true, isNewer, current.ToString(), manifest, msg);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, current.ToString(), null, LocalizationService.Instance.Format("UpdServerError", ex.Message));
        }
    }

    /// <summary>
    /// Yama paketini (.zip) indirir, SHA-256 doğrulaması yapar ve yalnızca değişen dosyaları
    /// mevcut kurulum klasörüne kopyalayıp uygulamayı yeniden başlatacak arka plan betiğini hazırlar.
    /// </summary>
    public async Task<(bool Success, string Message, string? UpdaterScriptPath)> DownloadAndPreparePatchAsync(
        UpdateManifest manifest,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!manifest.HasPatchPackage)
            return (false, "Yama paketi bulunamadı.", null);

        string safeVersion = manifest.Version.Replace('/', '_').Replace('\\', '_');
        // Türkçe/Unicode kullanıcı adlarından (ör. C:\Users\Öğretmen\...) etkilenmemek için
        // yama klasörünü öncelikle ProgramData altında ASCII yolda oluştur
        string updatesRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "KrioPC",
            "Updates");
        string workDir;
        try
        {
            Directory.CreateDirectory(updatesRoot);
            workDir = Path.Combine(updatesRoot, $"Patch_{safeVersion}_{Guid.NewGuid():N}");
            Directory.CreateDirectory(workDir);
        }
        catch
        {
            workDir = Path.Combine(Path.GetTempPath(), $"KrioPC_Patch_{safeVersion}_{Guid.NewGuid():N}");
        }

        string zipPath = Path.Combine(workDir, $"KrioPC_Patch_v{safeVersion}.zip");
        string extractDir = Path.Combine(workDir, "files");
        Directory.CreateDirectory(extractDir);

        var (dlOk, dlMsg) = await DownloadFileWithVerificationAsync(
            manifest.PatchUrl, zipPath, manifest.PatchSha256, progress, cancellationToken);
        if (!dlOk)
            return (false, dlMsg, null);

        try
        {
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
        }
        catch (Exception ex)
        {
            return (false, $"Yama arşivi açılamadı: {ex.Message}", null);
        }

        string appDir = AppContext.BaseDirectory.TrimEnd('\\');
        string currentExe = Environment.ProcessPath ?? Path.Combine(appDir, "KrioPC.App.exe");
        int currentPid = Environment.ProcessId;
        string scriptPath = Path.Combine(workDir, "apply-patch.ps1");

        // Yalnızca SHA-256'sı değişmiş dosyaları değiştiren, UWF aktifse diske kalıcı işleyen (uwfmgr file commit)
        // ve KrioPC'yi otomatik yeniden açan hafif betik
        string psScript = $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $targetPid = {{currentPid}}
            $srcDir = '{{extractDir.Replace("'", "''")}}'
            $dstDir = '{{appDir.Replace("'", "''")}}'
            $exePath = '{{currentExe.Replace("'", "''")}}'
            $logPath = Join-Path $env:ProgramData 'KrioPC\update.log'
            $uwfMgr = Join-Path $env:SystemRoot 'System32\uwfmgr.exe'
            $hasUwf = Test-Path $uwfMgr

            function Write-UpdateLog([string]$msg) {
                try {
                    $logDir = Split-Path -Parent $logPath
                    if ($logDir -and -not (Test-Path $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }
                    Add-Content -Path $logPath -Value "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] $msg"
                } catch {}
            }

            Write-UpdateLog "Yama güncellemesi başlatıldı (v{{safeVersion}}). UWF mevcut: $hasUwf"

            for ($i = 0; $i -lt 40; $i++) {
                if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 250
            }
            Start-Sleep -Milliseconds 400

            # Çalışan KrioPC.Service (ör. LAN ajanı) varsa kilit açılması için geçici olarak durdur
            $serviceWasRunning = $false
            $serviceProcs = Get-Process -Name 'KrioPC.Service' -ErrorAction SilentlyContinue
            if ($serviceProcs) {
                $serviceWasRunning = $true
                Write-UpdateLog "KrioPC.Service geçici olarak durduruluyor..."
                $serviceProcs | Stop-Process -Force -ErrorAction SilentlyContinue
                Start-Sleep -Milliseconds 500
            }

            $updatedFiles = @()
            Get-ChildItem -Path $srcDir -File -Recurse | ForEach-Object {
                $rel = $_.FullName.Substring($srcDir.Length).TrimStart('\')
                $dest = Join-Path $dstDir $rel
                $destParent = Split-Path -Parent $dest
                if ($destParent -and -not (Test-Path $destParent)) {
                    New-Item -ItemType Directory -Path $destParent -Force | Out-Null
                }

                $needsCopy = $true
                if (Test-Path $dest) {
                    $h1 = (Get-FileHash $_.FullName -Algorithm SHA256).Hash
                    $h2 = (Get-FileHash $dest -Algorithm SHA256).Hash
                    if ($h1 -eq $h2) { $needsCopy = $false }
                }

                if ($needsCopy) {
                    $copied = $false
                    for ($attempt = 1; $attempt -le 5; $attempt++) {
                        try {
                            Copy-Item $_.FullName $dest -Force -ErrorAction Stop
                            $copied = $true
                            break
                        } catch {
                            Start-Sleep -Milliseconds 400
                        }
                    }

                    if ($copied) {
                        $updatedFiles += $dest
                        Write-UpdateLog "Güncellendi: $dest"
                        # Koruma kalkanı (UWF) aktif olsa bile değişikliği fiziksel diske kalıcı olarak işle
                        if ($hasUwf) {
                            $commitOut = & $uwfMgr file commit "$dest" 2>&1
                            Write-UpdateLog "UWF commit ($rel): $commitOut"
                        }
                    } else {
                        Write-UpdateLog "Kopyalanamadı: $dest"
                    }
                }
            }

            if ($serviceWasRunning) {
                $svcExe = Join-Path $dstDir 'KrioPC.Service.exe'
                if (Test-Path $svcExe) {
                    Write-UpdateLog "KrioPC.Service yeniden başlatılıyor..."
                    Start-Process -FilePath $svcExe -ArgumentList '--agent' -WindowStyle Hidden
                }
            }

            Write-UpdateLog "Güncelleme tamamlandı ($($updatedFiles.Count) dosya). KrioPC yeniden başlatılıyor."
            Start-Process -FilePath $exePath
            """;

        // Windows PowerShell 5.1'in Türkçe/Unicode karakterleri doğru okuması için UTF-8 BOM ile yaz
        await File.WriteAllTextAsync(scriptPath, psScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken);
        return (true, "Yama indirildi ve doğrulandı. Yalnızca değişen dosyalar güncelleniyor...", scriptPath);
    }

    /// <summary>
    /// Uygulamayı kapatmadan arka planda yama paketini indirir, SHA-256 doğrulaması yapar,
    /// çalışan .exe dosyalarını Windows NTFS üzerinde ".old" olarak yeniden adlandırıp
    /// yeni dosyaları doğrudan yerine yazar ve UWF aktifse diske kalıcı işler (uwfmgr file commit).
    /// </summary>
    public async Task<(bool Success, int UpdatedFilesCount, string Message)> ApplyHotSwapPatchAsync(
        UpdateManifest manifest,
        string? targetDirectory = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!manifest.HasPatchPackage)
            return (false, 0, "Yama paketi bulunamadı.");

        string dstDir = (targetDirectory ?? AppContext.BaseDirectory).TrimEnd('\\');
        string safeVersion = manifest.Version.Replace('/', '_').Replace('\\', '_');
        string workDir = CreatePatchWorkDirectory(safeVersion);
        string zipPath = Path.Combine(workDir, $"KrioPC_Patch_v{safeVersion}.zip");
        string extractDir = Path.Combine(workDir, "files");
        Directory.CreateDirectory(extractDir);

        var (dlOk, dlMsg) = await DownloadFileWithVerificationAsync(
            manifest.PatchUrl, zipPath, manifest.PatchSha256, progress, cancellationToken);
        if (!dlOk)
            return (false, 0, dlMsg);

        try
        {
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
        }
        catch (Exception ex)
        {
            return (false, 0, $"Yama arşivi açılamadı: {ex.Message}");
        }

        string uwfMgr = Path.Combine(Environment.SystemDirectory, "uwfmgr.exe");
        bool hasUwf = File.Exists(uwfMgr);
        int updatedCount = 0;

        WriteUpdateLog($"Otomatik arka plan güncellemesi (hot-swap) başladı: v{safeVersion} -> {dstDir} (UWF: {hasUwf})");

        foreach (string srcFile in Directory.EnumerateFiles(extractDir, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relPath = Path.GetRelativePath(extractDir, srcFile);
            string destFile = Path.Combine(dstDir, relPath);
            string? destParent = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrWhiteSpace(destParent))
                Directory.CreateDirectory(destParent);

            if (File.Exists(destFile) && await FilesHaveSameSha256Async(srcFile, destFile, cancellationToken))
                continue;

            try
            {
                if (File.Exists(destFile))
                {
                    // Çalışan .exe dosyası doğrudan üzerine yazılamaz; ancak aynı NTFS biriminde
                    // .old olarak yeniden adlandırılabilir — böylece uygulama kapanmadan yenisi yerine konur.
                    string backupPath = $"{destFile}.old";
                    try
                    {
                        if (File.Exists(backupPath))
                            File.Delete(backupPath);
                    }
                    catch
                    {
                        backupPath = $"{destFile}.{Guid.NewGuid():N}.old";
                    }

                    File.Move(destFile, backupPath);
                }

                File.Copy(srcFile, destFile, overwrite: true);
                updatedCount++;
                WriteUpdateLog($"Hot-swap güncellendi: {destFile}");

                if (hasUwf)
                {
                    ProcessExecutionResult commitRes = await ProcessRunner.RunAsync(
                        uwfMgr,
                        $"file commit \"{destFile}\"",
                        15_000,
                        cancellationToken);
                    WriteUpdateLog($"UWF commit ({relPath}): exit={commitRes.ExitCode} {commitRes.CombinedOutput}");
                }
            }
            catch (Exception ex)
            {
                WriteUpdateLog($"Hot-swap hatası ({relPath}): {ex.Message}");
                return (false, updatedCount, $"Dosya güncellenemedi ({relPath}): {ex.Message}");
            }
        }

        try { Directory.Delete(workDir, recursive: true); } catch { /* geçici klasör sonra temizlenir */ }

        string summary = updatedCount > 0
            ? LocalizationService.Instance.Format("UpdHotSwapSuccess", manifest.Version, updatedCount)
            : LocalizationService.Instance.Format("UpdHotSwapUpToDate", manifest.Version);
        WriteUpdateLog(summary);
        return (true, updatedCount, summary);
    }

    /// <summary>
    /// Hot-swap güncellemesi tamamlandıktan sonra yeni KrioPC.App.exe sürümünü başlatır.
    /// Çalışan KrioPC.Service (LAN ajanı) varsa onu da yeni sürümle yeniler.
    /// </summary>
    public static void RestartCurrentApplication(bool startMinimized = false)
    {
        try
        {
            string appDir = AppContext.BaseDirectory.TrimEnd('\\');
            string serviceExe = Path.Combine(appDir, "KrioPC.Service.exe");
            Process[] runningServices = Process.GetProcessesByName("KrioPC.Service");
            if (runningServices.Length > 0 && File.Exists(serviceExe))
            {
                foreach (Process p in runningServices)
                {
                    try { p.Kill(); p.WaitForExit(3_000); } catch { }
                    finally { p.Dispose(); }
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = serviceExe,
                    Arguments = "--agent",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }

            string appExe = Path.Combine(appDir, "KrioPC.App.exe");
            if (!File.Exists(appExe))
                appExe = Environment.ProcessPath ?? appExe;

            Process.Start(new ProcessStartInfo
            {
                FileName = appExe,
                Arguments = startMinimized ? "--minimized" : string.Empty,
                UseShellExecute = true
            });
            WriteUpdateLog($"Yeni sürüm başlatıldı: {appExe} (minimized={startMinimized})");
        }
        catch (Exception ex)
        {
            WriteUpdateLog($"Yeniden başlatma hatası: {ex.Message}");
        }
    }

    /// <summary>
    /// Önceki hot-swap güncellemesinden kalan *.old dosyalarını açılışta sessizce temizler.
    /// </summary>
    public static void CleanupOldUpdateArtifacts(string? targetDirectory = null)
    {
        string dir = (targetDirectory ?? AppContext.BaseDirectory).TrimEnd('\\');
        if (!Directory.Exists(dir))
            return;

        try
        {
            foreach (string oldFile in Directory.EnumerateFiles(dir, "*.old", SearchOption.TopDirectoryOnly))
            {
                try { File.Delete(oldFile); } catch { /* hâlâ kullanımdaysa sonraki açılışta silinir */ }
            }
        }
        catch
        {
            // Yok say
        }
    }

    private static string CreatePatchWorkDirectory(string safeVersion)
    {
        string updatesRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "KrioPC",
            "Updates");
        try
        {
            Directory.CreateDirectory(updatesRoot);
            string workDir = Path.Combine(updatesRoot, $"Patch_{safeVersion}_{Guid.NewGuid():N}");
            Directory.CreateDirectory(workDir);
            return workDir;
        }
        catch
        {
            return Path.Combine(Path.GetTempPath(), $"KrioPC_Patch_{safeVersion}_{Guid.NewGuid():N}");
        }
    }

    private static async Task<bool> FilesHaveSameSha256Async(string pathA, string pathB, CancellationToken ct)
    {
        await using FileStream fsA = File.OpenRead(pathA);
        await using FileStream fsB = File.OpenRead(pathB);
        byte[] hashA = await SHA256.HashDataAsync(fsA, ct);
        byte[] hashB = await SHA256.HashDataAsync(fsB, ct);
        return hashA.AsSpan().SequenceEqual(hashB);
    }

    private static void WriteUpdateLog(string message)
    {
        try
        {
            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "KrioPC");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(
                Path.Combine(logDir, "update.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Günlük yazılamazsa işlemi engelleme
        }
    }

    public static void LaunchPatchUpdater(string updaterScriptPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{updaterScriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    public async Task<(bool Success, string Message, string? InstallerPath)> DownloadAndVerifyUpdateAsync(
        UpdateManifest manifest,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(manifest.DownloadUrl))
            return (false, "İndirme bağlantısı bulunamadı.", null);

        string safeVersion = manifest.Version.Replace('/', '_').Replace('\\', '_');
        string targetPath = Path.Combine(Path.GetTempPath(), $"KrioPC_Kurulum_v{safeVersion}.exe");

        var (dlOk, dlMsg) = await DownloadFileWithVerificationAsync(
            manifest.DownloadUrl, targetPath, manifest.Sha256, progress, cancellationToken);

        return dlOk
            ? (true, "Güncelleme indirildi ve doğrulandı.", targetPath)
            : (false, dlMsg, null);
    }

    public static void LaunchInstaller(string installerPath, bool silent = true)
    {
        string uwfMgr = Path.Combine(Environment.SystemDirectory, "uwfmgr.exe");
        if (silent && File.Exists(uwfMgr))
        {
            // UWF aktifse kurulum bittikten sonra KrioPC dosyalarını fiziksel diske kalıcı olarak işle
            string appDir = AppContext.BaseDirectory.TrimEnd('\\');
            string wrapperPath = Path.Combine(Path.GetTempPath(), $"KrioPC_Install_{Guid.NewGuid():N}.ps1");
            string wrapperScript = $$"""
                $ErrorActionPreference = 'SilentlyContinue'
                $installer = '{{installerPath.Replace("'", "''")}}'
                $appDir = '{{appDir.Replace("'", "''")}}'
                $uwfMgr = '{{uwfMgr.Replace("'", "''")}}'

                $proc = Start-Process -FilePath $installer -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS' -Wait -PassThru
                if (Test-Path $appDir) {
                    Get-ChildItem -Path $appDir -File -Recurse | ForEach-Object {
                        & $uwfMgr file commit "$($_.FullName)" 2>$null | Out-Null
                    }
                }
                """;
            File.WriteAllText(wrapperPath, wrapperScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{wrapperPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = silent ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS" : string.Empty,
            UseShellExecute = true
        });
    }

    private async Task<(bool Success, string Message)> DownloadFileWithVerificationAsync(
        string url,
        string targetPath,
        string expectedSha256,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(
                url,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? -1L;
            await using Stream remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using FileStream localStream = File.Create(targetPath);

            byte[] buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await remoteStream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await localStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                totalRead += read;
                if (totalBytes > 0)
                    progress?.Report((double)totalRead / totalBytes * 100.0);
            }
        }
        catch (Exception ex)
        {
            return (false, $"Güncelleme indirilemedi: {ex.Message}");
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            await using FileStream verifyStream = File.OpenRead(targetPath);
            byte[] actualHash = await SHA256.HashDataAsync(verifyStream, cancellationToken);
            string actualHex = Convert.ToHexString(actualHash);

            if (!actualHex.Equals(expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(targetPath); } catch { /* yok say */ }
                return (false, LocalizationService.Instance["UpdSha256Failed"]);
            }
        }

        return (true, "Doğrulandı.");
    }

    public void Dispose() => _httpClient.Dispose();
}
