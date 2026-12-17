using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using KrioPC.Core.Localization;
using KrioPC.Core.Models;
using KrioPC.Core.Services;
using MessageBox = System.Windows.MessageBox;

namespace KrioPC.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly Action<string> _onLanguageChanged;
    private readonly Func<Task> _onCheckUpdatesRequested;
    private readonly Action _onChangePasswordRequested;
    private bool _initializing = true;

    public SettingsWindow(
        SettingsService settingsService,
        UpdateManifest? pendingUpdate,
        Action<string> onLanguageChanged,
        Func<Task> onCheckUpdatesRequested,
        Action onChangePasswordRequested)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _onLanguageChanged = onLanguageChanged;
        _onCheckUpdatesRequested = onCheckUpdatesRequested;
        _onChangePasswordRequested = onChangePasswordRequested;

        LanguageComboBox.ItemsSource = LocalizationService.SupportedLanguages;
        LanguageComboBox.SelectedValue = LocalizationService.Instance.CurrentLanguage;
        _initializing = false;

        Version currentVer = UpdateService.GetCurrentVersion();
        if (pendingUpdate is not null)
        {
            UpdateStatusText.Text = $"Yeni sürüm hazır: v{pendingUpdate.Version} (Mevcut: v{currentVer})";
            UpdateActionButton.Content = $"v{pendingUpdate.Version} Güncelle";
            StartGreenPulse(UpdateActionButton);
        }
        else
        {
            UpdateStatusText.Text = $"Mevcut sürüm: v{currentVer}";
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

    private void EnableTrayStartupButton_Click(object sender, RoutedEventArgs e)
    {
        string serviceExe = Path.Combine(AppContext.BaseDirectory, "KrioPC.Service.exe");
        if (!File.Exists(serviceExe))
        {
            MessageBox.Show("KrioPC.Service.exe bulunamadı.", "KrioPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = serviceExe,
            Arguments = "--install-tray",
            UseShellExecute = false,
            CreateNoWindow = true
        });
        p?.WaitForExit(15_000);

        MessageBox.Show(
            p?.ExitCode == 0
                ? "KrioPC artık Windows açıldığında otomatik olarak sistem tepsisinde başlayacaktır."
                : "Başlangıç görevi eklenemedi. Uygulamanın yönetici olarak çalıştığından emin olun.",
            "KrioPC",
            MessageBoxButton.OK,
            p?.ExitCode == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
