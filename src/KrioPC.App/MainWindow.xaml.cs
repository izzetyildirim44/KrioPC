using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using KrioPC.App.Services;
using KrioPC.App.Views;
using KrioPC.Core.Models;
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
    private readonly TrayIconService _trayIconService;
    private readonly GlobalHotkeyService _hotkeyService;
    private ProtectionOverview? _currentOverview;
    private bool _isExplicitExit;
    private bool _hasShownTrayBalloon;
    private bool _isUnlockPromptOpen;

    public MainWindow(IProtectionEngine engine, SettingsService settingsService, bool startMinimized = false)
    {
        InitializeComponent();
        _engine = engine;
        _settingsService = settingsService;
        _trayIconService = new TrayIconService();
        _hotkeyService = new GlobalHotkeyService();

        _trayIconService.OpenRequested += (_, _) => Dispatcher.Invoke(PromptAndShowWindow);
        _trayIconService.RefreshRequested += async (_, _) => await Dispatcher.InvokeAsync(RefreshStateAsync);
        _trayIconService.ExitRequested += (_, _) => Dispatcher.Invoke(ExitApplication);
        _hotkeyService.HotkeyPressed += (_, _) => Dispatcher.Invoke(PromptAndShowWindow);

        SourceInitialized += (_, _) => _hotkeyService.Register(this);

        if (!startMinimized)
        {
            Loaded += async (_, _) => await RefreshStateAsync();
        }
    }

    /// <summary>
    /// Uygulama --minimized parametresiyle açıldığında pencereyi göstermeden kısayolu ve tepsiyi başlatır.
    /// </summary>
    public async void InitializeHidden()
    {
        _hotkeyService.Register(this);
        await RefreshStateAsync();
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
                _trayIconService.ShowBalloon(
                    "KrioPC Arka Planda Çalışıyor",
                    "Yönetim panelini tekrar açmak için Ctrl+Alt+Shift+K tuşlarına basın veya tepsi simgesine çift tıklayın.");
            }
            return;
        }

        _hotkeyService.Dispose();
        _trayIconService.Dispose();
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
        EngineModeBadgeText.Text = overview.EngineMode;
        WindowsInfoText.Text = $"İşletim Sistemi: {overview.WindowsCaption}";
        OverallStatusTitle.Text = overview.OverallStatusText;

        if (overview.IsUwfEngine && !overview.IsUwfInstalled)
        {
            StatusIndicatorDot.Fill = (Brush)FindResource("WarningBrush");
            OverallStatusSubtitle.Text = "Windows Unified Write Filter (UWF) özelliği henüz etkin değil. Sağdaki düğme ile tek tıkla etkinleştirebilirsiniz.";
            EnableUwfFeatureButton.Visibility = Visibility.Visible;
            ToggleFilterButton.Visibility = Visibility.Collapsed;
            _trayIconService.UpdateState(TrayVisualState.PendingOrWarning, "KrioPC — UWF kurulumu bekleniyor");
        }
        else
        {
            EnableUwfFeatureButton.Visibility = Visibility.Collapsed;
            ToggleFilterButton.Visibility = Visibility.Visible;

            if (overview.IsFilterEnabledNextBoot)
            {
                StatusIndicatorDot.Fill = (Brush)FindResource("SuccessBrush");
                OverallStatusSubtitle.Text = overview.IsFilterEnabledCurrent
                    ? "Koruma aktif. Korumalı sürücülerdeki değişiklikler bilgisayar yeniden başlatıldığında sıfırlanır."
                    : "Koruma etkinleştirildi; bilgisayar yeniden başlatıldığında aktif olacaktır.";
                ToggleFilterButton.Content = "Korumayı Devre Dışı Bırak (Çöz)";
                ToggleFilterButton.Style = (Style)FindResource("DangerButton");

                TrayVisualState trayState = overview.IsRestartRequired
                    ? TrayVisualState.PendingOrWarning
                    : TrayVisualState.Protected;
                _trayIconService.UpdateState(trayState, $"KrioPC — {overview.OverallStatusText}");
            }
            else
            {
                StatusIndicatorDot.Fill = (Brush)FindResource("DangerBrush");
                OverallStatusSubtitle.Text = overview.IsFilterEnabledCurrent
                    ? "Koruma kapatılmak üzere işaretlendi; yeniden başlatma sonrasında sistem çözülecektir."
                    : "Koruma pasif. Program kurulumu ve güncellemeler kalıcı olarak kaydedilir.";
                ToggleFilterButton.Content = "Korumayı Etkinleştir (Dondur)";
                ToggleFilterButton.Style = (Style)FindResource("SuccessButton");

                TrayVisualState trayState = overview.IsRestartRequired
                    ? TrayVisualState.PendingOrWarning
                    : TrayVisualState.Unprotected;
                _trayIconService.UpdateState(trayState, $"KrioPC — {overview.OverallStatusText}");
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

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshStateAsync();
    }

    private void ChangePasswordButton_Click(object sender, RoutedEventArgs e)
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

        SetBusy(true, "UWF özelliği etkinleştiriliyor, lütfen bekleyin...");
        OperationResult result = await _engine.EnableUwfFeatureAsync();
        SetBusy(false, result.Message);

        ShowOperationResult(result);
        await RefreshStateAsync();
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

        SetBusy(true, willEnable ? "Koruma etkinleştiriliyor..." : "Koruma devre dışı bırakılıyor...");
        OperationResult result = willEnable
            ? await _engine.EnableFilterAsync()
            : await _engine.DisableFilterAsync();
        SetBusy(false, result.Message);

        ShowOperationResult(result);
        await RefreshStateAsync();
    }

    private async void ProtectDriveButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string driveLetter })
            return;

        SetBusy(true, $"{driveLetter} sürücüsü korumaya alınıyor...");
        OperationResult result = await _engine.ProtectDriveAsync(driveLetter);
        SetBusy(false, result.Message);

        ShowOperationResult(result);
        await RefreshStateAsync();
    }

    private async void UnprotectDriveButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string driveLetter })
            return;

        SetBusy(true, $"{driveLetter} sürücüsünün koruması kaldırılıyor...");
        OperationResult result = await _engine.UnprotectDriveAsync(driveLetter);
        SetBusy(false, result.Message);

        ShowOperationResult(result);
        await RefreshStateAsync();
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

        SetBusy(true, "İstisna ekleniyor...");
        OperationResult result = await _engine.AddExclusionAsync(path);
        SetBusy(false, result.Message);

        if (result.Success)
            ExclusionPathTextBox.Clear();

        ShowOperationResult(result);
        await RefreshStateAsync();
    }

    private async void RemoveExclusionButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string fullPath })
            return;

        SetBusy(true, "İstisna kaldırılıyor...");
        OperationResult result = await _engine.RemoveExclusionAsync(fullPath);
        SetBusy(false, result.Message);

        ShowOperationResult(result);
        await RefreshStateAsync();
    }

    private async void SaveOverlayButton_Click(object sender, RoutedEventArgs e)
    {
        string overlayType = (OverlayTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "RAM";
        if (!int.TryParse(OverlaySizeTextBox.Text.Trim(), out int sizeMb) || sizeMb < 512)
        {
            MessageBox.Show("Lütfen en az 512 MB olacak şekilde geçerli bir önbellek boyutu girin.", "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true, "Önbellek ayarları kaydediliyor...");
        OperationResult result = await _engine.ConfigureOverlayAsync(overlayType, sizeMb);
        SetBusy(false, result.Message);

        if (result.Success)
        {
            KrioSettings settings = _settingsService.Load();
            settings.PreferredOverlayType = overlayType;
            settings.PreferredOverlaySizeMb = sizeMb;
            _settingsService.Save(settings);
        }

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
