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

    [Fact]
    public async Task EnableFilter_KavsakNoktalariniAtlamaliVeKorumayiKaydetmeli()
    {
        string protectedDir = Path.Combine(_tempRoot, "Belgeler");
        string targetDir = Path.Combine(_tempRoot, "MuzikHedef");
        string junctionPath = Path.Combine(protectedDir, "My Music");
        string baselineDir = Path.Combine(_tempRoot, "BaselineJunction");
        string settingsPath = Path.Combine(_tempRoot, "settings_junction.json");

        Directory.CreateDirectory(protectedDir);
        Directory.CreateDirectory(targetDir);
        File.WriteAllText(Path.Combine(protectedDir, "not.txt"), "merhaba");
        File.WriteAllText(Path.Combine(targetDir, "sarki.mp3"), "ses");

        // Windows Documents altındaki My Music gibi bir kavşak noktası (junction) oluştur
        using (var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{junctionPath}\" \"{targetDir}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        }))
        {
            proc?.WaitForExit(10_000);
        }

        var settingsService = new SettingsService(settingsPath);
        var settings = new KrioSettings
        {
            SmartShieldProtectedFolders = [protectedDir]
        };
        settingsService.Save(settings);

        var engine = new SmartShieldEngine(settingsService, baselineDir);
        OperationResult result = await engine.EnableFilterAsync();

        Assert.True(result.Success);
        Assert.True(settingsService.Load().SmartShieldEnabled);
        Assert.True(Directory.Exists(baselineDir));
        // Kavşak noktası hedefi baseline içine kopyalanmamalı
        Assert.Empty(Directory.GetFiles(baselineDir, "sarki.mp3", SearchOption.AllDirectories));
        Assert.Single(Directory.GetFiles(baselineDir, "not.txt", SearchOption.AllDirectories));
    }

    [Fact]
    public void CaptureBaseline_IstisnaKlasorunuKopyalamamali()
    {
        string protectedDir = Path.Combine(_tempRoot, "Dersler");
        string excludedDir = Path.Combine(protectedDir, "BuyukArsiv");
        string baselineDir = Path.Combine(_tempRoot, "BaselineExcl");
        string settingsPath = Path.Combine(_tempRoot, "settings_excl.json");

        Directory.CreateDirectory(protectedDir);
        Directory.CreateDirectory(excludedDir);
        File.WriteAllText(Path.Combine(protectedDir, "plan.txt"), "plan");
        File.WriteAllText(Path.Combine(excludedDir, "video.bin"), "buyuk-dosya");

        var settingsService = new SettingsService(settingsPath);
        var settings = new KrioSettings
        {
            SmartShieldProtectedFolders = [protectedDir],
            SmartShieldExclusions = [excludedDir]
        };

        var engine = new SmartShieldEngine(settingsService, baselineDir);
        engine.CaptureBaseline(settings);

        Assert.Single(Directory.GetFiles(baselineDir, "plan.txt", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(baselineDir, "video.bin", SearchOption.AllDirectories));
    }

    [Fact]
    public void UserProfileProtection_NtUserVeUsrClassYiginlariniGeriYuklemeliVeLoglariTemizlemeli()
    {
        string fakeProfile = Path.Combine(_tempRoot, "FakeUser");
        string usrClassDir = Path.Combine(fakeProfile, @"AppData\Local\Microsoft\Windows");
        string baselineDir = Path.Combine(_tempRoot, "BaselineHives");
        Directory.CreateDirectory(usrClassDir);

        string ntUserPath = Path.Combine(fakeProfile, "NTUSER.DAT");
        string usrClassPath = Path.Combine(usrClassDir, "UsrClass.dat");
        File.WriteAllText(ntUserPath, "TEMIZ-NTUSER-HIVE");
        File.WriteAllText(usrClassPath, "TEMIZ-USRCLASS-HIVE");

        var profileSvc = new UserProfileProtectionService(baselineDir);
        var fakeEntries = new[] { new UserProfileProtectionService.UserProfileEntry("S-1-5-21-999999999-1001", fakeProfile) };

        int captured = profileSvc.CaptureProfiles(fakeEntries);
        Assert.Equal(1, captured);

        // Öğrenci değişikliklerini + Windows kayıt defteri işlem günlüklerini simüle et
        File.WriteAllText(ntUserPath, "DEGISTIRILMIS-ARKA-PLAN-VE-AYARLAR");
        File.WriteAllText(usrClassPath, "DEGISTIRILMIS-USRCLASS");
        string log1 = Path.Combine(fakeProfile, "NTUSER.DAT.LOG1");
        string log2 = Path.Combine(fakeProfile, "NTUSER.DAT.LOG2");
        string regtrans = Path.Combine(fakeProfile, "NTUSER.DAT{abc}.regtrans-ms");
        File.WriteAllText(log1, "dirty-log-1");
        File.WriteAllText(log2, "dirty-log-2");
        File.WriteAllText(regtrans, "dirty-tx");

        int restored = profileSvc.RestoreAllProfiles([]);

        Assert.True(restored >= 2);
        Assert.Equal("TEMIZ-NTUSER-HIVE", File.ReadAllText(ntUserPath));
        Assert.Equal("TEMIZ-USRCLASS-HIVE", File.ReadAllText(usrClassPath));
        Assert.False(File.Exists(log1));
        Assert.False(File.Exists(log2));
        Assert.False(File.Exists(regtrans));
    }

    [Fact]
    public void SyncDirectory_GizliVeSaltOkunurTemaDosyalariniGeriYuklemeli()
    {
        string themesDir = Path.Combine(_tempRoot, "Themes");
        string baselineDir = Path.Combine(_tempRoot, "BaselineThemes");
        string settingsPath = Path.Combine(_tempRoot, "settings_themes.json");
        Directory.CreateDirectory(themesDir);

        string wallpaperCache = Path.Combine(themesDir, "TranscodedWallpaper");
        File.WriteAllText(wallpaperCache, "ORIJINAL-DUVAR-KAGIDI-BYTES");
        File.SetAttributes(wallpaperCache, FileAttributes.Hidden | FileAttributes.ReadOnly);

        var settingsService = new SettingsService(settingsPath);
        var settings = new KrioSettings
        {
            SmartShieldEnabled = true,
            SmartShieldProtectedFolders = [themesDir]
        };
        settingsService.Save(settings);

        var engine = new SmartShieldEngine(settingsService, baselineDir);
        engine.CaptureBaseline(settings);

        // Öğrenci duvar kağıdını değiştirdi
        File.SetAttributes(wallpaperCache, FileAttributes.Normal);
        File.WriteAllText(wallpaperCache, "OGRENCI-YENI-DUVAR-KAGIDI");
        File.SetAttributes(wallpaperCache, FileAttributes.Hidden | FileAttributes.ReadOnly);

        int restored = engine.RestoreAllFromBaseline();

        Assert.True(restored >= 1);
        Assert.Equal("ORIJINAL-DUVAR-KAGIDI-BYTES", File.ReadAllText(wallpaperCache));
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
