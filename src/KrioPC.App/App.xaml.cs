using System.Windows;
using KrioPC.App.Views;
using KrioPC.Core.Services;

namespace KrioPC.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var settingsService = new SettingsService();
        var settings = settingsService.Load();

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

        var engine = new UwfProtectionEngine();
        var mainWindow = new MainWindow(engine, settingsService);
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        mainWindow.Show();
    }
}
