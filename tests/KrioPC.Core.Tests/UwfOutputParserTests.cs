using KrioPC.Core.Models;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class UwfOutputParserTests
{
    [Fact]
    public void ParseConfig_IngilizceCiktiyiDogruAyristirmali()
    {
        const string sampleOutput = """
            Unified Write Filter Configuration Utility version 10.0.26100

            Current Session Settings

            FILTER SETTINGS
                Filter state:       OFF
                Pending commit:     N/A

            OVERLAY SETTINGS
                Type:               RAM
                Maximum size:       2048 MB
                Warning threshold:  1024 MB
                Critical threshold: 1800 MB

            VOLUME SETTINGS
            Volume 12345678 [C:]
                Volume state:       Unprotected
                Volume ID:          12345678

            Next Session Settings

            FILTER SETTINGS
                Filter state:       ON

            VOLUME SETTINGS
            Volume 12345678 [C:]
                Volume state:       Protected
            """;

        var overview = new ProtectionOverview
        {
            IsUwfInstalled = true,
            Drives = [new DriveProtectionInfo { DriveLetter = "C:" }]
        };

        UwfOutputParser.ParseConfig(sampleOutput, overview);

        Assert.False(overview.IsFilterEnabledCurrent);
        Assert.True(overview.IsFilterEnabledNextBoot);
        Assert.True(overview.IsRestartRequired);
        Assert.Equal("RAM", overview.Overlay.OverlayType);
        Assert.Equal(2048, overview.Overlay.MaxSizeMb);
        Assert.False(overview.Drives[0].IsProtectedCurrent);
        Assert.True(overview.Drives[0].IsProtectedNextBoot);
    }

    [Fact]
    public void ParseExclusions_IstisnaYollariniToplamali()
    {
        const string sampleOutput = """
            File Exclusions for Volume C:

            Current Session
                \OgrenciBelgeleri
                \ProgramData\KrioPC

            Next Session
                \OgrenciBelgeleri
                \YeniKlasor
            """;

        var list = new List<ExclusionItem>();
        UwfOutputParser.ParseExclusions("C:", sampleOutput, list);

        Assert.Equal(3, list.Count);
        Assert.Contains(list, x => x.FullPath == @"C:\OgrenciBelgeleri");
        Assert.Contains(list, x => x.FullPath == @"C:\ProgramData\KrioPC");
        Assert.Contains(list, x => x.FullPath == @"C:\YeniKlasor");
    }
}
