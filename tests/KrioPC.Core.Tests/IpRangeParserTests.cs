using KrioPC.Core.Network;

namespace KrioPC.Core.Tests;

public sealed class IpRangeParserTests
{
    [Fact]
    public void Parse_TekIpVeTireliBilgisayarAdiDesteklenmeli()
    {
        var single = IpRangeParser.Parse("192.168.1.25");
        Assert.Single(single);
        Assert.Equal("192.168.1.25", single[0].Host);
        Assert.Equal(NetworkDefaults.AgentHttpPort, single[0].Port);

        var hostname = IpRangeParser.Parse("OGRENCI-01, AKILLI-TAHTA-01:48000");
        Assert.Equal(2, hostname.Count);
        Assert.Equal("OGRENCI-01", hostname[0].Host);
        Assert.Equal("AKILLI-TAHTA-01", hostname[1].Host);
        Assert.Equal(48000, hostname[1].Port);
    }

    [Fact]
    public void Parse_KisaVeTamIpAraligiGenisletilmeli()
    {
        var shortRange = IpRangeParser.Parse("192.168.1.10-15");
        Assert.Equal(6, shortRange.Count);
        Assert.Equal("192.168.1.10", shortRange[0].Host);
        Assert.Equal("192.168.1.15", shortRange[^1].Host);

        var fullRange = IpRangeParser.Parse("192.168.1.254-192.168.2.2");
        Assert.Equal(5, fullRange.Count);
        Assert.Equal("192.168.1.254", fullRange[0].Host);
        Assert.Equal("192.168.1.255", fullRange[1].Host);
        Assert.Equal("192.168.2.0", fullRange[2].Host);
        Assert.Equal("192.168.2.2", fullRange[^1].Host);
    }

    [Fact]
    public void Parse_CidrVeKarmaListeTekrarsizOlmali()
    {
        var cidr = IpRangeParser.Parse("192.168.1.0/29");
        Assert.Equal(6, cidr.Count);
        Assert.Equal("192.168.1.1", cidr[0].Host);
        Assert.Equal("192.168.1.6", cidr[^1].Host);

        var mixed = IpRangeParser.Parse("192.168.1.10, 192.168.1.10-12; 192.168.1.12");
        Assert.Equal(3, mixed.Count);
        Assert.Equal(["192.168.1.10", "192.168.1.11", "192.168.1.12"], mixed.Select(x => x.Host).ToArray());
    }

    [Fact]
    public void Parse_AsiriBuyukAralikReddedilmeli()
    {
        Assert.Throws<ArgumentException>(() => IpRangeParser.Parse("10.0.0.0/16"));
        Assert.Throws<ArgumentException>(() => IpRangeParser.Parse("192.168.1.1-192.168.5.1"));
        Assert.Throws<ArgumentException>(() => IpRangeParser.Parse("192.168.1.20-10"));
    }
}
