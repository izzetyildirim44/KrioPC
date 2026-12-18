using System.Diagnostics;
using KrioPC.Core.Models;

namespace KrioPC.Core.Services;

public interface IInternetLockService
{
    bool IsInternetLocked();
    OperationResult SetInternetLocked(bool locked);
}

/// <summary>
/// Sınav modu için Windows Güvenlik Duvarı üzerinden yalnızca dış internet erişimini (RFC1918 dışı)
/// tek tıkla engeller; yerel ağ (LAN) ve KrioPC öğretmen konsolu iletişimini kesmez.
/// </summary>
public sealed class InternetLockService : IInternetLockService
{
    public const string FirewallRuleName = "KrioPC_SinavModu_InternetKilidi";

    // RFC1918 özel ağları (10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16) ve loopback (127.0.0.0/8) hariç tüm genel IP aralıkları
    public const string PublicInternetRanges =
        "0.0.0.0-9.255.255.255,11.0.0.0-126.255.255.255,128.0.0.0-172.15.255.255,172.32.0.0-192.167.255.255,192.169.0.0-223.255.255.255";

    private readonly Func<string, string, (int ExitCode, string Output)> _commandRunner;

    public InternetLockService(Func<string, string, (int ExitCode, string Output)>? commandRunner = null)
    {
        _commandRunner = commandRunner ?? RunNetsh;
    }

    public bool IsInternetLocked()
    {
        var (exitCode, output) = _commandRunner("netsh.exe", $"advfirewall firewall show rule name=\"{FirewallRuleName}\"");
        return exitCode == 0 && output.Contains(FirewallRuleName, StringComparison.OrdinalIgnoreCase);
    }

    public OperationResult SetInternetLocked(bool locked)
    {
        try
        {
            if (locked)
            {
                // Önce varsa eski kuralı temizle, ardından temiz kural ekle
                _commandRunner("netsh.exe", $"advfirewall firewall delete rule name=\"{FirewallRuleName}\"");
                var (code, output) = _commandRunner(
                    "netsh.exe",
                    $"advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=out action=block remoteip={PublicInternetRanges} enable=yes");

                return code == 0
                    ? new OperationResult(true, "Sınav Modu: Dış internet erişimi kilitlendi (yerel ağ erişimi açık).")
                    : new OperationResult(false, $"İnternet kilidi uygulanamadı: {output}");
            }
            else
            {
                var (code, output) = _commandRunner(
                    "netsh.exe",
                    $"advfirewall firewall delete rule name=\"{FirewallRuleName}\"");

                bool stillLocked = IsInternetLocked();
                return !stillLocked
                    ? new OperationResult(true, "İnternet kilidi kaldırıldı; internet erişimi tekrar açık.")
                    : new OperationResult(false, $"İnternet kilidi kaldırılamadı ({code}): {output}");
            }
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"İnternet kilidi hatası: {ex.Message}");
        }
    }

    private static (int ExitCode, string Output) RunNetsh(string fileName, string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        if (p is null)
            return (-1, "netsh başlatılamadı.");

        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = p.StandardError.ReadToEnd();
        p.WaitForExit(10_000);
        return (p.ExitCode, string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout}\n{stderr}");
    }
}
