using System.Net;
using System.Net.Sockets;
using KrioPC.Core.Models;
using KrioPC.Core.Network;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class LanAgentIntegrationTests
{
    private sealed class FakeProtectionEngine : IProtectionEngine
    {
        public bool FilterEnabled { get; private set; }

        public Task<ProtectionOverview> GetOverviewAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ProtectionOverview
            {
                EngineMode = "Test Motoru",
                IsUwfEngine = false,
                IsUwfInstalled = true,
                IsFilterEnabledCurrent = FilterEnabled,
                IsFilterEnabledNextBoot = FilterEnabled,
                WindowsCaption = "Windows 11 Test",
                Drives =
                [
                    new DriveProtectionInfo
                    {
                        DriveLetter = "C:",
                        IsProtectedCurrent = FilterEnabled,
                        IsProtectedNextBoot = FilterEnabled
                    }
                ]
            });
        }

        public Task<OperationResult> EnableUwfFeatureAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new OperationResult(true, "OK"));

        public Task<OperationResult> EnableFilterAsync(CancellationToken cancellationToken = default)
        {
            FilterEnabled = true;
            return Task.FromResult(new OperationResult(true, "Koruma etkinleştirildi."));
        }

        public Task<OperationResult> DisableFilterAsync(CancellationToken cancellationToken = default)
        {
            FilterEnabled = false;
            return Task.FromResult(new OperationResult(true, "Koruma devre dışı bırakıldı."));
        }

        public Task<OperationResult> ProtectDriveAsync(string driveLetter, CancellationToken cancellationToken = default)
            => Task.FromResult(new OperationResult(true, $"{driveLetter} korundu."));

        public Task<OperationResult> UnprotectDriveAsync(string driveLetter, CancellationToken cancellationToken = default)
            => Task.FromResult(new OperationResult(true, $"{driveLetter} çözüldü."));

        public Task<OperationResult> ConfigureOverlayAsync(string overlayType, int maxSizeMb, CancellationToken cancellationToken = default)
            => Task.FromResult(new OperationResult(true, "Kaydedildi."));

        public Task<OperationResult> AddExclusionAsync(string fullPath, CancellationToken cancellationToken = default)
            => Task.FromResult(new OperationResult(true, "Eklendi."));

        public Task<OperationResult> RemoveExclusionAsync(string fullPath, CancellationToken cancellationToken = default)
            => Task.FromResult(new OperationResult(true, "Kaldırıldı."));

        public Task<OperationResult> RestartComputerAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new OperationResult(true, "Yeniden başlatma simüle edildi."));
    }

    private sealed class FakeUsbStorageService : IUsbStorageService
    {
        public bool Locked { get; private set; }
        public bool IsUsbStorageLocked() => Locked;
        public OperationResult SetUsbStorageLocked(bool locked)
        {
            Locked = locked;
            return new OperationResult(true, locked ? "USB kilitlendi." : "USB açıldı.");
        }
    }

    [Fact]
    public async Task LanAgent_Ve_ConsoleClient_YetkiliVeYetkisizKomutlariDogruIslemeli()
    {
        const string secret = "BT_Sinif_Anahtari_2026";
        int freePort = GetFreeTcpPort();
        var fakeEngine = new FakeProtectionEngine();
        var fakeUsb = new FakeUsbStorageService();

        await using var server = new LanAgentServer(
            fakeEngine,
            () => secret,
            httpPort: freePort,
            udpPort: 0,
            bindLocalhostOnly: true,
            usbService: fakeUsb);

        server.Start();

        using var client = new LanConsoleClient(TimeSpan.FromSeconds(5));

        // 1. Yanlış anahtarla istek reddedilmeli
        RemoteCommandResponse unauthorized = await client.SendCommandAsync(
            "127.0.0.1", freePort, "YanlisAnahtar", new RemoteCommandRequest { Action = "enable" });
        Assert.False(unauthorized.Success);
        Assert.False(fakeEngine.FilterEnabled);

        // 2. Doğru anahtarla 'enable' komutu korumayı açmalı
        RemoteCommandResponse enableRes = await client.SendCommandAsync(
            "127.0.0.1", freePort, secret, new RemoteCommandRequest { Action = "enable" });
        Assert.True(enableRes.Success);
        Assert.True(fakeEngine.FilterEnabled);
        Assert.NotNull(enableRes.Status);
        Assert.True(enableRes.Status!.IsProtectedCurrent);

        // 3. Doğru anahtarla 'disable' komutu korumayı kapatmalı
        RemoteCommandResponse disableRes = await client.SendCommandAsync(
            "127.0.0.1", freePort, secret, new RemoteCommandRequest { Action = "disable" });
        Assert.True(disableRes.Success);
        Assert.False(fakeEngine.FilterEnabled);
        Assert.False(disableRes.Status!.IsProtectedCurrent);

        // 4. Doğru anahtarla 'usb-lock' ve 'usb-unlock' komutları çalışmalı
        RemoteCommandResponse usbLockRes = await client.SendCommandAsync(
            "127.0.0.1", freePort, secret, new RemoteCommandRequest { Action = "usb-lock" });
        Assert.True(usbLockRes.Success);
        Assert.True(fakeUsb.Locked);
        Assert.True(usbLockRes.Status!.IsUsbLocked);

        RemoteCommandResponse usbUnlockRes = await client.SendCommandAsync(
            "127.0.0.1", freePort, secret, new RemoteCommandRequest { Action = "usb-unlock" });
        Assert.True(usbUnlockRes.Success);
        Assert.False(fakeUsb.Locked);
        Assert.False(usbUnlockRes.Status!.IsUsbLocked);
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
