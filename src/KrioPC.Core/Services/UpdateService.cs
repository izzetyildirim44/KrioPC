using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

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
                return new UpdateCheckResult(false, false, current.ToString(), null, "Güncelleme bilgisi okunamadı.");
            }

            bool isNewer = latest > current;
            string msg = isNewer
                ? $"Yeni sürüm mevcut: v{latest} (Mevcut: v{current})"
                : $"KrioPC güncel (v{current}).";

            return new UpdateCheckResult(true, isNewer, current.ToString(), manifest, msg);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, current.ToString(), null, $"Güncelleme sunucusuna ulaşılamadı: {ex.Message}");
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
        string workDir = Path.Combine(Path.GetTempPath(), $"KrioPC_Patch_{safeVersion}_{Guid.NewGuid():N}");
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

        // Yalnızca SHA-256'sı değişmiş dosyaları değiştiren ve KrioPC'yi otomatik yeniden açan hafif betik
        string psScript = $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $targetPid = {{currentPid}}
            $srcDir = '{{extractDir.Replace("'", "''")}}'
            $dstDir = '{{appDir.Replace("'", "''")}}'
            $exePath = '{{currentExe.Replace("'", "''")}}'

            for ($i = 0; $i -lt 30; $i++) {
                if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 250
            }
            Start-Sleep -Milliseconds 400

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
                    Copy-Item $_.FullName $dest -Force
                }
            }

            Start-Process -FilePath $exePath
            """;

        await File.WriteAllTextAsync(scriptPath, psScript, cancellationToken);
        return (true, "Yama indirildi ve doğrulandı. Yalnızca değişen dosyalar güncelleniyor...", scriptPath);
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
                return (false, "İndirilen dosyanın SHA-256 güvenlik doğrulaması başarısız oldu! Dosya silindi.");
            }
        }

        return (true, "Doğrulandı.");
    }

    public void Dispose() => _httpClient.Dispose();
}
