using KrioPC.Core.Network;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class ClassroomActionAndWolTests : IDisposable
{
    private readonly string _tempDir;

    public ClassroomActionAndWolTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"KrioPC_ClassroomTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void WakeOnLan_MacAyristirmaVe102BaytMagicPacketDogruOlmali()
    {
        byte[] mac1 = WakeOnLanService.ParseMacAddress("AA:BB:CC:DD:EE:FF");
        byte[] mac2 = WakeOnLanService.ParseMacAddress("aa-bb-cc-dd-ee-ff");
        byte[] mac3 = WakeOnLanService.ParseMacAddress("AABBCCDDEEFF");
        Assert.Equal(mac1, mac2);
        Assert.Equal(mac1, mac3);

        byte[] packet = WakeOnLanService.BuildMagicPacket(mac1);
        Assert.Equal(102, packet.Length);
        for (int i = 0; i < 6; i++)
            Assert.Equal(0xFF, packet[i]);
        for (int i = 0; i < 16; i++)
            Assert.Equal(mac1, packet.Skip(6 + i * 6).Take(6).ToArray());

        Assert.Throws<ArgumentException>(() => WakeOnLanService.ParseMacAddress("INVALID"));
    }

    [Fact]
    public void ClassroomAction_EkranKilidiAcilipKapanabilmeli()
    {
        string lockPath = Path.Combine(_tempDir, "screen-lock.json");
        var service = new ClassroomActionService(lockPath, _tempDir, launchUiOverlay: false);

        Assert.False(service.IsScreenLocked());

        var lockRes = service.LockScreen("Sınav başladı!");
        Assert.True(lockRes.Success);
        Assert.True(service.IsScreenLocked());
        var saved = System.Text.Json.JsonSerializer.Deserialize<ScreenLockState>(File.ReadAllText(lockPath));
        Assert.Equal("Sınav başladı!", saved?.Message);

        var unlockRes = service.UnlockScreen();
        Assert.True(unlockRes.Success);
        Assert.False(service.IsScreenLocked());
    }

    [Fact]
    public void ClassroomAction_DosyaGondermeVeGuvenlikKontrolleriCalismali()
    {
        string lockPath = Path.Combine(_tempDir, "screen-lock.json");
        string desktopDir = Path.Combine(_tempDir, "PublicDesktop");
        var service = new ClassroomActionService(lockPath, desktopDir, launchUiOverlay: false);

        string payload = Convert.ToBase64String("Sinav sorulari icerigi"u8.ToArray());
        // Path traversal girişimi yalnızca dosya adına indirgenmeli
        var ok = service.SavePushedFile(@"..\..\sinav.txt", payload);
        Assert.True(ok.Success);
        Assert.True(File.Exists(Path.Combine(desktopDir, "sinav.txt")));

        var badBase64 = service.SavePushedFile("bozuk.txt", "!!!gecersiz-base64!!!");
        Assert.False(badBase64.Success);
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
