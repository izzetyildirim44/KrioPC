using System.Diagnostics;
using KrioPC.Core.Services;

namespace KrioPC.Service;

/// <summary>
/// Windows 10/11 Home ve Pro bilgisayarlarda açılış anında (SYSTEM yetkisiyle)
/// korunan klasörleri temiz referans görüntüsüne döndüren hafif başlangıç servisi.
/// </summary>
internal static class Program
{
    private const string TaskName = "KrioPC_AkilliKalkan_Baslangic";

    public static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "--restore";

        return mode switch
        {
            "--install" => InstallStartupTask(),
            "--uninstall" => UninstallStartupTask(),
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

    private static int InstallStartupTask()
    {
        string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "KrioPC.Service.exe");
        string arguments = $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" --restore\" /SC ONSTART /RU SYSTEM /RL HIGHEST /F";
        return RunSchtasks(arguments, "KrioPC başlangıç görevi başarıyla kuruldu.");
    }

    private static int UninstallStartupTask()
    {
        string arguments = $"/Delete /TN \"{TaskName}\" /F";
        return RunSchtasks(arguments, "KrioPC başlangıç görevi kaldırıldı.");
    }

    private static int RunSchtasks(string arguments, string successMessage)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        });

        if (process is null)
            return 1;

        process.WaitForExit(30_000);
        if (process.ExitCode == 0)
        {
            Console.WriteLine(successMessage);
            WriteLog(successMessage);
        }
        else
        {
            string err = process.StandardError.ReadToEnd();
            Console.Error.WriteLine($"Görev zamanlayıcı hatası: {err}");
            WriteLog($"Görev zamanlayıcı hatası: {err}");
        }

        return process.ExitCode;
    }

    private static int PrintUsage()
    {
        Console.WriteLine("KrioPC Akıllı Kalkan Servisi (v0.2)");
        Console.WriteLine("Kullanım:");
        Console.WriteLine("  KrioPC.Service.exe --restore     Korunan klasörleri temiz referansa döndürür.");
        Console.WriteLine("  KrioPC.Service.exe --install     Windows açılış görevini (SYSTEM) kurar.");
        Console.WriteLine("  KrioPC.Service.exe --uninstall   Windows açılış görevini kaldırır.");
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
