using System.Windows;
using System.Windows.Media;
using KrioPC.Core.Localization;
using KrioPC.Core.Security;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;

namespace KrioPC.App.Views;

public partial class LicenseWindow : Window
{
    private readonly LicenseService _licenseService;

    public LicenseStatus CurrentStatus { get; private set; }

    public LicenseWindow(LicenseService licenseService)
    {
        InitializeComponent();
        _licenseService = licenseService;
        CurrentStatus = _licenseService.Evaluate();
        BindStatus(CurrentStatus);
    }

    private void BindStatus(LicenseStatus status)
    {
        HwidTextBox.Text = status.HardwareId;
        StatusTextBlock.Text = status.Message;

        switch (status.State)
        {
            case LicenseState.Licensed:
                StatusCard.BorderBrush = new SolidColorBrush(Color.FromRgb(22, 163, 74));
                StatusTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
                break;
            case LicenseState.TrialActive:
                StatusCard.BorderBrush = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                StatusTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                break;
            default:
                StatusCard.BorderBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));
                StatusTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                break;
        }
    }

    private void CopyHwidButton_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(HwidTextBox.Text);
        FeedbackTextBlock.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
        FeedbackTextBlock.Text = LocalizationService.Instance["LicenseCopiedMsg"];
    }

    private void ActivateButton_Click(object sender, RoutedEventArgs e)
    {
        var (ok, status, msg) = _licenseService.ActivateLicense(LicenseKeyTextBox.Text);
        CurrentStatus = status;
        BindStatus(status);

        FeedbackTextBlock.Foreground = ok
            ? new SolidColorBrush(Color.FromRgb(74, 222, 128))
            : new SolidColorBrush(Color.FromRgb(248, 113, 113));
        FeedbackTextBlock.Text = msg;

        if (ok)
        {
            DialogResult = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
