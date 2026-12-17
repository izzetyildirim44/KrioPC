using KrioPC.Core.Network;

namespace KrioPC.Core.Tests;

public sealed class NetworkSecurityTests
{
    [Fact]
    public void VerifySignature_GecerliImzaVeZamanDamgasiIleBasariliOlmali()
    {
        var now = new DateTimeOffset(2026, 12, 17, 14, 0, 0, TimeSpan.Zero);
        long ts = now.ToUnixTimeSeconds();
        const string secret = "OkulLaboratuvarGizliAnahtar2026";
        const string body = "{\"action\":\"enable\"}";

        string sig = NetworkSecurity.ComputeSignature(secret, ts, body);

        Assert.True(NetworkSecurity.VerifySignature(secret, ts, body, sig, now));
    }

    [Fact]
    public void VerifySignature_YanlisAnahtarIleReddedilmeli()
    {
        var now = DateTimeOffset.UtcNow;
        long ts = now.ToUnixTimeSeconds();
        const string body = "{\"action\":\"disable\"}";

        string sig = NetworkSecurity.ComputeSignature("DogruAnahtar123", ts, body);

        Assert.False(NetworkSecurity.VerifySignature("YanlisAnahtar123", ts, body, sig, now));
    }

    [Fact]
    public void VerifySignature_DegistirilmisGovdeIleReddedilmeli()
    {
        var now = DateTimeOffset.UtcNow;
        long ts = now.ToUnixTimeSeconds();
        const string secret = "OrtakAnahtar2026";

        string sig = NetworkSecurity.ComputeSignature(secret, ts, "{\"action\":\"status\"}");

        Assert.False(NetworkSecurity.VerifySignature(secret, ts, "{\"action\":\"restart\"}", sig, now));
    }

    [Fact]
    public void VerifySignature_EskiZamanDamgasiIleReddedilmeli()
    {
        var now = new DateTimeOffset(2026, 12, 17, 14, 10, 0, TimeSpan.Zero);
        long oldTs = now.AddMinutes(-5).ToUnixTimeSeconds();
        const string secret = "OrtakAnahtar2026";
        const string body = "{\"action\":\"enable\"}";

        string sig = NetworkSecurity.ComputeSignature(secret, oldTs, body);

        Assert.False(NetworkSecurity.VerifySignature(secret, oldTs, body, sig, now));
    }
}
