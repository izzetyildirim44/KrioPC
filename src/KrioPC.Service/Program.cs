using System.Diagnostics;
using KrioPC.Core.Models;
using KrioPC.Core.Network;
using KrioPC.Core.Services;

namespace KrioPC.Service;

/// <summary>
/// KrioPC arka plan servisi:
/// - Home/Pro sistemlerde açılış geri yükleme (--restore / --install)
/// - Tüm Windows 10/11 sistemlerde yerel ağ sınıf ajanı (--agent / --install-agent)
/// </summary>
internal static class Program
{
    private const string RestoreTaskName = "KrioPC_AkilliKalkan_Baslangic";
    private const string AgentTaskName = "KrioPC_YerelAg_Ajani";

    public static async Task<int> Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "--restore";

        return mode switch
        {
            "--install" => InstallTask(RestoreTaskName, "--restore", "KrioPC başlangıç geri yükleme görevi kuruldu."),
            "--uninstall" => UninstallTask(RestoreTaskName, "KrioPC başlangıç geri yükleme görevi kaldırıldı."),
            "--install-agent" => InstallAgentTask(),
            "--uninstall-agent" => UninstallTask(AgentTaskName, "KrioPC yerel ağ ajanı görevi kaldırıldı."),
            "--agent" => await RunLanAgentAsync(),
            "--restore" => RunRestore(),
            _ => PrintUsage()
        };
    }

    private static int RunRestore()
    {
        try
        {
            var settingsService = new SettingsService();
            var engine = new SmartShieldEngine(settingsService);
            int restored = engine.RestoreAllFromBaseline();
            WriteLog($"Başlangıç geri yükleme tamamlandı. Güncellenen/temizlenen öğe sayısı: {restored}");
            return 0;
        }
        catch (Exception ex)
        {
            WriteLog($"Geri yükleme sırasında hata oluştu: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunLanAgentAsync()
    {
        var settingsService = new SettingsService();
        KrioSettings settings = settingsService.Load();

        if (string.IsNullOrWhiteSpace(settings.LanSharedSecret))
        {
            string msg = "Ağ güvenlik anahtarı ayarlanmamış. Önce KrioPC arayüzünden 'Sınıf Yönetimi (LAN)' sekmesinde anahtar belirleyin.";
            Console.Error.WriteLine(msg);
            WriteLog(msg);
            return 1;
        }

        IProtectionEngine engine = ProtectionEngineFactory.CreateAuto(settingsService);
        int port = settings.LanAgentPort > 0 ? settings.LanAgentPort : NetworkDefaults.AgentHttpPort;

        await using var server = new LanAgentServer(
            engine,
            () => settingsService.Load().LanSharedSecret,
            httpPort: port,
            udpPort: NetworkDefaults.DiscoveryUdpPort);

        server.LogMessage += msg =>
        {
            Console.WriteLine(msg);
            WriteLog(msg);
        };

        using var stopSignal = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stopSignal.Cancel();
        };

        try
        {
            server.Start();
            await Task.Delay(Timeout.Infinite, stopSignal.Token);
        }
        catch (OperationCanceledException)
        {
            // Normal kapanış
        }
        catch (Exception ex)
        {
            WriteLog($"Ağ ajanı hatası: {ex.Message}");
            return 1;
        }

        return 0;
    }

    private static int InstallAgentTask()
    {
        // Güvenlik duvarı kurallarını sessizce ekle
        RunCommand("netsh.exe", $"advfirewall firewall add rule name=\"KrioPC Yerel Ağ Ajanı (TCP)\" dir=in action=allow protocol=TCP localport={NetworkDefaults.AgentHttpPort}");
        RunCommand("netsh.exe", $"advfirewall firewall add rule name=\"KrioPC Ağ Keşfi (UDP)\" dir=in action=allow protocol=UDP localport={NetworkDefaults.DiscoveryUdpPort}");

        return InstallTask(AgentTaskName, "--agent", "KrioPC yerel ağ ajanı başlangıç görevi ve güvenlik duvarı kuralları kuruldu.");
    }

    private static int InstallTask(string taskName, string taskArgs, string successMessage)
    {
        string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "KrioPC.Service.exe");
        string arguments = $"/Create /TN \"{taskName}\" /TR \"\\\"{exePath}\\\" {taskArgs}\" /SC ONSTART /RU SYSTEM /RL HIGHEST /F";
        return RunSchtasks(arguments, successMessage);
    }

    private static int UninstallTask(string taskName, string successMessage)
    {
        string arguments = $"/Delete /TN \"{taskName}\" /F";
        return RunSchtasks(arguments, successMessage);
    }

    private static int RunSchtasks(string arguments, string successMessage)
    {
        int code = RunCommand("schtasks.exe", arguments, out string stderr);
        if (code == 0)
        {
            Console.WriteLine(successMessage);
            WriteLog(successMessage);
        }
        else
        {
            Console.Error.WriteLine($"Görev zamanlayıcı hatası: {stderr}");
            WriteLog($"Görev zamanlayıcı hatası: {stderr}");
        }

        return code;
    }

    private static int RunCommand(string fileName, string arguments) => RunCommand(fileName, arguments, out _);

    private static int RunCommand(string fileName, string arguments, out string stderr)
    {
        stderr = string.Empty;
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        });

        if (process is null)
            return 1;

        process.WaitForExit(30_000);
        stderr = process.StandardError.ReadToEnd();
        return process.ExitCode;
    }

    private static int PrintUsage()
    {
        Console.WriteLine("KrioPC Arka Plan ve Yerel Ağ Servisi (v0.3)");
        Console.WriteLine("Kullanım:");
        Console.WriteLine("  KrioPC.Service.exe --restore          Korunan klasörleri temiz referansa döndürür.");
        Console.WriteLine("  KrioPC.Service.exe --install          Home/Pro başlangıç geri yükleme görevini kurar.");
        Console.WriteLine("  KrioPC.Service.exe --uninstall        Home/Pro başlangıç görevini kaldırır.");
        Console.WriteLine("  KrioPC.Service.exe --agent            Yerel ağ sınıf ajanını başlatır.");
        Console.WriteLine("  KrioPC.Service.exe --install-agent    Yerel ağ ajanını açılış görevi olarak kurar.");
        Console.WriteLine("  KrioPC.Service.exe --uninstall-agent  Yerel ağ ajanı görevini kaldırır.");
        return 0;
    }

    private static void WriteLog(string message)
    {
        try
        {
            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "KrioPC");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "service.log");
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Günlük yazılamazsa işlemi engelleme
        }
    }
}
