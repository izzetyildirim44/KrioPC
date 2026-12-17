using System.Security.Cryptography;
using KrioPC.Core.Licensing;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class LicenseServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _testPrivatePem;
    private readonly string _testPublicPem;

    public LicenseServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"KrioPC_Lic_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _testPrivatePem = ecdsa.ExportPkcs8PrivateKeyPem();
        _testPublicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
    }

    [Fact]
    public void ImzaliLisans_GecerliHwidIleDogrulanmali()
    {
        var settings = new SettingsService(Path.Combine(_tempDir, "s1.json"));
        var service = new LicenseService(
            settings,
            publicKeyPem: _testPublicPem,
            customTrialFilePath: Path.Combine(_tempDir, "t1.bin"),
            hwidProvider: () => "AAAA-BBBB-CCCC-DDDD",
            useRegistryMirror: false);

        string key = LicenseService.SignLicense(new LicensePayload
        {
            LicenseId = "LIC-TEST1",
            LicensedTo = "Atatürk Anadolu Lisesi",
            HardwareId = "AAAA-BBBB-CCCC-DDDD",
            ExpiresUtc = DateTime.UtcNow.AddDays(365)
        }, _testPrivatePem);

        var res = service.ActivateLicenseKey(key);
        Assert.True(res.Success);

        LicenseStatus status = service.EvaluateCurrentStatus();
        Assert.Equal(LicenseMode.Licensed, status.Mode);
        Assert.True(status.IsAccessAllowed);
    }

    [Fact]
    public void DegistirilmisVeyaYanlisHwidLisans_Reddedilmeli()
    {
        var settings = new SettingsService(Path.Combine(_tempDir, "s2.json"));
        var service = new LicenseService(
            settings,
            publicKeyPem: _testPublicPem,
            customTrialFilePath: Path.Combine(_tempDir, "t2.bin"),
            hwidProvider: () => "1111-2222-3333-4444",
            useRegistryMirror: false);

        string keyForOtherPc = LicenseService.SignLicense(new LicensePayload
        {
            LicenseId = "LIC-TEST2",
            LicensedTo = "Başka Okul",
            HardwareId = "9999-8888-7777-6666"
        }, _testPrivatePem);

        Assert.False(service.ActivateLicenseKey(keyForOtherPc).Success);

        // İmzası bozulmuş anahtar
        string tampered = keyForOtherPc[..^4] + "ZZZZ";
        Assert.False(service.ActivateLicenseKey(tampered).Success);
    }

    [Fact]
    public void YediGunlukDeneme_SureDoluncaKilitlenmeli_Ve_SaatGeriAlinirsaYakalamali()
    {
        DateTime fakeNow = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
        var settings = new SettingsService(Path.Combine(_tempDir, "s3.json"));
        var service = new LicenseService(
            settings,
            publicKeyPem: _testPublicPem,
            customTrialFilePath: Path.Combine(_tempDir, "t3.bin"),
            hwidProvider: () => "DEMO-1234-5678-90AB",
            utcNowProvider: () => fakeNow,
            useRegistryMirror: false);

        // 1. Gün: 7 gün kalmış olmalı
        LicenseStatus day1 = service.EvaluateCurrentStatus();
        Assert.Equal(LicenseMode.TrialActive, day1.Mode);
        Assert.Equal(7, day1.TrialDaysRemaining);

        // 4 gün sonra: 3 gün kalmış olmalı
        fakeNow = fakeNow.AddDays(4);
        LicenseStatus day5 = service.EvaluateCurrentStatus();
        Assert.Equal(LicenseMode.TrialActive, day5.Mode);
        Assert.Equal(3, day5.TrialDaysRemaining);

        // Saat 2 saat geri alınırsa kurcalama yakalanmalı
        fakeNow = fakeNow.AddHours(-2);
        LicenseStatus rolledBack = service.EvaluateCurrentStatus();
        Assert.Equal(LicenseMode.ClockTampered, rolledBack.Mode);
        Assert.False(rolledBack.IsAccessAllowed);

        // 8. Gün: Deneme süresi dolmuş olmalı
        fakeNow = new DateTime(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);
        LicenseStatus expired = service.EvaluateCurrentStatus();
        Assert.Equal(LicenseMode.TrialExpired, expired.Mode);
        Assert.False(expired.IsAccessAllowed);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { /* yok say */ }
    }
}
