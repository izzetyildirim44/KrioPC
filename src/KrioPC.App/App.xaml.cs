using System.IO;
using System.Windows;
using System.Windows.Threading;
using KrioPC.App.Views;
using KrioPC.Core.Localization;
using KrioPC.Core.Services;
using Application = System.Windows.Application;
using MessageBox = KrioPC.App.Views.KrioDialog;

namespace KrioPC.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        RegisterGlobalExceptionHandlers();
        UpdateService.CleanupOldUpdateArtifacts();
        base.OnStartup(e);

        bool lockScreenMode = e.Args.Any(a => a.Equals("--lock-screen", StringComparison.OrdinalIgnoreCase));
        if (lockScreenMode)
        {
            var lockWindow = new LockScreenWindow();
            MainWindow = lockWindow;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            lockWindow.Show();
            return;
        }

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        var settingsService = new SettingsService();
        var settings = settingsService.Load();
        LocalizationService.Instance.SetLanguage(settings.LanguageCode);

        if (!startMinimized || !settings.HasPassword)
        {
            var passwordMode = settings.HasPassword
                ? PasswordDialogMode.Login
                : PasswordDialogMode.InitialSetup;

            var passwordWindow = new PasswordWindow(settingsService, passwordMode);
            bool? authenticated = passwordWindow.ShowDialog();

            if (authenticated != true)
            {
                Shutdown();
                return;
            }
        }

        IProtectionEngine engine = ProtectionEngineFactory.CreateAuto(settingsService);
        var mainWindow = new MainWindow(engine, settingsService, startMinimized);
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        if (startMinimized)
        {
            mainWindow.InitializeHidden();
        }
        else
        {
            mainWindow.Show();
        }
    }

    private void RegisterGlobalExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            WriteCrashLog("UI", args.Exception);
            var loc = LocalizationService.Instance;
            MessageBox.Show(
                loc.Format("MsgUnexpectedCrash", args.Exception.Message),
                loc["MsgTitleError"],
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                WriteCrashLog("AppDomain", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrashLog("TaskScheduler", args.Exception);
            args.SetObserved();
        };
    }

    private static void WriteCrashLog(string source, Exception ex)
    {
        try
        {
            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "KrioPC");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "app-error.log");
            File.AppendAllText(
                logPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Günlük yazılamazsa uygulamayı engelleme
        }
    }
}
