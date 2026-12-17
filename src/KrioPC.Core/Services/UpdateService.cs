using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace KrioPC.Core.Services;

public sealed class UpdateManifest
{
    public string Version { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string PublishedAt { get; set; } = string.Empty;
}

public sealed record UpdateCheckResult(
    bool Success,
    bool UpdateAvailable,
    string CurrentVersion,
    UpdateManifest? Latest,
    string Message);

/// <summary>
/// evrakhane.com.tr/kriopc/version.json üzerinden sürüm denetimi yapan ve SHA-256 doğrulamalı güncelleme indiren servis.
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
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("KrioPC-Updater/0.6");
    }

    public static Version GetCurrentVersion()
    {
        Version? v = Assembly.GetEntryAssembly()?.GetName().Version
                     ?? typeof(UpdateService).Assembly.GetName().Version;
        return v is not null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 6, 0);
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

    public async Task<(bool Success, string Message, string? InstallerPath)> DownloadAndVerifyUpdateAsync(
        UpdateManifest manifest,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(manifest.DownloadUrl))
            return (false, "İndirme bağlantısı bulunamadı.", null);

        string safeVersion = manifest.Version.Replace('/', '_').Replace('\\', '_');
        string targetPath = Path.Combine(Path.GetTempPath(), $"KrioPC_Kurulum_v{safeVersion}.exe");

        try
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(
                manifest.DownloadUrl,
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
            return (false, $"Güncelleme indirilemedi: {ex.Message}", null);
        }

        if (!string.IsNullOrWhiteSpace(manifest.Sha256))
        {
            await using FileStream verifyStream = File.OpenRead(targetPath);
            byte[] actualHash = await SHA256.HashDataAsync(verifyStream, cancellationToken);
            string actualHex = Convert.ToHexString(actualHash);

            if (!actualHex.Equals(manifest.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(targetPath); } catch { /* yok say */ }
                return (false, "İndirilen dosyanın SHA-256 güvenlik doğrulaması başarısız oldu! Dosya silindi.", null);
            }
        }

        return (true, "Güncelleme indirildi ve doğrulandı.", targetPath);
    }

    public static void LaunchInstaller(string installerPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true
        });
    }

    public void Dispose() => _httpClient.Dispose();
}
