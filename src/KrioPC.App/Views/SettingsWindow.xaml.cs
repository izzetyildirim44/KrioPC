using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KrioPC.Core.Localization;
using KrioPC.Core.Models;
using KrioPC.Core.Security;
using KrioPC.Core.Services;
using MessageBox = KrioPC.App.Views.KrioDialog;

namespace KrioPC.App.Views;

public partial class SettingsWindow : Window
{
    private const string TrayTaskName = "KrioPC_Tepsi_Baslangic";

    private readonly SettingsService _settingsService;
    private readonly LicenseService _licenseService;
    private readonly UpdateManifest? _pendingUpdate;
    private readonly Action<string> _onLanguageChanged;
    private readonly Func<Task> _onCheckUpdatesRequested;
    private readonly Action _onChangePasswordRequested;
    private readonly Action _onManageLicenseRequested;
    private bool _initializing = true;
    private bool _trayStartupActive;

    public SettingsWindow(
        SettingsService settingsService,
        LicenseService licenseService,
        UpdateManifest? pendingUpdate,
        Action<string> onLanguageChanged,
        Func<Task> onCheckUpdatesRequested,
        Action onChangePasswordRequested,
        Action onManageLicenseRequested)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _licenseService = licenseService;
        _pendingUpdate = pendingUpdate;
        _onLanguageChanged = onLanguageChanged;
        _onCheckUpdatesRequested = onCheckUpdatesRequested;
        _onChangePasswordRequested = onChangePasswordRequested;
        _onManageLicenseRequested = onManageLicenseRequested;

        LanguageComboBox.ItemsSource = LocalizationService.SupportedLanguages;
        LanguageComboBox.SelectedValue = LocalizationService.Instance.CurrentLanguage;
        _initializing = false;

        RefreshUpdateUi();
        if (_pendingUpdate is not null)
        {
            StartGreenPulse(UpdateActionButton);
        }

        RefreshLicenseSummaryUi();
        RefreshTrayStartupUi();
        RefreshAuditLog();
        RefreshManualLanguageLabel();
    }

    private void RefreshLicenseSummaryUi()
    {
        LicenseStatus status = _licenseService.Evaluate();
        LicenseSummaryText.Text = status.Message;
    }

    private void RefreshUpdateUi()
    {
        var loc = LocalizationService.Instance;
        Version currentVer = UpdateService.GetCurrentVersion();
        if (_pendingUpdate is not null)
        {
            UpdateStatusText.Text = loc.Format("SettingsUpdateReady", _pendingUpdate.Version, currentVer);
            UpdateActionButton.Content = loc.Format("SettingsUpdateNowBtn", _pendingUpdate.Version);
        }
        else
        {
            UpdateStatusText.Text = loc.Format("SettingsUpdateCurrent", currentVer);
            UpdateActionButton.Content = loc["SettingsUpdateCheckBtn"];
        }
    }

    private static bool QueryTrayStartupTask()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TrayTaskName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            p?.WaitForExit(5_000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private void RefreshTrayStartupUi()
    {
        var loc = LocalizationService.Instance;
        _trayStartupActive = QueryTrayStartupTask();

        if (_trayStartupActive)
        {
            TrayStartupButton.Style = (Style)FindResource("SuccessButton");
            TrayStartupButton.Content = loc["SettingsTrayActiveBtn"];
            TrayStatusDot.Fill = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            TrayStartupCard.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 163, 74));
            TrayStartupStatusText.Text = loc["SettingsTrayActiveDesc"];
        }
        else
        {
            TrayStartupButton.Style = (Style)FindResource("SecondaryButton");
            TrayStartupButton.Content = loc["SettingsTrayEnableBtn"];
            TrayStatusDot.Fill = new SolidColorBrush(System.Windows.Media.Color.FromRgb(100, 116, 139));
            TrayStartupCard.BorderBrush = (System.Windows.Media.Brush)FindResource("CardBorderBrush");
            TrayStartupStatusText.Text = loc["SettingsTrayInactiveDesc"];
        }
    }

    private static void StartGreenPulse(System.Windows.Controls.Button btn)
    {
        var pulseBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 163, 74));
        var anim = new ColorAnimation
        {
            From = System.Windows.Media.Color.FromRgb(22, 163, 74),
            To = System.Windows.Media.Color.FromRgb(74, 222, 128),
            Duration = new Duration(TimeSpan.FromMilliseconds(750)),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        pulseBrush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
        btn.Background = pulseBrush;
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || LanguageComboBox.SelectedValue is not string code)
            return;

        _onLanguageChanged(code);
        RefreshUpdateUi();
        RefreshLicenseSummaryUi();
        RefreshTrayStartupUi();
        RefreshAuditLog();
        RefreshManualLanguageLabel();
    }

    private void ManageLicenseButton_Click(object sender, RoutedEventArgs e)
    {
        _onManageLicenseRequested();
        RefreshLicenseSummaryUi();
    }

    private async void UpdateActionButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
        await _onCheckUpdatesRequested();
    }

    private void ChangePasswordButton_Click(object sender, RoutedEventArgs e)
    {
        _onChangePasswordRequested();
    }

    private void TrayStartupButton_Click(object sender, RoutedEventArgs e)
    {
        string serviceExe = Path.Combine(AppContext.BaseDirectory, "KrioPC.Service.exe");
        if (!File.Exists(serviceExe))
        {
            MessageBox.Show(LocalizationService.Instance["ErrServiceExeMissing"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string arg = _trayStartupActive ? "--uninstall-tray" : "--install-tray";
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = serviceExe,
            Arguments = arg,
            UseShellExecute = false,
            CreateNoWindow = true
        });
        p?.WaitForExit(15_000);

        RefreshTrayStartupUi();

        if (p?.ExitCode != 0)
        {
            MessageBox.Show(
                LocalizationService.Instance["ErrTrayTaskUpdateFailed"],
                "KrioPC",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ExpandAllGuides_Click(object sender, RoutedEventArgs e) => SetAllGuidesExpanded(true);

    private void CollapseAllGuides_Click(object sender, RoutedEventArgs e) => SetAllGuidesExpanded(false);

    private void SetAllGuidesExpanded(bool expanded)
    {
        foreach (object child in GuideStackPanel.Children)
        {
            if (child is Expander exp)
                exp.IsExpanded = expanded;
        }
    }

    private void RefreshAuditLog()
    {
        AuditLogListBox.ItemsSource = new AuditLogService().ReadRecent(200);
    }

    private void RefreshAuditLog_Click(object sender, RoutedEventArgs e) => RefreshAuditLog();

    private void ClearAuditLog_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(LocalizationService.Instance["AuditConfirmClear"], "KrioPC", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        new AuditLogService().Clear();
        RefreshAuditLog();
    }

    private void RefreshManualLanguageLabel()
    {
        var loc = LocalizationService.Instance;
        string code = loc.CurrentLanguage;
        string native = LocalizationService.SupportedLanguages
            .FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase))?.NativeName ?? code.ToUpperInvariant();
        ManualSelectedLangText.Text = loc.Format("ManualCurrentLangLabel", $"{native} ({code.ToUpperInvariant()})");
    }

    private void DownloadCompleteManual_Click(object sender, RoutedEventArgs e)
    {
        string code = LocalizationService.Instance.CurrentLanguage.ToLowerInvariant();
        OpenUrl($"https://evrakhane.com.tr/kriopc/manuals/KrioPC_Complete_Guide_{code}.pdf");
    }

    private void DownloadLanManual_Click(object sender, RoutedEventArgs e)
    {
        string code = LocalizationService.Instance.CurrentLanguage.ToLowerInvariant();
        OpenUrl($"https://evrakhane.com.tr/kriopc/manuals/KrioPC_LAN_Guide_{code}.pdf");
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
