using System.Collections.ObjectModel;
using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KrioPC.App.Services;
using KrioPC.App.Views;
using KrioPC.Core.Localization;
using KrioPC.Core.Models;
using KrioPC.Core.Network;
using KrioPC.Core.Security;
using KrioPC.Core.Services;
using Microsoft.Win32;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using MessageBox = KrioPC.App.Views.KrioDialog;

namespace KrioPC.App;

public partial class MainWindow : Window
{
    private readonly IProtectionEngine _engine;
    private readonly SettingsService _settingsService;
    private readonly UsbStorageService _usbStorageService;
    private readonly MaintenanceService _maintenanceService;
    private readonly UpdateService _updateService;
    private readonly LicenseService _licenseService;
    private readonly TrayIconService _trayIconService;
    private readonly GlobalHotkeyService _hotkeyService;
    private readonly LanConsoleClient _lanConsoleClient;
    private readonly ObservableCollection<AgentStatusDto> _lanAgents = [];
    private LanAgentServer? _lanAgentServer;
    private ProtectionOverview? _currentOverview;
    private UpdateManifest? _pendingUpdate;
    private bool _updateAppliedInBackground;
    private string? _appliedUpdateVersion;
    private bool _isExplicitExit;
    private bool _hasShownTrayBalloon;
    private bool _isUnlockPromptOpen;

    public MainWindow(IProtectionEngine engine, SettingsService settingsService, bool startMinimized = false)
    {
        InitializeComponent();
        _engine = engine;
        _settingsService = settingsService;
        _usbStorageService = new UsbStorageService();
        _maintenanceService = new MaintenanceService(settingsService);
        _updateService = new UpdateService();
        _licenseService = new LicenseService(settingsService);
        _trayIconService = new TrayIconService();
        _hotkeyService = new GlobalHotkeyService();
        _lanConsoleClient = new LanConsoleClient();
        LanAgentsListBox.ItemsSource = _lanAgents;

        RefreshDynamicLocalizedTexts();
        RefreshLicenseUi();
        InitializeLanSettings();
        InitializeMaintenanceAndUsbUi();

        _trayIconService.OpenRequested += (_, _) => Dispatcher.Invoke(PromptAndShowWindow);
        _trayIconService.RefreshRequested += async (_, _) => await Dispatcher.InvokeAsync(RefreshStateAsync);
        _trayIconService.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApplication);
        _hotkeyService.HotkeyPressed += (_, _) => Dispatcher.Invoke(PromptAndShowWindow);

        SourceInitialized += (_, _) => _hotkeyService.Register(this);

        if (!startMinimized)
        {
            Loaded += async (_, _) =>
            {
                await RefreshStateAsync();
                _ = CheckForUpdatesSilentlyAsync();
            };
        }
    }

    /// <summary>
    /// Uygulama --minimized parametresiyle açıldığında pencereyi göstermeden kısayolu ve tepsiyi başlatır.
    /// </summary>
    public async void InitializeHidden()
    {
        _hotkeyService.Register(this);
        await RefreshStateAsync();
        _ = CheckForUpdatesSilentlyAsync();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExplicitExit)
        {
            e.Cancel = true;
            Hide();

            if (!_hasShownTrayBalloon)
            {
                _hasShownTrayBalloon = true;
                var loc = LocalizationService.Instance;
                _trayIconService.ShowBalloon(loc["TrayBalloonTitle"], loc["TrayBalloonBody"]);
            }
            return;
        }

        _hotkeyService.Dispose();
        _trayIconService.Dispose();
        _lanConsoleClient.Dispose();
        _updateService.Dispose();
        if (_lanAgentServer is not null)
        {
            _ = _lanAgentServer.StopAsync();
        }
        base.OnClosing(e);
    }

    private void PromptAndShowWindow()
    {
        if (IsVisible)
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            return;
        }

        if (_isUnlockPromptOpen)
            return;

        _isUnlockPromptOpen = true;
        try
        {
            var loginDialog = new PasswordWindow(_settingsService, PasswordDialogMode.Login);
            if (loginDialog.ShowDialog() == true)
            {
                Show();
                WindowState = WindowState.Normal;
                Activate();
                _ = RefreshStateAsync();
            }
        }
        finally
        {
            _isUnlockPromptOpen = false;
        }
    }

    private void ExitApplication()
    {
        _isExplicitExit = true;
        Close();
        Application.Current.Shutdown();
    }

    private async Task RefreshStateAsync()
    {
        var loc = LocalizationService.Instance;
        SetBusy(true, loc["StatusReadingSystem"]);
        try
        {
            _currentOverview = await _engine.GetOverviewAsync();
            BindOverview(_currentOverview);
            SetBusy(false, loc["StatusUpdated"]);
        }
        catch (Exception ex)
        {
            SetBusy(false, loc.Format("StatusReadError", ex.Message));
        }
    }

    private void BindOverview(ProtectionOverview overview)
    {
        var loc = LocalizationService.Instance;
        EngineModeBadgeText.Text = overview.EngineMode;
        WindowsInfoText.Text = loc.Format("OsLabel", overview.WindowsCaption);

        if (overview.IsUwfEngine && !overview.IsUwfInstalled)
        {
            OverallStatusTitle.Text = loc["StatusUwfNotInstalled"];
            StatusIndicatorDot.Fill = (Brush)FindResource("WarningBrush");
            OverallStatusSubtitle.Text = loc["SubUwfNotInstalled"];
            EnableUwfFeatureButton.Visibility = Visibility.Visible;
            OneTimeThawButton.Visibility = Visibility.Collapsed;
            ToggleFilterButton.Visibility = Visibility.Collapsed;
            _trayIconService.UpdateState(TrayVisualState.PendingOrWarning, $"KrioPC — {loc["StatusUwfNotInstalled"]}");
        }
        else
        {
            EnableUwfFeatureButton.Visibility = Visibility.Collapsed;
            ToggleFilterButton.Visibility = Visibility.Visible;

            if (overview.IsFilterEnabledNextBoot)
            {
                OverallStatusTitle.Text = overview.IsFilterEnabledCurrent ? loc["StatusProtected"] : loc["StatusPendingProtect"];
                StatusIndicatorDot.Fill = (Brush)FindResource("SuccessBrush");
                OverallStatusSubtitle.Text = overview.IsFilterEnabledCurrent ? loc["SubProtected"] : loc["SubPendingProtect"];
                OneTimeThawButton.Visibility = Visibility.Visible;
                ToggleFilterButton.Content = loc["BtnDisableProtection"];
                ToggleFilterButton.Style = (Style)FindResource("DangerButton");

                TrayVisualState trayState = overview.IsRestartRequired
                    ? TrayVisualState.PendingOrWarning
                    : TrayVisualState.Protected;
                _trayIconService.UpdateState(trayState, $"KrioPC — {OverallStatusTitle.Text}");
            }
            else
            {
                OverallStatusTitle.Text = overview.IsFilterEnabledCurrent ? loc["StatusPendingUnprotect"] : loc["StatusUnprotected"];
                StatusIndicatorDot.Fill = (Brush)FindResource("DangerBrush");
                OverallStatusSubtitle.Text = overview.IsFilterEnabledCurrent ? loc["SubPendingUnprotect"] : loc["SubUnprotected"];
                OneTimeThawButton.Visibility = Visibility.Collapsed;
                ToggleFilterButton.Content = loc["BtnEnableProtection"];
                ToggleFilterButton.Style = (Style)FindResource("SuccessButton");

                TrayVisualState trayState = overview.IsRestartRequired
                    ? TrayVisualState.PendingOrWarning
                    : TrayVisualState.Unprotected;
                _trayIconService.UpdateState(trayState, $"KrioPC — {OverallStatusTitle.Text}");
            }
        }

        RestartBanner.Visibility = overview.IsRestartRequired ? Visibility.Visible : Visibility.Collapsed;

        DrivesItemsControl.ItemsSource = overview.Drives;
        ExclusionsListBox.ItemsSource = null;
        ExclusionsListBox.ItemsSource = overview.Exclusions;
        ExclusionsCountBadge.Text = overview.Exclusions.Count.ToString();
        ExclusionsEmptyHint.Visibility = overview.Exclusions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        OverlaySummaryText.Text = overview.Overlay.SummaryText;
        OverlayProgressBar.Value = overview.Overlay.UsagePercentage;
        OverlaySizeTextBox.Text = overview.Overlay.MaxSizeMb.ToString();
        OverlayTypeComboBox.SelectedIndex = overview.Overlay.OverlayType.Equals("Disk", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
    }

    private async Task CheckForUpdatesSilentlyAsync()
    {
        try
        {
            string manifestUrl = _settingsService.Load().UpdateManifestUrl;
            UpdateCheckResult check = await _updateService.CheckForUpdatesAsync(manifestUrl);
            if (!check.Success || !check.UpdateAvailable || check.Latest is null)
                return;

            _pendingUpdate = check.Latest;
            Dispatcher.Invoke(() => ActivateGreenPulseUpdateButton(check.Latest.Version));

            // Yama paketi varsa arka planda otomatik indirip diske kalıcı uygula, ardından kendini kapatıp yeni sürümle yeniden başlat
            if (check.Latest.HasPatchPackage)
            {
                var (ok, updatedCount, msg) = await _updateService.ApplyHotSwapPatchAsync(check.Latest);
                if (ok)
                {
                    _updateAppliedInBackground = true;
                    _appliedUpdateVersion = check.Latest.Version;
                    Dispatcher.Invoke(() =>
                    {
                        FooterStatusText.Text = msg;
                        if (updatedCount > 0)
                        {
                            bool wasHidden = !IsVisible;
                            UpdateService.RestartCurrentApplication(startMinimized: wasHidden);
                            ExitApplication();
                        }
                    });
                }
            }
        }
        catch
        {
            // Arka plan kontrolünde ağ hatası sessizce yok sayılır
        }
    }

    private void ActivateGreenPulseUpdateButton(string latestVersion)
    {
        var loc = LocalizationService.Instance;
        SettingsButton.ToolTip = loc.Format("UpdateReadySettingsTooltip", latestVersion);
        SettingsUpdateDot.Visibility = Visibility.Visible;

        var pulseBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 163, 74));
        var animation = new ColorAnimation
        {
            From = System.Windows.Media.Color.FromRgb(22, 163, 74),
            To = System.Windows.Media.Color.FromRgb(74, 222, 128),
            Duration = new Duration(TimeSpan.FromMilliseconds(750)),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };

        pulseBrush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
        SettingsButton.Background = pulseBrush;

        // Yenile butonunun solundaki "Güncelleme Mevcut" uyarısını yanıp sönen şekilde göster
        UpdateAvailableButton.Visibility = Visibility.Visible;
        UpdateAvailableButton.ToolTip = loc.Format("UpdateReadyButtonTooltip", latestVersion);
        UpdateAvailableButton.Background = pulseBrush;
        var blinkAnimation = new DoubleAnimation
        {
            From = 1.0,
            To = 0.55,
            Duration = new Duration(TimeSpan.FromMilliseconds(650)),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        UpdateAvailableButton.BeginAnimation(OpacityProperty, blinkAnimation);

        FooterStatusText.Text = loc.Format("UpdateReadyFooter", latestVersion);
    }

    private async void UpdateAvailableButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await CheckAndApplyUpdatesAsync();
        }
        catch (Exception ex)
        {
            var loc = LocalizationService.Instance;
            MessageBox.Show(
                loc.Format("UpdateStartError", ex.Message),
                loc["MsgTitleError"],
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void LicenseBadgeButton_Click(object sender, RoutedEventArgs e)
    {
        OpenLicenseDialog();
    }

    private void OpenLicenseDialog()
    {
        var dialog = new LicenseWindow(_licenseService)
        {
            Owner = this
        };
        dialog.ShowDialog();
        RefreshLicenseUi();
    }

    private void RefreshLicenseUi()
    {
        var loc = LocalizationService.Instance;
        LicenseStatus status = _licenseService.Evaluate();
        switch (status.State)
        {
            case LicenseState.Licensed:
                LicenseBadgeText.Text = loc["LicenseBadgeLicensed"];
                LicenseBadgeText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(74, 222, 128));
                LicenseBadgeButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(5, 46, 22));
                LicenseBadgeButton.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 101, 52));
                break;
            case LicenseState.TrialActive:
                LicenseBadgeText.Text = loc.Format("LicenseBadgeTrial", status.TrialDaysRemaining);
                LicenseBadgeText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 191, 36));
                LicenseBadgeButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(69, 26, 3));
                LicenseBadgeButton.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(180, 83, 9));
                break;
            default:
                LicenseBadgeText.Text = loc["LicenseBadgeExpired"];
                LicenseBadgeText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 113, 113));
                LicenseBadgeButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(69, 10, 10));
                LicenseBadgeButton.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(185, 28, 28));
                break;
        }
    }

    private bool EnsureLicensedOrPrompt()
    {
        LicenseStatus status = _licenseService.Evaluate();
        RefreshLicenseUi();
        if (status.IsAllowed)
            return true;

        var loc = LocalizationService.Instance;
        MessageBox.Show(loc["LicenseRequiredPrompt"], loc["LicenseWindowTitle"], MessageBoxButton.OK, MessageBoxImage.Warning);
        OpenLicenseDialog();
        return _licenseService.Evaluate().IsAllowed;
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(
            _settingsService,
            _licenseService,
            _pendingUpdate,
            ApplyLanguageChange,
            CheckAndApplyUpdatesAsync,
            OpenChangePasswordDialog,
            OpenLicenseDialog)
        {
            Owner = this
        };
        dialog.ShowDialog();
        RefreshLicenseUi();
    }

    private async Task CheckAndApplyUpdatesAsync()
    {
        var loc = LocalizationService.Instance;
        if (_updateAppliedInBackground && !string.IsNullOrWhiteSpace(_appliedUpdateVersion))
        {
            MessageBox.Show(
                loc.Format("UpdateAutoAppliedDialog", _appliedUpdateVersion),
                loc["MsgTitleUpdateDone"],
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        UpdateManifest? latest = _pendingUpdate;
        string headerMsg;

        if (latest is null)
        {
            SetBusy(true, loc["UpdateChecking"]);
            string manifestUrl = _settingsService.Load().UpdateManifestUrl;
            UpdateCheckResult check = await _updateService.CheckForUpdatesAsync(manifestUrl);
            SetBusy(false, check.Message);

            if (!check.Success)
            {
                MessageBox.Show(check.Message, loc["MsgTitleUpdate"], MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!check.UpdateAvailable || check.Latest is null)
            {
                MessageBox.Show(check.Message, loc["MsgTitleUpdate"], MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            latest = check.Latest;
            _pendingUpdate = latest;
            ActivateGreenPulseUpdateButton(latest.Version);
            headerMsg = check.Message;
        }
        else
        {
            headerMsg = loc.Format("UpdateHeaderNew", latest.Version);
        }

        var progress = new Progress<double>(pct => FooterStatusText.Text = loc.Format("UpdateDownloadingPct", pct));

        if (latest.HasPatchPackage)
        {
            SetBusy(true, loc["UpdateApplyingBg"]);
            var (ok, _, msg) = await _updateService.ApplyHotSwapPatchAsync(latest, progress: progress);
            SetBusy(false, msg);

            if (!ok)
            {
                MessageBox.Show(msg, loc["MsgTitleUpdateError"], MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _updateAppliedInBackground = true;
            _appliedUpdateVersion = latest.Version;
            UpdateService.RestartCurrentApplication(startMinimized: false);
            ExitApplication();
            return;
        }

        string prompt = loc.Format("UpdatePromptBody", headerMsg, latest.ReleaseNotes);
        if (MessageBox.Show(prompt, loc["MsgTitleUpdateAvailable"], MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        SetBusy(true, loc["UpdateDownloadingVerify"]);
        var (dlOk, dlMsg, installerPath) = await _updateService.DownloadAndVerifyUpdateAsync(latest, progress);
        SetBusy(false, dlMsg);

        if (!dlOk || string.IsNullOrWhiteSpace(installerPath))
        {
            MessageBox.Show(dlMsg, loc["MsgTitleUpdateError"], MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        UpdateService.LaunchInstaller(installerPath, silent: true);
        ExitApplication();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshStateAsync();
    }

    private void OpenChangePasswordDialog()
    {
        var dialog = new PasswordWindow(_settingsService, PasswordDialogMode.ChangePassword)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            FooterStatusText.Text = LocalizationService.Instance["MsgPasswordUpdated"];
        }
    }

    private async void EnableUwfFeatureButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        MessageBoxResult confirm = MessageBox.Show(
            loc["PromptEnableUwf"],
            loc["MsgTitleUwfEnable"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        await ExecuteProtectedOperationAsync(
            loc["BusyEnablingUwf"],
            () => _engine.EnableUwfFeatureAsync());
    }

    private async void ToggleFilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentOverview is null)
            return;

        var loc = LocalizationService.Instance;
        bool willEnable = !_currentOverview.IsFilterEnabledNextBoot;
        if (willEnable && !EnsureLicensedOrPrompt())
            return;

        string prompt = willEnable ? loc["PromptEnableFilter"] : loc["PromptDisableFilter"];

        if (MessageBox.Show(prompt, loc["MsgTitleConfirm"], MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await ExecuteProtectedOperationAsync(
            willEnable ? loc["BusyEnablingFilter"] : loc["BusyDisablingFilter"],
            () => willEnable ? _engine.EnableFilterAsync() : _engine.DisableFilterAsync());
    }

    private async void ProtectDriveButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string driveLetter })
            return;

        if (!EnsureLicensedOrPrompt())
            return;

        await ExecuteProtectedOperationAsync(
            LocalizationService.Instance.Format("BusyProtectingDrive", driveLetter),
            () => _engine.ProtectDriveAsync(driveLetter));
    }

    private async void UnprotectDriveButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string driveLetter })
            return;

        await ExecuteProtectedOperationAsync(
            LocalizationService.Instance.Format("BusyUnprotectingDrive", driveLetter),
            () => _engine.UnprotectDriveAsync(driveLetter));
    }

    private async void ShowProtectionListButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        KrioSettings settings = _settingsService.Load();
        ProtectionOverview overview = await _engine.GetOverviewAsync();

        List<string> drives = _engine is UwfProtectionEngine
            ? overview.Drives.Where(d => d.IsProtectedCurrent || d.IsProtectedNextBoot).Select(d => d.DriveLetter).ToList()
            : settings.SmartShieldProtectedDrives;

        List<string> folders = settings.SmartShieldProtectedFolders;
        List<string> exclusions = _engine is UwfProtectionEngine
            ? overview.Exclusions.Select(x => x.FullPath).ToList()
            : settings.SmartShieldExclusions;

        bool isActive = overview.IsFilterEnabledCurrent || settings.SmartShieldEnabled;

        string drivesText = drives.Count > 0 ? string.Join(", ", drives) : loc["ProtectionListEmpty"];
        string foldersText = folders.Count > 0
            ? string.Join(Environment.NewLine, folders.Select(f => $"  • {f}"))
            : $"  {loc["ProtectionListEmpty"]}";
        string exclusionsText = exclusions.Count > 0
            ? string.Join(Environment.NewLine, exclusions.Select(x => $"  • {x}"))
            : $"  {loc["ProtectionListEmpty"]}";

        string statusLine = isActive ? loc["ProtectionListStatusActive"] : loc["ProtectionListStatusPending"];

        string body =
            $"{statusLine}\n\n" +
            $"{loc["ProtectionListDrivesHeader"]} {drivesText}\n\n" +
            $"{loc["ProtectionListFoldersHeader"]}\n{foldersText}\n\n" +
            $"{loc["ProtectionListExclusionsHeader"]}\n{exclusionsText}";

        MessageBox.Show(body, loc["ProtectionListTitle"], MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void BrowseExclusionButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Instance["DialogBrowseExclusionTitle"]
        };

        if (dialog.ShowDialog(this) == true)
        {
            ExclusionPathTextBox.Text = dialog.FolderName;
        }
    }

    private async void AddExclusionButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        string path = ExclusionPathTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show(loc["MsgEnterExclusionPath"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await ExecuteProtectedOperationAsync(
            loc["BusyAddingExclusion"],
            () => _engine.AddExclusionAsync(path),
            result =>
            {
                if (result.Success)
                    ExclusionPathTextBox.Clear();
            });
    }

    private async void RemoveExclusionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string fullPath })
            return;

        await ExecuteProtectedOperationAsync(
            LocalizationService.Instance["BusyRemovingExclusion"],
            () => _engine.RemoveExclusionAsync(fullPath));
    }

    private async void SaveOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        string overlayType = (OverlayTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RAM";
        if (!int.TryParse(OverlaySizeTextBox.Text.Trim(), out int sizeMb) || sizeMb < 512)
        {
            MessageBox.Show(loc["MsgInvalidOverlaySize"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await ExecuteProtectedOperationAsync(
            loc["BusySavingOverlay"],
            () => _engine.ConfigureOverlayAsync(overlayType, sizeMb),
            result =>
            {
                if (result.Success)
                {
                    KrioSettings settings = _settingsService.Load();
                    settings.PreferredOverlayType = overlayType;
                    settings.PreferredOverlaySizeMb = sizeMb;
                    _settingsService.Save(settings);
                }
            });
    }

    private async Task ExecuteProtectedOperationAsync(
        string busyMessage,
        Func<Task<OperationResult>> operation,
        Action<OperationResult>? onCompleted = null)
    {
        SetBusy(true, busyMessage);
        OperationResult result;
        try
        {
            result = await operation();
            onCompleted?.Invoke(result);
        }
        catch (Exception ex)
        {
            result = new OperationResult(false, LocalizationService.Instance.Format("MsgUnexpectedOpError", ex.Message));
        }
        finally
        {
            SetBusy(false, string.Empty);
        }

        FooterStatusText.Text = result.Message;
        ShowOperationResult(result);
        await RefreshStateAsync();
    }

    private async void RestartButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        MessageBoxResult confirm = MessageBox.Show(
            loc["PromptRestartPc"],
            loc["MsgTitleRestart"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        OperationResult result = await _engine.RestartComputerAsync();
        if (!result.Success)
        {
            MessageBox.Show(result.Message, loc["MsgTitleError"], MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ApplyLanguageChange(string code)
    {
        LocalizationService.Instance.SetLanguage(code);
        KrioSettings settings = _settingsService.Load();
        settings.LanguageCode = code;
        _settingsService.Save(settings);

        _trayIconService.RefreshLocalization();
        RefreshDynamicLocalizedTexts();
        _ = RefreshStateAsync();
    }

    private void RefreshDynamicLocalizedTexts()
    {
        var loc = LocalizationService.Instance;
        if (_currentOverview is not null)
            BindOverview(_currentOverview);

        RefreshLicenseUi();
        RefreshUsbUi();

        if (_lanAgentServer is { IsRunning: true })
        {
            ToggleLanAgentButton.Content = loc["BtnStopAgent"];
            LanAgentStatusText.Text = loc.Format("LanAgentRunning", _lanAgentServer.HttpPort);
        }
        else
        {
            ToggleLanAgentButton.Content = loc["BtnStartAgent"];
            LanAgentStatusText.Text = loc["LanAgentStopped"];
        }
    }

    private void InitializeLanSettings()
    {
        KrioSettings settings = _settingsService.Load();
        if (!string.IsNullOrWhiteSpace(settings.LanSharedSecret))
            LanSecretBox.Password = settings.LanSharedSecret;

        foreach (string host in settings.SavedLabHosts)
        {
            AddHostToList(host, settings.LanAgentPort > 0 ? settings.LanAgentPort : NetworkDefaults.AgentHttpPort);
        }

        RefreshLabGroupFilterItems(settings);

        if (settings.LanAgentEnabled && !string.IsNullOrWhiteSpace(settings.LanSharedSecret))
        {
            StartLocalLanAgent(settings);
        }
    }

    private void RefreshLabGroupFilterItems(KrioSettings? settings = null)
    {
        var loc = LocalizationService.Instance;
        settings ??= _settingsService.Load();
        string? prev = LabGroupFilterComboBox.SelectedItem as string;

        var groups = new List<string>
        {
            loc["GroupAll"],
            loc["GroupGeneral"],
            loc["GroupLab1"],
            loc["GroupLab2"],
            loc["GroupSmartboards"]
        };
        foreach (string g in settings.SavedLabGroups.Values.Where(v => !string.IsNullOrWhiteSpace(v)))
        {
            if (!groups.Contains(g, StringComparer.OrdinalIgnoreCase))
                groups.Add(g);
        }

        LabGroupFilterComboBox.ItemsSource = groups;
        LabGroupFilterComboBox.SelectedItem = prev is not null && groups.Contains(prev) ? prev : loc["GroupAll"];
    }

    private List<AgentStatusDto> GetVisibleLanAgents()
    {
        string allLabel = LocalizationService.Instance["GroupAll"];
        string? selectedGroup = LabGroupFilterComboBox.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(selectedGroup) || selectedGroup == allLabel)
            return _lanAgents.ToList();

        return _lanAgents.Where(a => string.Equals(a.GroupName, selectedGroup, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void LabGroupFilterComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        string allLabel = LocalizationService.Instance["GroupAll"];
        string? selectedGroup = LabGroupFilterComboBox.SelectedItem as string;
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(_lanAgents);
        if (view is null)
            return;

        if (string.IsNullOrWhiteSpace(selectedGroup) || selectedGroup == allLabel)
            view.Filter = null;
        else
            view.Filter = obj => obj is AgentStatusDto a && string.Equals(a.GroupName, selectedGroup, StringComparison.OrdinalIgnoreCase);

        view.Refresh();
    }

    private void AssignLabGroupButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        List<AgentStatusDto> selected = LanAgentsListBox.SelectedItems.Cast<AgentStatusDto>().ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(loc["MsgSelectForGroup"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string? groupName = ShowSimpleTextPrompt(
            loc["PromptGroupTitle"],
            loc["PromptGroupLabel"],
            loc["GroupLab1"]);

        if (string.IsNullOrWhiteSpace(groupName))
            return;

        KrioSettings settings = _settingsService.Load();
        foreach (AgentStatusDto item in selected)
        {
            item.GroupName = groupName;
            settings.SavedLabGroups[item.IpAddress] = groupName;
            int idx = _lanAgents.IndexOf(item);
            if (idx >= 0)
                _lanAgents[idx] = item;
        }

        _settingsService.Save(settings);
        RefreshLabGroupFilterItems(settings);
        FooterStatusText.Text = loc.Format("MsgGroupAssigned", selected.Count, groupName);
    }

    private void StartLocalLanAgent(KrioSettings settings)
    {
        if (_lanAgentServer is { IsRunning: true })
            return;

        int port = settings.LanAgentPort > 0 ? settings.LanAgentPort : NetworkDefaults.AgentHttpPort;
        _lanAgentServer = new LanAgentServer(
            _engine,
            () => _settingsService.Load().LanSharedSecret,
            httpPort: port,
            udpPort: NetworkDefaults.DiscoveryUdpPort);

        _lanAgentServer.LogMessage += msg => Dispatcher.Invoke(() => FooterStatusText.Text = msg);
        _lanAgentServer.Start();

        ToggleLanAgentButton.Content = LocalizationService.Instance["BtnStopAgent"];
        ToggleLanAgentButton.Style = (Style)FindResource("DangerButton");
        LanAgentStatusText.Text = LocalizationService.Instance.Format("LanAgentRunning", port);
    }

    private async Task StopLocalLanAgentAsync()
    {
        if (_lanAgentServer is not null)
        {
            await _lanAgentServer.StopAsync();
            _lanAgentServer = null;
        }

        ToggleLanAgentButton.Content = LocalizationService.Instance["BtnStartAgent"];
        ToggleLanAgentButton.Style = (Style)FindResource("PrimaryButton");
        LanAgentStatusText.Text = LocalizationService.Instance["LanAgentStopped"];
    }

    private void SaveLanSecretButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        string secret = LanSecretBox.Password.Trim();
        if (secret.Length < 8)
        {
            MessageBox.Show(loc["MsgLanSecretTooShort"], loc["MsgTitleWarning"], MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        KrioSettings settings = _settingsService.Load();
        settings.LanSharedSecret = secret;
        _settingsService.Save(settings);
        FooterStatusText.Text = loc["MsgLanSecretSaved"];
    }

    private async void ToggleLanAgentButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        KrioSettings settings = _settingsService.Load();

        if (_lanAgentServer is { IsRunning: true })
        {
            await StopLocalLanAgentAsync();
            settings.LanAgentEnabled = false;
            _settingsService.Save(settings);
            return;
        }

        string secret = LanSecretBox.Password.Trim();
        if (secret.Length < 8)
        {
            MessageBox.Show(loc["MsgLanSecretBeforeAgent"], loc["MsgTitleWarning"], MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        settings.LanSharedSecret = secret;
        settings.LanAgentEnabled = true;
        _settingsService.Save(settings);

        try
        {
            StartLocalLanAgent(settings);
        }
        catch (Exception ex)
        {
            MessageBox.Show(loc.Format("MsgLanAgentStartFailed", ex.Message), loc["MsgTitleError"], MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DiscoverAgentsButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        SetBusy(true, loc["BusyScanningLan"]);
        try
        {
            List<AgentStatusDto> found = await _lanConsoleClient.DiscoverAgentsAsync();
            foreach (AgentStatusDto agent in found)
            {
                UpsertLanAgent(agent);
            }

            SetBusy(false, found.Count > 0
                ? loc.Format("StatusLanDiscovered", found.Count)
                : loc["StatusLanNoneFound"]);

            if (found.Count > 0 && !string.IsNullOrWhiteSpace(LanSecretBox.Password))
            {
                await RefreshAllLanAgentsAsync();
            }
        }
        catch (Exception ex)
        {
            SetBusy(false, loc.Format("StatusLanScanError", ex.Message));
        }
    }

    private async void AddManualHostButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = ManualHostTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            MessageBox.Show(LocalizationService.Instance["MsgEnterIpOrHost"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        IReadOnlyList<HostEndpoint> endpoints;
        try
        {
            endpoints = IpRangeParser.Parse(raw, NetworkDefaults.AgentHttpPort);
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(ex.Message, "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (endpoints.Count == 0)
        {
            MessageBox.Show(LocalizationService.Instance["MsgEnterIpOrHost"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        KrioSettings settings = _settingsService.Load();
        bool settingsChanged = false;

        foreach (HostEndpoint ep in endpoints)
        {
            AddHostToList(ep.Host, ep.Port);
            string savedEntry = ep.Port == NetworkDefaults.AgentHttpPort ? ep.Host : $"{ep.Host}:{ep.Port}";
            if (!settings.SavedLabHosts.Any(h => h.Equals(savedEntry, StringComparison.OrdinalIgnoreCase)))
            {
                settings.SavedLabHosts.Add(savedEntry);
                settingsChanged = true;
            }
        }

        if (settingsChanged)
            _settingsService.Save(settings);

        ManualHostTextBox.Clear();
        FooterStatusText.Text = LocalizationService.Instance.Format("MsgAddressesAdded", endpoints.Count);

        if (!string.IsNullOrWhiteSpace(LanSecretBox.Password))
        {
            await RefreshAllLanAgentsAsync();
        }
    }

    private async void RefreshLanAgentsButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAllLanAgentsAsync();
    }

    private async void LanBulkEnableButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("enable", LocalizationService.Instance["PromptBulkEnable"]);
    }

    private async void LanBulkDisableButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("disable", LocalizationService.Instance["PromptBulkDisable"]);
    }

    private async void OneTimeThawButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        MessageBoxResult confirm = MessageBox.Show(
            loc["PromptOneTimeThaw"],
            loc["MsgTitleOneTimeThaw"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        await ExecuteProtectedOperationAsync(
            loc["BusyOneTimeThaw"],
            () => _maintenanceService.ScheduleOneTimeThawAsync(_engine));
    }

    private void InitializeMaintenanceAndUsbUi()
    {
        RefreshUsbUi();

        KrioSettings settings = _settingsService.Load();
        MaintenanceSchedule sched = settings.Maintenance;
        MaintenanceEnabledCheckBox.IsChecked = sched.Enabled;
        MaintenanceStartTextBox.Text = sched.StartTime;
        MaintenanceDurationTextBox.Text = sched.DurationMinutes.ToString();

        AutoShutdownEnabledCheckBox.IsChecked = settings.AutoShutdownEnabled;
        AutoShutdownTimeTextBox.Text = string.IsNullOrWhiteSpace(settings.AutoShutdownTime) ? "17:30" : settings.AutoShutdownTime;

        string dayTag = ((int)sched.DayOfWeek).ToString();
        foreach (ComboBoxItem item in MaintenanceDayComboBox.Items)
        {
            if (item.Tag?.ToString() == dayTag)
            {
                MaintenanceDayComboBox.SelectedItem = item;
                break;
            }
        }
    }

    private void RefreshUsbUi()
    {
        var loc = LocalizationService.Instance;
        bool isLocked = _usbStorageService.IsUsbStorageLocked();
        UsbStatusTitle.Text = isLocked ? loc["UsbStatusLocked"] : loc["UsbStatusOpen"];
        ToggleUsbLockButton.Content = isLocked ? loc["BtnUnlockUsb"] : loc["BtnLockUsb"];
        ToggleUsbLockButton.Style = (Style)FindResource(isLocked ? "SuccessButton" : "DangerButton");
    }

    private void ToggleUsbLockButton_Click(object sender, RoutedEventArgs e)
    {
        bool currentlyLocked = _usbStorageService.IsUsbStorageLocked();
        OperationResult result = _usbStorageService.SetUsbStorageLocked(!currentlyLocked);
        RefreshUsbUi();
        FooterStatusText.Text = result.Message;
        ShowOperationResult(result);
    }

    private async void SaveMaintenanceButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        bool enabled = MaintenanceEnabledCheckBox.IsChecked == true;
        int dayVal = int.TryParse((MaintenanceDayComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out int d) ? d : (int)DayOfWeek.Friday;
        string startTime = MaintenanceStartTextBox.Text.Trim();
        if (!int.TryParse(MaintenanceDurationTextBox.Text.Trim(), out int duration) || duration < 15)
        {
            MessageBox.Show(loc["MsgMaintenanceMinDuration"], loc["MsgTitleWarning"], MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var schedule = new MaintenanceSchedule
        {
            Enabled = enabled,
            DayOfWeek = (DayOfWeek)dayVal,
            StartTime = startTime,
            DurationMinutes = duration
        };

        SetBusy(true, loc["BusySavingMaintenance"]);
        OperationResult result;
        try
        {
            result = await _maintenanceService.SaveMaintenanceScheduleAsync(schedule);
        }
        catch (Exception ex)
        {
            result = new OperationResult(false, loc.Format("ErrSavingMaintenance", ex.Message));
        }
        finally
        {
            SetBusy(false, string.Empty);
        }

        FooterStatusText.Text = result.Message;
        ShowOperationResult(result);
    }

    private async void LanBulkUsbLockButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("usb-lock", LocalizationService.Instance["PromptBulkUsbLock"]);
    }

    private async void SaveAutoShutdownButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        bool enabled = AutoShutdownEnabledCheckBox.IsChecked == true;
        string timeText = AutoShutdownTimeTextBox.Text.Trim();
        SetBusy(true, loc["BusySavingAutoShutdown"]);
        try
        {
            OperationResult result = await _maintenanceService.SaveAutoShutdownScheduleAsync(enabled, timeText);
            new AuditLogService().Append("Bakım", "auto-shutdown", Environment.MachineName, result.Success, result.Message);
            SetBusy(false, result.Message);
            ShowOperationResult(result);
        }
        catch (Exception ex)
        {
            SetBusy(false, loc.Format("MsgUnexpectedOpError", ex.Message));
        }
    }

    private async void LanBulkUsbUnlockButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("usb-unlock", LocalizationService.Instance["PromptBulkUsbUnlock"]);
    }

    private async void LanBulkRestartButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("restart", LocalizationService.Instance["PromptBulkRestart"]);
    }

    private async void LanBulkShutdownButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("shutdown", LocalizationService.Instance["PromptBulkShutdown"]);
    }

    private async void LanBulkOneTimeThawButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("one-time-thaw", LocalizationService.Instance["PromptBulkOneTimeThaw"]);
    }

    private async void LanWakeAllButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        KrioSettings settings = _settingsService.Load();
        List<AgentStatusDto> targets = LanAgentsListBox.SelectedItems.Count > 0
            ? LanAgentsListBox.SelectedItems.Cast<AgentStatusDto>().ToList()
            : GetVisibleLanAgents();

        var macs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (AgentStatusDto t in targets)
        {
            if (!string.IsNullOrWhiteSpace(t.MacAddress))
                macs.Add(t.MacAddress);
            else if (settings.SavedLabMacs.TryGetValue(t.IpAddress, out string? savedMac) && !string.IsNullOrWhiteSpace(savedMac))
                macs.Add(savedMac);
        }

        if (macs.Count == 0 && targets.Count == 0)
        {
            foreach (string savedMac in settings.SavedLabMacs.Values.Where(m => !string.IsNullOrWhiteSpace(m)))
                macs.Add(savedMac);
        }

        if (macs.Count == 0)
        {
            MessageBox.Show(loc["MsgWolNoMacs"], "KrioPC — Wake-on-LAN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        int sent = 0;
        foreach (string mac in macs)
        {
            try
            {
                await WakeOnLanService.SendWakeAsync(mac);
                sent++;
            }
            catch
            {
                // Geçersiz MAC atlanır
            }
        }

        string msg = loc.Format("MsgWolSent", sent);
        FooterStatusText.Text = msg;
        MessageBox.Show(msg, "KrioPC — Wake-on-LAN", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async void LanBulkLockScreenButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        string? message = ShowSimpleTextPrompt(
            loc["PromptLockTitle"],
            loc["PromptLockLabel"],
            loc["PromptLockDefault"]);

        if (message is null)
            return;

        await ExecuteBulkLanCommandAsync(
            "lock-screen",
            loc["PromptBulkLockScreen"],
            new RemoteCommandRequest { Action = "lock-screen", Message = message });
    }

    private async void LanBulkUnlockScreenButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("unlock-screen", LocalizationService.Instance["PromptBulkUnlockScreen"]);
    }

    private async void LanBulkNetLockButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("net-lock", LocalizationService.Instance["PromptBulkNetLock"]);
    }

    private async void LanBulkNetUnlockButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("net-unlock", LocalizationService.Instance["PromptBulkNetUnlock"]);
    }

    private void LanLivePreviewButton_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureLicensedOrPrompt())
            return;

        List<AgentStatusDto> targets = LanAgentsListBox.SelectedItems.Count > 0
            ? LanAgentsListBox.SelectedItems.Cast<AgentStatusDto>().ToList()
            : GetVisibleLanAgents();

        if (targets.Count == 0)
        {
            MessageBox.Show(LocalizationService.Instance["MsgLanNoTargets"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string secret = LanSecretBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(secret))
        {
            MessageBox.Show(LocalizationService.Instance["MsgEnterLanKeyForCmd"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var win = new LiveScreenGridWindow(_lanConsoleClient, secret, targets) { Owner = this };
        win.Show();
    }

    private async void LanBulkPushFileButton_Click(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationService.Instance;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = loc["DialogPushFileTitle"],
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

        var fileInfo = new FileInfo(dialog.FileName);
        if (fileInfo.Length > ClassroomActionService.MaxPushedFileBytes)
        {
            MessageBox.Show(loc["MsgFileTooLarge"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        byte[] bytes = await File.ReadAllBytesAsync(dialog.FileName);
        string base64 = Convert.ToBase64String(bytes);

        await ExecuteBulkLanCommandAsync(
            "push-file",
            loc.Format("PromptBulkPushFile", fileInfo.Name),
            new RemoteCommandRequest
            {
                Action = "push-file",
                FileName = fileInfo.Name,
                FileContentBase64 = base64
            });
    }

    private string? ShowSimpleTextPrompt(string title, string label, string defaultValue)
    {
        var loc = LocalizationService.Instance;
        var promptWin = new Window
        {
            Title = $"KrioPC — {title}",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Owner = this,
            Background = (System.Windows.Media.Brush)FindResource("BgDarkBrush"),
            Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush")
        };

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap });
        var tb = new System.Windows.Controls.TextBox
        {
            Text = defaultValue,
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 14)
        };
        panel.Children.Add(tb);

        var btnRow = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var cancelBtn = new System.Windows.Controls.Button { Content = loc["BtnCancel"], Style = (Style)FindResource("SecondaryButton"), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var okBtn = new System.Windows.Controls.Button { Content = loc["BtnSend"], Style = (Style)FindResource("PrimaryButton"), IsDefault = true };
        okBtn.Click += (_, _) => { promptWin.DialogResult = true; promptWin.Close(); };
        btnRow.Children.Add(cancelBtn);
        btnRow.Children.Add(okBtn);
        panel.Children.Add(btnRow);

        promptWin.Content = panel;
        return promptWin.ShowDialog() == true ? tb.Text.Trim() : null;
    }

    private void LanRemoveSelectedButton_Click(object sender, RoutedEventArgs e)
    {
        List<AgentStatusDto> selected = LanAgentsListBox.SelectedItems.Cast<AgentStatusDto>().ToList();
        if (selected.Count == 0)
            return;

        KrioSettings settings = _settingsService.Load();
        foreach (AgentStatusDto item in selected)
        {
            _lanAgents.Remove(item);
            settings.SavedLabHosts.RemoveAll(h => h.Equals(item.IpAddress, StringComparison.OrdinalIgnoreCase));
        }

        _settingsService.Save(settings);
        FooterStatusText.Text = LocalizationService.Instance.Format("StatusLanRemoved", selected.Count);
    }

    private async Task RefreshAllLanAgentsAsync()
    {
        if (_lanAgents.Count == 0)
            return;

        var loc = LocalizationService.Instance;
        string secret = LanSecretBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(secret))
        {
            MessageBox.Show(loc["MsgEnterLanKeyForStatus"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true, loc["BusyQueryingLan"]);
        Dictionary<string, RemoteCommandResponse> results = await _lanConsoleClient.SendBulkCommandAsync(
            _lanAgents.ToList(),
            secret,
            new RemoteCommandRequest { Action = "status" });

        int okCount = 0;
        foreach ((string endpoint, RemoteCommandResponse resp) in results)
        {
            if (resp.Success && resp.Status is not null)
            {
                okCount++;
                UpsertLanAgent(resp.Status);
            }
            else
            {
                AgentStatusDto? existing = _lanAgents.FirstOrDefault(a => a.Endpoint.Equals(endpoint, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    int idx = _lanAgents.IndexOf(existing);
                    existing.OverallStatusText = resp.Message;
                    _lanAgents[idx] = existing;
                }
            }
        }

        SetBusy(false, loc.Format("StatusLanQueried", okCount, results.Count));
    }

    private async Task ExecuteBulkLanCommandAsync(string action, string confirmationPrompt, RemoteCommandRequest? customRequest = null)
    {
        if (action is not ("disable" or "unlock-screen" or "usb-unlock" or "net-unlock") && !EnsureLicensedOrPrompt())
            return;

        var loc = LocalizationService.Instance;
        List<AgentStatusDto> targets = LanAgentsListBox.SelectedItems.Count > 0
            ? LanAgentsListBox.SelectedItems.Cast<AgentStatusDto>().ToList()
            : GetVisibleLanAgents();

        if (targets.Count == 0)
        {
            MessageBox.Show(loc["MsgLanNoTargets"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string secret = LanSecretBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(secret))
        {
            MessageBox.Show(loc["MsgEnterLanKeyForCmd"], "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (MessageBox.Show(loc.Format("PromptBulkConfirmBody", confirmationPrompt, targets.Count), loc["MsgTitleBulkConfirm"], MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        SetBusy(true, loc.Format("BusySendingBulkCmd", targets.Count, action));
        Dictionary<string, RemoteCommandResponse> results = await _lanConsoleClient.SendBulkCommandAsync(
            targets,
            secret,
            customRequest ?? new RemoteCommandRequest { Action = action });

        int successCount = 0;
        foreach ((string endpoint, RemoteCommandResponse resp) in results)
        {
            if (resp.Success)
            {
                successCount++;
                if (resp.Status is not null)
                    UpsertLanAgent(resp.Status);
            }
            else
            {
                AgentStatusDto? existing = _lanAgents.FirstOrDefault(a => a.Endpoint.Equals(endpoint, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    int idx = _lanAgents.IndexOf(existing);
                    existing.OverallStatusText = resp.Message;
                    _lanAgents[idx] = existing;
                }
            }
        }

        new AuditLogService().Append("LAN Toplu", action, $"{targets.Count} PC", successCount > 0, $"{successCount}/{results.Count} başarılı");
        SetBusy(false, loc.Format("StatusBulkDone", successCount, results.Count));
    }

    private void AddHostToList(string host, int port)
    {
        var loc = LocalizationService.Instance;
        UpsertLanAgent(new AgentStatusDto
        {
            MachineName = host,
            IpAddress = host,
            Port = port,
            EngineMode = loc["LanStatusWaiting"],
            OverallStatusText = loc["LanStatusNotQueried"]
        });
    }

    private void UpsertLanAgent(AgentStatusDto incoming)
    {
        KrioSettings settings = _settingsService.Load();
        if (settings.SavedLabGroups.TryGetValue(incoming.IpAddress, out string? savedGroup) && !string.IsNullOrWhiteSpace(savedGroup))
            incoming.GroupName = savedGroup;

        AgentStatusDto? existing = _lanAgents.FirstOrDefault(a =>
            a.Endpoint.Equals(incoming.Endpoint, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            _lanAgents.Add(incoming);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(incoming.MacAddress) && !string.IsNullOrWhiteSpace(existing.MacAddress))
                incoming.MacAddress = existing.MacAddress;

            int idx = _lanAgents.IndexOf(existing);
            _lanAgents[idx] = incoming;
        }

        if (!string.IsNullOrWhiteSpace(incoming.MacAddress) && !string.IsNullOrWhiteSpace(incoming.IpAddress))
        {
            try
            {
                if (!settings.SavedLabMacs.TryGetValue(incoming.IpAddress, out string? current) ||
                    !string.Equals(current, incoming.MacAddress, StringComparison.OrdinalIgnoreCase))
                {
                    settings.SavedLabMacs[incoming.IpAddress] = incoming.MacAddress;
                    _settingsService.Save(settings);
                }
            }
            catch
            {
                // MAC önbelleğe yazılamazsa akışı bozma
            }
        }
    }

    private void SetBusy(bool isBusy, string statusMessage)
    {
        BusyIndicator.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
        FooterStatusText.Text = statusMessage;
        IsEnabled = !isBusy;
    }

    private static void ShowOperationResult(OperationResult result)
    {
        var loc = LocalizationService.Instance;
        MessageBox.Show(
            result.Message,
            result.Success ? loc["MsgTitleSuccess"] : loc["MsgTitleError"],
            MessageBoxButton.OK,
            result.Success ? MessageBoxImage.Information : MessageBoxImage.Error);
    }
}
