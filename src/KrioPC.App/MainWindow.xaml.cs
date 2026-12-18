using System.Collections.ObjectModel;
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
using KrioPC.Core.Services;
using Microsoft.Win32;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using MessageBox = System.Windows.MessageBox;

namespace KrioPC.App;

public partial class MainWindow : Window
{
    private readonly IProtectionEngine _engine;
    private readonly SettingsService _settingsService;
    private readonly UsbStorageService _usbStorageService;
    private readonly MaintenanceService _maintenanceService;
    private readonly UpdateService _updateService;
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
        _trayIconService = new TrayIconService();
        _hotkeyService = new GlobalHotkeyService();
        _lanConsoleClient = new LanConsoleClient();
        LanAgentsListBox.ItemsSource = _lanAgents;

        RefreshDynamicLocalizedTexts();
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
        SetBusy(true, "Sistem ve sürücü durumu okunuyor...");
        try
        {
            _currentOverview = await _engine.GetOverviewAsync();
            BindOverview(_currentOverview);
            SetBusy(false, "Sistem durumu güncellendi.");
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Durum okunurken hata oluştu: {ex.Message}");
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
        ExclusionsListBox.ItemsSource = overview.Exclusions;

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

            // Yama paketi varsa uygulamayı kapatmadan arka planda otomatik indirip diske kalıcı olarak uygula
            if (check.Latest.HasPatchPackage)
            {
                var (ok, _, msg) = await _updateService.ApplyHotSwapPatchAsync(check.Latest);
                if (ok)
                {
                    _updateAppliedInBackground = true;
                    _appliedUpdateVersion = check.Latest.Version;
                    Dispatcher.Invoke(() =>
                    {
                        UpdateAvailableButton.Content = $"v{check.Latest.Version} ✓";
                        UpdateAvailableButton.ToolTip = $"v{check.Latest.Version} arka planda otomatik güncellendi (kapanmadan uygulandı).";
                        FooterStatusText.Text = msg;
                        if (!IsVisible)
                        {
                            _trayIconService.ShowBalloon("KrioPC", msg);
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
        SettingsButton.ToolTip = $"Yeni sürüm hazır (v{latestVersion})! Güncellemek için Ayarlar'a tıklayın.";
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
        UpdateAvailableButton.ToolTip = $"Yeni sürüm hazır (v{latestVersion})! Güncellemek için tıklayın.";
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

        FooterStatusText.Text = $"Yeni sürüm mevcut: v{latestVersion} — güncellemek için 'Güncelleme Mevcut' uyarısına veya Ayarlar simgesine tıklayın.";
    }

    private async void UpdateAvailableButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await CheckAndApplyUpdatesAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Güncelleme işlemi başlatılırken hata oluştu: {ex.Message}",
                "KrioPC — Hata",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(
            _settingsService,
            _pendingUpdate,
            ApplyLanguageChange,
            CheckAndApplyUpdatesAsync,
            OpenChangePasswordDialog)
        {
            Owner = this
        };
        dialog.ShowDialog();
    }

    private async Task CheckAndApplyUpdatesAsync()
    {
        if (_updateAppliedInBackground && !string.IsNullOrWhiteSpace(_appliedUpdateVersion))
        {
            MessageBox.Show(
                $"KrioPC v{_appliedUpdateVersion} uygulama kapanmadan arka planda otomatik olarak güncellendi ve diske kalıcı olarak işlendi.\n\nÇalışmanıza kesintisiz devam edebilirsiniz; bir sonraki açılışta yeni arayüz otomatik olarak yüklenecektir.",
                "KrioPC — Güncelleme Tamamlandı",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        UpdateManifest? latest = _pendingUpdate;
        string headerMsg;

        if (latest is null)
        {
            SetBusy(true, "Güncellemeler denetleniyor...");
            string manifestUrl = _settingsService.Load().UpdateManifestUrl;
            UpdateCheckResult check = await _updateService.CheckForUpdatesAsync(manifestUrl);
            SetBusy(false, check.Message);

            if (!check.Success)
            {
                MessageBox.Show(check.Message, "KrioPC — Güncelleme", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!check.UpdateAvailable || check.Latest is null)
            {
                MessageBox.Show(check.Message, "KrioPC — Güncelleme", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            latest = check.Latest;
            _pendingUpdate = latest;
            ActivateGreenPulseUpdateButton(latest.Version);
            headerMsg = check.Message;
        }
        else
        {
            headerMsg = $"Yeni sürüm mevcut: v{latest.Version}";
        }

        var progress = new Progress<double>(pct => FooterStatusText.Text = $"Güncelleme indiriliyor... %{pct:F0}");

        if (latest.HasPatchPackage)
        {
            SetBusy(true, "Güncelleme uygulama kapanmadan arka planda uygulanıyor...");
            var (ok, _, msg) = await _updateService.ApplyHotSwapPatchAsync(latest, progress: progress);
            SetBusy(false, msg);

            if (!ok)
            {
                MessageBox.Show(msg, "KrioPC — Güncelleme Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _updateAppliedInBackground = true;
            _appliedUpdateVersion = latest.Version;
            UpdateAvailableButton.Content = $"v{latest.Version} ✓";
            UpdateAvailableButton.ToolTip = msg;
            MessageBox.Show(msg, "KrioPC — Güncelleme Tamamlandı", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string prompt = $"{headerMsg}\n\nDeğişiklikler:\n{latest.ReleaseNotes}\n\nKoruma kalkanı aktif olsa bile güncelleme arka planda sessizce ve kalıcı olarak uygulanacaktır.\n\nŞimdi güncellensin mi?";
        if (MessageBox.Show(prompt, "KrioPC — Yeni Sürüm Mevcut", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        SetBusy(true, "Güncelleme indiriliyor ve SHA-256 doğrulanıyor...");
        var (dlOk, dlMsg, installerPath) = await _updateService.DownloadAndVerifyUpdateAsync(latest, progress);
        SetBusy(false, dlMsg);

        if (!dlOk || string.IsNullOrWhiteSpace(installerPath))
        {
            MessageBox.Show(dlMsg, "KrioPC — Güncelleme Hatası", MessageBoxButton.OK, MessageBoxImage.Error);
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
            FooterStatusText.Text = "Yönetici parolası başarıyla güncellendi.";
        }
    }

    private async void EnableUwfFeatureButton_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult confirm = MessageBox.Show(
            "Windows Unified Write Filter (UWF) özelliği etkinleştirilecek. Bu işlem birkaç dakika sürebilir ve ardından yeniden başlatma gerektirir. Devam edilsin mi?",
            "KrioPC — UWF Etkinleştirme",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        await ExecuteProtectedOperationAsync(
            "UWF özelliği etkinleştiriliyor, lütfen bekleyin...",
            () => _engine.EnableUwfFeatureAsync());
    }

    private async void ToggleFilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentOverview is null)
            return;

        bool willEnable = !_currentOverview.IsFilterEnabledNextBoot;
        string prompt = willEnable
            ? "Sistem koruması etkinleştirilecek. Yeniden başlatma sonrasında korumalı alanlardaki tüm değişiklikler silinecektir. Devam edilsin mi?"
            : "Sistem koruması devre dışı bırakılacak (Çözülmüş mod). Yapılan değişiklikler kalıcı olacaktır. Devam edilsin mi?";

        if (MessageBox.Show(prompt, "KrioPC — Onay", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        await ExecuteProtectedOperationAsync(
            willEnable ? "Koruma etkinleştiriliyor..." : "Koruma devre dışı bırakılıyor...",
            () => willEnable ? _engine.EnableFilterAsync() : _engine.DisableFilterAsync());
    }

    private async void ProtectDriveButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string driveLetter })
            return;

        await ExecuteProtectedOperationAsync(
            $"{driveLetter} sürücüsü korumaya alınıyor...",
            () => _engine.ProtectDriveAsync(driveLetter));
    }

    private async void UnprotectDriveButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string driveLetter })
            return;

        await ExecuteProtectedOperationAsync(
            $"{driveLetter} sürücüsünün koruması kaldırılıyor...",
            () => _engine.UnprotectDriveAsync(driveLetter));
    }

    private void BrowseExclusionButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Korumadan hariç tutulacak klasörü seçin"
        };

        if (dialog.ShowDialog(this) == true)
        {
            ExclusionPathTextBox.Text = dialog.FolderName;
        }
    }

    private async void AddExclusionButton_Click(object sender, RoutedEventArgs e)
    {
        string path = ExclusionPathTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            MessageBox.Show("Lütfen bir klasör veya dosya yolu girin.", "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await ExecuteProtectedOperationAsync(
            "İstisna ekleniyor...",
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
            "İstisna kaldırılıyor...",
            () => _engine.RemoveExclusionAsync(fullPath));
    }

    private async void SaveOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        string overlayType = (OverlayTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RAM";
        if (!int.TryParse(OverlaySizeTextBox.Text.Trim(), out int sizeMb) || sizeMb < 512)
        {
            MessageBox.Show("Lütfen en az 512 MB olacak şekilde geçerli bir önbellek boyutu girin.", "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await ExecuteProtectedOperationAsync(
            "Önbellek ayarları kaydediliyor...",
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
            result = new OperationResult(false, $"İşlem sırasında beklenmeyen bir hata oluştu: {ex.Message}");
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
        MessageBoxResult confirm = MessageBox.Show(
            "Açık olan tüm dosyalarınızı kaydettiğinizden emin olun. Bilgisayar şimdi yeniden başlatılsın mı?",
            "KrioPC — Yeniden Başlatma",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
            return;

        OperationResult result = await _engine.RestartComputerAsync();
        if (!result.Success)
        {
            MessageBox.Show(result.Message, "KrioPC — Hata", MessageBoxButton.OK, MessageBoxImage.Error);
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
    }

    private void RefreshDynamicLocalizedTexts()
    {
        var loc = LocalizationService.Instance;
        if (_currentOverview is not null)
            BindOverview(_currentOverview);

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

        if (settings.LanAgentEnabled && !string.IsNullOrWhiteSpace(settings.LanSharedSecret))
        {
            StartLocalLanAgent(settings);
        }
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
        string secret = LanSecretBox.Password.Trim();
        if (secret.Length < 8)
        {
            MessageBox.Show(
                "Ağ güvenlik anahtarı en az 8 karakter uzunluğunda olmalıdır.",
                "KrioPC — Uyarı",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        KrioSettings settings = _settingsService.Load();
        settings.LanSharedSecret = secret;
        _settingsService.Save(settings);
        FooterStatusText.Text = "Ağ güvenlik anahtarı kaydedildi.";
    }

    private async void ToggleLanAgentButton_Click(object sender, RoutedEventArgs e)
    {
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
            MessageBox.Show(
                "Ajanı başlatmadan önce en az 8 karakterli bir Ağ Güvenlik Anahtarı girin.",
                "KrioPC — Uyarı",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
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
            MessageBox.Show($"Yerel ağ ajanı başlatılamadı: {ex.Message}", "KrioPC — Hata", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DiscoverAgentsButton_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true, "Yerel ağdaki KrioPC bilgisayarları taranıyor...");
        try
        {
            List<AgentStatusDto> found = await _lanConsoleClient.DiscoverAgentsAsync();
            foreach (AgentStatusDto agent in found)
            {
                UpsertLanAgent(agent);
            }

            SetBusy(false, found.Count > 0
                ? $"{found.Count} bilgisayar keşfedildi."
                : "Yerel ağda yanıt veren KrioPC ajanı bulunamadı.");

            if (found.Count > 0 && !string.IsNullOrWhiteSpace(LanSecretBox.Password))
            {
                await RefreshAllLanAgentsAsync();
            }
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Ağ taraması sırasında hata oluştu: {ex.Message}");
        }
    }

    private async void AddManualHostButton_Click(object sender, RoutedEventArgs e)
    {
        string raw = ManualHostTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            MessageBox.Show("Lütfen bir IP adresi veya bilgisayar adı girin (örnek: 192.168.1.25).", "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string host = raw;
        int port = NetworkDefaults.AgentHttpPort;
        if (raw.Contains(':'))
        {
            string[] parts = raw.Split(':', 2);
            host = parts[0].Trim();
            if (int.TryParse(parts[1].Trim(), out int parsedPort))
                port = parsedPort;
        }

        AddHostToList(host, port);
        ManualHostTextBox.Clear();

        KrioSettings settings = _settingsService.Load();
        if (!settings.SavedLabHosts.Any(h => h.Equals(host, StringComparison.OrdinalIgnoreCase)))
        {
            settings.SavedLabHosts.Add(host);
            _settingsService.Save(settings);
        }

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
        await ExecuteBulkLanCommandAsync("enable", "Seçili bilgisayarlarda koruma etkinleştirilsin mi (Dondur)?");
    }

    private async void LanBulkDisableButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("disable", "Seçili bilgisayarlarda koruma devre dışı bırakılsın mı (Çöz)?");
    }

    private async void OneTimeThawButton_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult confirm = MessageBox.Show(
            "Sistem tek seferliğine çözülecektir. Bilgisayarı yeniden başlatıp kurulum/güncelleme yaptıktan sonra bir sonraki açılışta koruma otomatik olarak tekrar etkinleştirilecektir. Devam edilsin mi?",
            "KrioPC — Tek Seferlik Çözme",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        await ExecuteProtectedOperationAsync(
            "Tek seferlik çözme hazırlanıyor...",
            () => _maintenanceService.ScheduleOneTimeThawAsync(_engine));
    }

    private void InitializeMaintenanceAndUsbUi()
    {
        RefreshUsbUi();

        MaintenanceSchedule sched = _settingsService.Load().Maintenance;
        MaintenanceEnabledCheckBox.IsChecked = sched.Enabled;
        MaintenanceStartTextBox.Text = sched.StartTime;
        MaintenanceDurationTextBox.Text = sched.DurationMinutes.ToString();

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
        bool enabled = MaintenanceEnabledCheckBox.IsChecked == true;
        int dayVal = int.TryParse((MaintenanceDayComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out int d) ? d : (int)DayOfWeek.Friday;
        string startTime = MaintenanceStartTextBox.Text.Trim();
        if (!int.TryParse(MaintenanceDurationTextBox.Text.Trim(), out int duration) || duration < 15)
        {
            MessageBox.Show("Bakım süresi en az 15 dakika olmalıdır.", "KrioPC — Uyarı", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var schedule = new MaintenanceSchedule
        {
            Enabled = enabled,
            DayOfWeek = (DayOfWeek)dayVal,
            StartTime = startTime,
            DurationMinutes = duration
        };

        SetBusy(true, "Bakım takvimi kaydediliyor...");
        OperationResult result;
        try
        {
            result = await _maintenanceService.SaveMaintenanceScheduleAsync(schedule);
        }
        catch (Exception ex)
        {
            result = new OperationResult(false, $"Bakım takvimi kaydedilirken hata oluştu: {ex.Message}");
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
        await ExecuteBulkLanCommandAsync("usb-lock", "Seçili bilgisayarlarda USB bellek erişimi kilitlensin mi?");
    }

    private async void LanBulkUsbUnlockButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("usb-unlock", "Seçili bilgisayarlarda USB bellek kilidi açılsın mı?");
    }

    private async void LanBulkRestartButton_Click(object sender, RoutedEventArgs e)
    {
        await ExecuteBulkLanCommandAsync("restart", "Seçili bilgisayarlar şimdi yeniden başlatılsın mı?");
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
        FooterStatusText.Text = $"{selected.Count} bilgisayar listeden çıkarıldı.";
    }

    private async Task RefreshAllLanAgentsAsync()
    {
        if (_lanAgents.Count == 0)
            return;

        string secret = LanSecretBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(secret))
        {
            MessageBox.Show("Durum sorgulamak için Ağ Güvenlik Anahtarını girin.", "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true, "Sınıf bilgisayarlarının durumu sorgulanıyor...");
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

        SetBusy(false, $"{okCount}/{results.Count} bilgisayardan güncel durum alındı.");
    }

    private async Task ExecuteBulkLanCommandAsync(string action, string confirmationPrompt)
    {
        List<AgentStatusDto> targets = LanAgentsListBox.SelectedItems.Count > 0
            ? LanAgentsListBox.SelectedItems.Cast<AgentStatusDto>().ToList()
            : _lanAgents.ToList();

        if (targets.Count == 0)
        {
            MessageBox.Show("Önce ağdaki bilgisayarları tarayın veya IP adresi ekleyin.", "KrioPC", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string secret = LanSecretBox.Password.Trim();
        if (string.IsNullOrWhiteSpace(secret))
        {
            MessageBox.Show("Komut göndermek için Ağ Güvenlik Anahtarını girin.", "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (MessageBox.Show($"{confirmationPrompt}\n\nHedef bilgisayar sayısı: {targets.Count}", "KrioPC — Toplu İşlem Onayı", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        SetBusy(true, $"{targets.Count} bilgisayara '{action}' komutu gönderiliyor...");
        Dictionary<string, RemoteCommandResponse> results = await _lanConsoleClient.SendBulkCommandAsync(
            targets,
            secret,
            new RemoteCommandRequest { Action = action });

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

        SetBusy(false, $"Toplu işlem tamamlandı: {successCount}/{results.Count} başarılı.");
    }

    private void AddHostToList(string host, int port)
    {
        UpsertLanAgent(new AgentStatusDto
        {
            MachineName = host,
            IpAddress = host,
            Port = port,
            EngineMode = "Bekleniyor...",
            OverallStatusText = "Durum sorgulanmadı"
        });
    }

    private void UpsertLanAgent(AgentStatusDto incoming)
    {
        AgentStatusDto? existing = _lanAgents.FirstOrDefault(a =>
            a.Endpoint.Equals(incoming.Endpoint, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            _lanAgents.Add(incoming);
        }
        else
        {
            int idx = _lanAgents.IndexOf(existing);
            _lanAgents[idx] = incoming;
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
        MessageBox.Show(
            result.Message,
            result.Success ? "KrioPC — Başarılı" : "KrioPC — Hata",
            MessageBoxButton.OK,
            result.Success ? MessageBoxImage.Information : MessageBoxImage.Error);
    }
}
