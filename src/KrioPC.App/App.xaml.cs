using System.Windows;
using KrioPC.App.Views;
using KrioPC.Core.Licensing;
using KrioPC.Core.Localization;
using KrioPC.Core.Services;
using Application = System.Windows.Application;

namespace KrioPC.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        var settingsService = new SettingsService();
        var settings = settingsService.Load();
        LocalizationService.Instance.SetLanguage(settings.LanguageCode);

        // 7 günlük deneme / ECDSA lisans kontrolü
        var licenseService = new LicenseService(settingsService);
        LicenseStatus licenseStatus = licenseService.EvaluateCurrentStatus();
        if (!licenseStatus.IsAccessAllowed)
        {
            var licenseWindow = new LicenseWindow(licenseService, requireActivation: true);
            bool? activated = licenseWindow.ShowDialog();
            if (activated != true)
            {
                Shutdown();
                return;
            }
        }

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
}
