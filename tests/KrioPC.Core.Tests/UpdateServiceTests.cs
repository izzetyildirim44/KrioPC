using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class UpdateServiceTests : IDisposable
{
    private readonly string _tempDir;

    public UpdateServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"KrioPC_UpdTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task DownloadAndPreparePatch_UwfCommitVeServisDurdurmaIcerir()
    {
        // Sahte yama arşivi oluştur
        string payloadDir = Path.Combine(_tempDir, "payload");
        Directory.CreateDirectory(payloadDir);
        File.WriteAllText(Path.Combine(payloadDir, "KrioPC.App.exe"), "fake-binary-v0.9.4");

        string zipPath = Path.Combine(_tempDir, "patch.zip");
        ZipFile.CreateFromDirectory(payloadDir, zipPath);
        byte[] zipBytes = await File.ReadAllBytesAsync(zipPath);
        string sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();

        using var httpClient = new HttpClient(new StubZipHandler(zipBytes));
        using var updateService = new UpdateService(httpClient);

        var manifest = new UpdateManifest
        {
            Version = "0.9.4",
            PatchUrl = "https://evrakhane.com.tr/kriopc/KrioPC_Patch_v0.9.4.zip",
            PatchSha256 = sha256
        };

        var (ok, _, scriptPath) = await updateService.DownloadAndPreparePatchAsync(manifest);

        Assert.True(ok);
        Assert.False(string.IsNullOrWhiteSpace(scriptPath));
        Assert.True(File.Exists(scriptPath));

        // PowerShell 5.1 Türkçe karakter uyumu için UTF-8 BOM (EF BB BF) zorunlu
        byte[] rawScriptBytes = await File.ReadAllBytesAsync(scriptPath!);
        Assert.True(rawScriptBytes.Length >= 3);
        Assert.Equal(0xEF, rawScriptBytes[0]);
        Assert.Equal(0xBB, rawScriptBytes[1]);
        Assert.Equal(0xBF, rawScriptBytes[2]);

        string script = await File.ReadAllTextAsync(scriptPath!);
        Assert.Contains("uwfmgr.exe", script);
        Assert.Contains("file commit", script);
        Assert.Contains("KrioPC.Service", script);

        // Geçici betik klasörünü temizle
        string? scriptDir = Path.GetDirectoryName(scriptPath);
        if (!string.IsNullOrWhiteSpace(scriptDir) && Directory.Exists(scriptDir))
            Directory.Delete(scriptDir, recursive: true);
    }

    [Fact]
    public async Task ApplyHotSwapPatch_UygulamaKapanmadanEskiDosyayiTasiyipYenisiniKoymali()
    {
        string targetDir = Path.Combine(_tempDir, "InstalledApp");
        string payloadDir = Path.Combine(_tempDir, "HotSwapPayload");
        Directory.CreateDirectory(targetDir);
        Directory.CreateDirectory(payloadDir);

        string existingExe = Path.Combine(targetDir, "KrioPC.App.exe");
        await File.WriteAllTextAsync(existingExe, "old-version-0.9.5");
        await File.WriteAllTextAsync(Path.Combine(payloadDir, "KrioPC.App.exe"), "new-version-0.9.6");

        string zipPath = Path.Combine(_tempDir, "hotswap.zip");
        ZipFile.CreateFromDirectory(payloadDir, zipPath);
        byte[] zipBytes = await File.ReadAllBytesAsync(zipPath);
        string sha256 = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant();

        using var httpClient = new HttpClient(new StubZipHandler(zipBytes));
        using var updateService = new UpdateService(httpClient);

        var manifest = new UpdateManifest
        {
            Version = "0.9.6",
            PatchUrl = "https://evrakhane.com.tr/kriopc/KrioPC_Patch_v0.9.6.zip",
            PatchSha256 = sha256
        };

        var (ok, count, _) = await updateService.ApplyHotSwapPatchAsync(manifest, targetDir);

        Assert.True(ok);
        Assert.Equal(1, count);
        Assert.Equal("new-version-0.9.6", await File.ReadAllTextAsync(existingExe));
        Assert.True(File.Exists(existingExe + ".old"));

        UpdateService.CleanupOldUpdateArtifacts(targetDir);
        Assert.False(File.Exists(existingExe + ".old"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Geçici klasör temizlenemezse yok say
        }
    }

    private sealed class StubZipHandler(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(bytes)
            };
            resp.Content.Headers.ContentLength = bytes.Length;
            return Task.FromResult(resp);
        }
    }
}
