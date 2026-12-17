using KrioPC.Core.Models;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class SmartShieldEngineTests : IDisposable
{
    private readonly string _tempRoot;

    public SmartShieldEngineTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"KrioPC_Test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void CaptureVeRestore_DegisiklikleriGeriAlmaliVeIstisnalariKorumali()
    {
        string protectedDir = Path.Combine(_tempRoot, "OgrenciMasaustu");
        string excludedDir = Path.Combine(protectedDir, "KaliciNotlar");
        string baselineDir = Path.Combine(_tempRoot, "Baseline");
        string settingsPath = Path.Combine(_tempRoot, "settings.json");

        Directory.CreateDirectory(protectedDir);
        Directory.CreateDirectory(excludedDir);

        string originalFile = Path.Combine(protectedDir, "ders.txt");
        string excludedFile = Path.Combine(excludedDir, "odev.txt");
        File.WriteAllText(originalFile, "Ilk Icerik");
        File.WriteAllText(excludedFile, "Kalici Icerik");

        var settingsService = new SettingsService(settingsPath);
        var settings = new KrioSettings
        {
            SmartShieldEnabled = true,
            SmartShieldProtectedFolders = [protectedDir],
            SmartShieldExclusions = [excludedDir]
        };
        settingsService.Save(settings);

        var engine = new SmartShieldEngine(settingsService, baselineDir);
        engine.CaptureBaseline(settings);

        // Öğrenci değişikliklerini simüle et:
        // 1) Yeni dosya oluştur, 2) Orijinal dosyayı değiştir, 3) İstisna klasörüne yeni dosya ekle
        string extraFile = Path.Combine(protectedDir, "oyun.exe");
        string newExcludedFile = Path.Combine(excludedDir, "yeni_odev.txt");
        File.WriteAllText(extraFile, "istenmeyen dosya");
        File.WriteAllText(originalFile, "Bozulmus Icerik");
        File.WriteAllText(newExcludedFile, "Bu silinmemeli");

        // Yeniden başlatma geri yüklemesini çalıştır
        int restored = engine.RestoreAllFromBaseline();

        Assert.True(restored >= 2);
        Assert.False(File.Exists(extraFile));
        Assert.Equal("Ilk Icerik", File.ReadAllText(originalFile));
        Assert.True(File.Exists(newExcludedFile));
        Assert.Equal("Bu silinmemeli", File.ReadAllText(newExcludedFile));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Geçici klasör temizlenemezse yok say
        }
    }
}
