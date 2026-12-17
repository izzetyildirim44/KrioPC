using System.Windows;
using KrioPC.Core.Licensing;
using KrioPC.Core.Models;
using Brush = System.Windows.Media.Brush;
using Clipboard = System.Windows.Clipboard;

namespace KrioPC.App.Views;

public partial class LicenseWindow : Window
{
    private readonly LicenseService _licenseService;
    private readonly bool _requireActivation;

    public bool IsActivatedOrAllowed { get; private set; }

    public LicenseWindow(LicenseService licenseService, bool requireActivation = false)
    {
        InitializeComponent();
        _licenseService = licenseService;
        _requireActivation = requireActivation;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        LicenseStatus status = _licenseService.EvaluateCurrentStatus();
        HwidTextBox.Text = status.HardwareId;
        StatusText.Text = status.SummaryMessage;
        IsActivatedOrAllowed = status.IsAccessAllowed;

        StatusText.Foreground = status.Mode switch
        {
            LicenseMode.Licensed => (Brush)FindResource("SuccessBrush"),
            LicenseMode.TrialActive => (Brush)FindResource("AccentBrush"),
            _ => (Brush)FindResource("DangerBrush")
        };

        CloseButton.Content = _requireActivation && !status.IsAccessAllowed ? "Çıkış" : "Kapat";
    }

    private void CopyHwidButton_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(HwidTextBox.Text))
        {
            Clipboard.SetText(HwidTextBox.Text);
            ShowFeedback("Donanım kimliği (HWID) panoya kopyalandı.", isError: false);
        }
    }

    private void ActivateButton_Click(object sender, RoutedEventArgs e)
    {
        OperationResult result = _licenseService.ActivateLicenseKey(LicenseKeyTextBox.Text);
        ShowFeedback(result.Message, isError: !result.Success);

        if (result.Success)
        {
            RefreshStatus();
            if (_requireActivation)
            {
                DialogResult = true;
                Close();
            }
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = IsActivatedOrAllowed;
        Close();
    }

    private void ShowFeedback(string message, bool isError)
    {
        FeedbackText.Text = message;
        FeedbackText.Foreground = (Brush)FindResource(isError ? "DangerBrush" : "SuccessBrush");
        FeedbackText.Visibility = Visibility.Visible;
    }
}
