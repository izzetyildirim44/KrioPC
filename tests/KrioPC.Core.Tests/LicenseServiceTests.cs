using System.Security.Cryptography;
using KrioPC.Core.Security;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class LicenseServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _privatePem;
    private readonly string _publicPem;

    public LicenseServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"KrioPC_LicTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _privatePem = ecdsa.ExportPkcs8PrivateKeyPem();
        _publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
    }

    [Fact]
    public void Trial_Ilk7GunAktifVe7GunSonraSuresiDolmusOlmali()
    {
        string settingsPath = Path.Combine(_tempDir, "settings_trial.json");
        var settingsService = new SettingsService(settingsPath);
        var service = new LicenseService(settingsService, _publicPem, "AAAA-BBBB-CCCC-DDDD", useRegistryAnchor: false);

        DateTime day0 = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        LicenseStatus s0 = service.Evaluate(day0);
        Assert.Equal(LicenseState.TrialActive, s0.State);
        Assert.Equal(7, s0.TrialDaysRemaining);
        Assert.True(s0.IsAllowed);

        LicenseStatus s3 = service.Evaluate(day0.AddDays(3));
        Assert.Equal(LicenseState.TrialActive, s3.State);
        Assert.Equal(4, s3.TrialDaysRemaining);

        LicenseStatus s8 = service.Evaluate(day0.AddDays(8));
        Assert.Equal(LicenseState.TrialExpired, s8.State);
        Assert.Equal(0, s8.TrialDaysRemaining);
        Assert.False(s8.IsAllowed);
    }

    [Fact]
    public void ActivateLicense_GecerliHwidVeOkulLisansiCalismali_YanlisHwidReddedilmeli()
    {
        string settingsPath = Path.Combine(_tempDir, "settings_lic.json");
        var settingsService = new SettingsService(settingsPath);
        var service = new LicenseService(settingsService, _publicPem, "1111-2222-3333-4444", useRegistryAnchor: false);
        DateTime now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        // Yanlış HWID reddedilmeli
        string wrongKey = LicenseService.SignLicensePayload(new LicensePayload
        {
            Hwid = "9999-8888-7777-6666",
            Owner = "Baska PC"
        }, _privatePem);

        var (okWrong, _, _) = service.ActivateLicense(wrongKey, now);
        Assert.False(okWrong);

        // Doğru HWID kabul edilmeli
        string validKey = LicenseService.SignLicensePayload(new LicensePayload
        {
            Hwid = "1111-2222-3333-4444",
            Owner = "Ornek Okul"
        }, _privatePem);

        var (okValid, statusValid, _) = service.ActivateLicense(validKey, now);
        Assert.True(okValid);
        Assert.Equal(LicenseState.Licensed, statusValid.State);
        Assert.Equal("Ornek Okul", statusValid.LicenseeName);

        // Okul genel lisansı (*) herhangi bir HWID'de kabul edilmeli
        string siteKey = LicenseService.SignLicensePayload(new LicensePayload
        {
            Hwid = "*",
            Owner = "Cumhuriyet Lisesi",
            ExpiresUtc = now.AddDays(365)
        }, _privatePem);

        var (okSite, statusSite, _) = service.ActivateLicense(siteKey, now);
        Assert.True(okSite);
        Assert.Equal(LicenseState.Licensed, statusSite.State);
        Assert.Equal("Cumhuriyet Lisesi", statusSite.LicenseeName);
    }

    [Fact]
    public void ActivateLicense_SuresiDolmusVeyaBozulmusAnahtarReddedilmeli()
    {
        string settingsPath = Path.Combine(_tempDir, "settings_exp.json");
        var settingsService = new SettingsService(settingsPath);
        var service = new LicenseService(settingsService, _publicPem, "AAAA-1111-BBBB-2222", useRegistryAnchor: false);
        DateTime now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        string expiredKey = LicenseService.SignLicensePayload(new LicensePayload
        {
            Hwid = "AAAA-1111-BBBB-2222",
            Owner = "Eski Lisans",
            ExpiresUtc = now.AddDays(-1)
        }, _privatePem);

        var (okExp, _, _) = service.ActivateLicense(expiredKey, now);
        Assert.False(okExp);

        // İmzası bozulmuş anahtar
        string tampered = expiredKey[..^4] + "XXXX";
        var (okTamper, _, _) = service.ActivateLicense(tampered, now);
        Assert.False(okTamper);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }
}
