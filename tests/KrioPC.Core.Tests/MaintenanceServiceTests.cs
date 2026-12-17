using KrioPC.Core.Models;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class MaintenanceServiceTests : IDisposable
{
    private readonly string _tempDir;

    public MaintenanceServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"KrioPC_Maint_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, "MON", "Pazartesi")]
    [InlineData(DayOfWeek.Friday, "FRI", "Cuma")]
    [InlineData(DayOfWeek.Sunday, "SUN", "Pazar")]
    public void GunDonusumleri_DogruOlmali(DayOfWeek day, string expectedCode, string expectedTurkish)
    {
        Assert.Equal(expectedCode, MaintenanceService.ToSchtasksDay(day));
        Assert.Equal(expectedTurkish, MaintenanceService.GetTurkishDayName(day));
    }

    [Fact]
    public async Task ScheduleOneTimeThaw_AyarlardaOtomatikDondurmaIsaretiniKoymali()
    {
        string settingsPath = Path.Combine(_tempDir, "settings.json");
        string dummyFolder = Path.Combine(_tempDir, "Protected");
        Directory.CreateDirectory(dummyFolder);
        File.WriteAllText(Path.Combine(dummyFolder, "ornek.txt"), "test");

        var settingsService = new SettingsService(settingsPath);
        settingsService.Save(new KrioSettings
        {
            SmartShieldProtectedFolders = [dummyFolder]
        });

        var shield = new SmartShieldEngine(settingsService, Path.Combine(_tempDir, "Baseline"));
        await shield.EnableFilterAsync();

        // Var olmayan servis yolu vererek gerçek schtasks çağrısını atla, iş mantığını test et
        var maintenance = new MaintenanceService(settingsService, Path.Combine(_tempDir, "yok.exe"));
        OperationResult result = await maintenance.ScheduleOneTimeThawAsync(shield);

        Assert.True(result.Success);
        Assert.True(result.RequiresRestart);

        KrioSettings saved = settingsService.Load();
        Assert.False(saved.SmartShieldEnabled);
        Assert.True(saved.PendingOneTimeRefreeze);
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
