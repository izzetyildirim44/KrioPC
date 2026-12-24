using System.Diagnostics;
using System.ServiceProcess;
using KrioPC.Core.Models;
using KrioPC.Core.Network;
using KrioPC.Core.Security;
using KrioPC.Core.Services;
using Microsoft.Win32;

namespace KrioPC.Service;

/// <summary>
/// KrioPC arka plan servisi (v0.4):
/// - Home/Pro sistemlerde açılış geri yükleme (--restore / --install)
/// - Tüm Windows 10/11 sistemlerde yerel ağ sınıf ajanı (--agent / --install-agent)
/// - Tek seferlik çözme sonrası otomatik dondurma (--auto-refreeze)
/// - Zamanlı bakım başlatma ve bitirme (--maintenance-start / --maintenance-end)
/// </summary>
internal static class Program
{
    private const string RestoreTaskName = "KrioPC_AkilliKalkan_Baslangic";
    private const string AgentTaskName = "KrioPC_YerelAg_Ajani";
    private const string TrayTaskName = "KrioPC_Tepsi_Baslangic";

    public static async Task<int> Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "--restore";

        return mode switch
        {
            "--service" => RunNativeService(),
            "--install" => InstallSmartShieldProtection(),
            "--uninstall" => UninstallSmartShieldProtection(),
            "--install-tray" => InstallTrayTask(),
            "--uninstall-tray" => UninstallTask(TrayTaskName, "KrioPC tepsi başlangıç görevi kaldırıldı."),
            "--install-agent" => InstallAgentTask(),
            "--uninstall-agent" => UninstallTask(AgentTaskName, "KrioPC yerel ağ ajanı görevi kaldırıldı."),
            "--uninstall-all" => UninstallAll(),
            "--verify-password" => VerifyAdminPassword(args.Length > 1 ? args[1] : string.Empty),
            "--agent" => await RunLanAgentAsync(),
            "--restore" => RunRestore(),
            "--auto-refreeze" => await RunAutoRefreezeAsync(),
            "--maintenance-start" => await RunMaintenanceStartAsync(),
            "--maintenance-end" => await RunMaintenanceEndAsync(),
            _ => PrintUsage()
        };
    }

    private static int RunNativeService()
    {
        try
        {
            ServiceBase.Run(new KrioPcWindowsService(WriteLog));
            return 0;
        }
        catch (Exception ex)
        {
            WriteLog($"Windows servisi çalıştırılamadı: {ex.Message}");
            return 1;
        }
    }

    private static int InstallSmartShieldProtection()
    {
        string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "KrioPC.Service.exe");
        string svcName = KrioPcWindowsService.NativeServiceName;

        // Kapanışta geri yüklemenin her zaman tetiklenmesi için Windows Hızlı Başlatma'yı (Fast Startup) kapat
        DisableWindowsFastStartup();

        int queryCode = RunCommand("sc.exe", $"query \"{svcName}\"");
        int code;
        if (queryCode == 0)
        {
            RunCommand("sc.exe", $"stop \"{svcName}\"");
            code = RunCommand("sc.exe", $"config \"{svcName}\" binPath= \"\\\"{exePath}\\\" --service\" start= auto DisplayName= \"KrioPC System Protection Service\"");
        }
        else
        {
            code = RunCommand("sc.exe", $"create \"{svcName}\" binPath= \"\\\"{exePath}\\\" --service\" start= auto DisplayName= \"KrioPC System Protection Service\"");
        }

        if (code == 0)
        {
            RunCommand("sc.exe", $"description \"{svcName}\" \"KrioPC Smart Shield pre-desktop and shutdown restore service.\"");
            RunCommand("sc.exe", $"start \"{svcName}\"");
            RunCommand("schtasks.exe", $"/Delete /TN \"{RestoreTaskName}\" /F");
            WriteLog("KrioPC yerel Windows Hizmeti (KrioPCService) kuruldu ve başlatıldı.");
            return 0;
        }

        WriteLog("Yerel Windows hizmeti kurulamadı; yedek zamanlanmış görev kuruluyor.");
        return InstallTask(RestoreTaskName, "--restore", "KrioPC başlangıç geri yükleme görevi kuruldu.");
    }

    private static int UninstallSmartShieldProtection()
    {
        string svcName = KrioPcWindowsService.NativeServiceName;
        RunCommand("sc.exe", $"stop \"{svcName}\"");
        RunCommand("sc.exe", $"delete \"{svcName}\"");
        UninstallTask(RestoreTaskName, "KrioPC başlangıç geri yükleme görevi kaldırıldı.");
        WriteLog("KrioPC yerel Windows Hizmeti (KrioPCService) kaldırıldı.");
        return 0;
    }

    private static void DisableWindowsFastStartup()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Session Manager\Power",
                writable: true);
            key?.SetValue("HiberbootEnabled", 0, RegistryValueKind.DWord);
        }
        catch
        {
            // Yetki yoksa sessizce devam et
        }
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

    private static async Task<int> RunAutoRefreezeAsync()
    {
        try
        {
            var settingsService = new SettingsService();
            KrioSettings settings = settingsService.Load();
            if (!settings.PendingOneTimeRefreeze)
                return 0;

            IProtectionEngine engine = ProtectionEngineFactory.CreateAuto(settingsService);
            OperationResult result = await engine.EnableFilterAsync();

            if (result.Success)
            {
                settings.PendingOneTimeRefreeze = false;
                settingsService.Save(settings);
                RunCommand("schtasks.exe", $"/Delete /TN \"{MaintenanceService.OneTimeRefreezeTaskName}\" /F");
                WriteLog("Tek seferlik çözme tamamlandı; bir sonraki yeniden başlatma için koruma yeniden etkinleştirildi.");
                return 0;
            }

            WriteLog($"Otomatik tekrar dondurma başarısız oldu: {result.Message}");
            return 1;
        }
        catch (Exception ex)
        {
            WriteLog($"Otomatik tekrar dondurma hatası: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunMaintenanceStartAsync()
    {
        try
        {
            var settingsService = new SettingsService();
            IProtectionEngine engine = ProtectionEngineFactory.CreateAuto(settingsService);
            OperationResult result = await engine.DisableFilterAsync();
            WriteLog($"Zamanlı bakım başlatıldı (koruma kapatıldı): {result.Message}");
            if (result.Success && result.RequiresRestart)
            {
                await engine.RestartComputerAsync();
            }
            return result.Success ? 0 : 1;
        }
        catch (Exception ex)
        {
            WriteLog($"Bakım başlatma hatası: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunMaintenanceEndAsync()
    {
        try
        {
            var settingsService = new SettingsService();
            IProtectionEngine engine = ProtectionEngineFactory.CreateAuto(settingsService);
            OperationResult result = await engine.EnableFilterAsync();
            WriteLog($"Zamanlı bakım tamamlandı (koruma açıldı): {result.Message}");
            if (result.Success && result.RequiresRestart)
            {
                await engine.RestartComputerAsync();
            }
            return result.Success ? 0 : 1;
        }
        catch (Exception ex)
        {
            WriteLog($"Bakım bitirme hatası: {ex.Message}");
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

    private static int InstallTrayTask()
    {
        string serviceDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        string appExePath = Path.Combine(serviceDir, "KrioPC.App.exe");
        // Yönetici yetkili uygulamanın oturum açılışında UAC engeline takılmadan sistem tepsisinde başlaması için ONLOGON + RL HIGHEST kullanılır
        string arguments = $"/Create /TN \"{TrayTaskName}\" /TR \"\\\"{appExePath}\\\" --minimized\" /SC ONLOGON /RL HIGHEST /F";
        return RunSchtasks(arguments, "KrioPC sistem tepsisi başlangıç görevi kuruldu.");
    }

    private static int InstallAgentTask()
    {
        RunCommand("netsh.exe", $"advfirewall firewall add rule name=\"KrioPC Yerel Ağ Ajanı (TCP)\" dir=in action=allow protocol=TCP localport={NetworkDefaults.AgentHttpPort}");
        RunCommand("netsh.exe", $"advfirewall firewall add rule name=\"KrioPC Ağ Keşfi (UDP)\" dir=in action=allow protocol=UDP localport={NetworkDefaults.DiscoveryUdpPort}");

        return InstallTask(AgentTaskName, "--agent", "KrioPC yerel ağ ajanı başlangıç görevi ve güvenlik duvarı kuralları kuruldu.");
    }

    private static int VerifyAdminPassword(string enteredPassword)
    {
        try
        {
            var settingsService = new SettingsService();
            KrioSettings settings = settingsService.Load();
            if (!settings.HasPassword)
                return 0; // İlk kurulum henüz yapılmadıysa kaldırmaya izin ver

            bool ok = PasswordHasher.Verify(
                enteredPassword,
                settings.PasswordHash ?? string.Empty,
                settings.PasswordSalt ?? string.Empty);
            return ok ? 0 : 2;
        }
        catch
        {
            return 2;
        }
    }

    private static int UninstallAll()
    {
        string[] tasks =
        [
            RestoreTaskName,
            AgentTaskName,
            TrayTaskName,
            MaintenanceService.MaintenanceStartTaskName,
            MaintenanceService.MaintenanceEndTaskName,
            MaintenanceService.OneTimeRefreezeTaskName
        ];

        foreach (string task in tasks)
        {
            RunCommand("schtasks.exe", $"/Delete /TN \"{task}\" /F");
        }

        RunCommand("sc.exe", $"stop \"{KrioPcWindowsService.NativeServiceName}\"");
        RunCommand("sc.exe", $"delete \"{KrioPcWindowsService.NativeServiceName}\"");
        RunCommand("netsh.exe", "advfirewall firewall delete rule name=\"KrioPC Yerel Ağ Ajanı (TCP)\"");
        RunCommand("netsh.exe", "advfirewall firewall delete rule name=\"KrioPC Ağ Keşfi (UDP)\"");
        WriteLog("Tüm KrioPC servisleri, zamanlanmış görevleri ve güvenlik duvarı kuralları kaldırıldı.");
        return 0;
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
        Console.WriteLine("KrioPC Arka Plan ve Yerel Ağ Servisi (v0.4)");
        Console.WriteLine("Kullanım:");
        Console.WriteLine("  KrioPC.Service.exe --restore            Korunan klasörleri temiz referansa döndürür.");
        Console.WriteLine("  KrioPC.Service.exe --install            Home/Pro başlangıç geri yükleme görevini kurar.");
        Console.WriteLine("  KrioPC.Service.exe --uninstall          Home/Pro başlangıç görevini kaldırır.");
        Console.WriteLine("  KrioPC.Service.exe --agent              Yerel ağ sınıf ajanını başlatır.");
        Console.WriteLine("  KrioPC.Service.exe --install-agent      Yerel ağ ajanını açılış görevi olarak kurar.");
        Console.WriteLine("  KrioPC.Service.exe --uninstall-agent    Yerel ağ ajanı görevini kaldırır.");
        Console.WriteLine("  KrioPC.Service.exe --auto-refreeze      Tek seferlik çözme sonrası korumayı yeniden açar.");
        Console.WriteLine("  KrioPC.Service.exe --maintenance-start  Zamanlı bakım penceresini başlatır.");
        Console.WriteLine("  KrioPC.Service.exe --maintenance-end    Zamanlı bakımı bitirip sistemi dondurur.");
        Console.WriteLine("  KrioPC.Service.exe --uninstall-all      Tüm görevleri ve güvenlik duvarı kurallarını siler.");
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
