using KrioPC.Core.Models;
using KrioPC.Core.Services;

namespace KrioPC.Core.Tests;

public sealed class ExamAndAuditTests : IDisposable
{
    private readonly string _tempDir;

    public ExamAndAuditTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"KrioPC_ExamAudit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void InternetLockService_KuralEkleyipKaldirabilmeliVeYerelAgiHaricTutmali()
    {
        bool ruleActive = false;
        string lastAddArgs = string.Empty;

        var service = new InternetLockService((_, args) =>
        {
            if (args.Contains("show rule"))
                return ruleActive ? (0, $"Rule Name: {InternetLockService.FirewallRuleName}") : (1, "No rules");
            if (args.Contains("add rule"))
            {
                ruleActive = true;
                lastAddArgs = args;
                return (0, "Ok.");
            }
            if (args.Contains("delete rule"))
            {
                ruleActive = false;
                return (0, "Ok.");
            }
            return (1, "Unknown");
        });

        Assert.False(service.IsInternetLocked());

        var lockRes = service.SetInternetLocked(true);
        Assert.True(lockRes.Success);
        Assert.True(service.IsInternetLocked());
        Assert.Contains("dir=out action=block", lastAddArgs);
        Assert.Contains(InternetLockService.PublicInternetRanges, lastAddArgs);

        var unlockRes = service.SetInternetLocked(false);
        Assert.True(unlockRes.Success);
        Assert.False(service.IsInternetLocked());
    }

    [Fact]
    public void AuditLogService_KayitEkleyipOkuyupTemizleyebilmeli()
    {
        string logPath = Path.Combine(_tempDir, "audit.jsonl");
        var audit = new AuditLogService(logPath);

        audit.Append("LAN Toplu", "net-lock", "20 PC", true, "20/20 başarılı");
        audit.Append("Bakım", "auto-shutdown", "OGRENCI-01", true, "17:30 ayarlandı");

        List<AuditLogEntry> items = audit.ReadRecent(10);
        Assert.Equal(2, items.Count);
        Assert.Equal("auto-shutdown", items[0].Action); // En yeni üstte
        Assert.Equal("net-lock", items[1].Action);

        audit.Clear();
        Assert.Empty(audit.ReadRecent(10));
    }

    [Fact]
    public void DriveProtectionInfo_BulutVeCdDvdSuruculeriKorumaDisiOlmali()
    {
        Assert.True(DriveProtectionInfo.IsProtectableDrive(DriveType.Fixed, "NTFS", "Ana"));
        Assert.True(DriveProtectionInfo.IsProtectableDrive(DriveType.Fixed, "NTFS", "SSD256"));

        Assert.False(DriveProtectionInfo.IsProtectableDrive(DriveType.Fixed, "FAT32", "Google Drive"));
        Assert.False(DriveProtectionInfo.IsProtectableDrive(DriveType.Fixed, "AirLiveDrive-7", "OneDrive İzzet Yıldırım"));
        Assert.False(DriveProtectionInfo.IsProtectableDrive(DriveType.CDRom, "CDFS", "Windows_ISO"));
        Assert.False(DriveProtectionInfo.IsProtectableDrive(DriveType.Fixed, "UDF", "DVD_Drive"));
        Assert.False(DriveProtectionInfo.IsProtectableDrive(DriveType.Network, "NTFS", "Shared"));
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
