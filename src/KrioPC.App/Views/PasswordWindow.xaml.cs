using System.Windows;
using System.Windows.Input;
using KrioPC.Core.Security;
using KrioPC.Core.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace KrioPC.App.Views;

public enum PasswordDialogMode
{
    InitialSetup,
    Login,
    ChangePassword
}

public partial class PasswordWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly PasswordDialogMode _mode;

    public PasswordWindow(SettingsService settingsService, PasswordDialogMode mode)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _mode = mode;

        ConfigureMode();
        Loaded += (_, _) =>
        {
            if (_mode == PasswordDialogMode.ChangePassword)
                CurrentPasswordBox.Focus();
            else
                PrimaryPasswordBox.Focus();
        };
    }

    private void ConfigureMode()
    {
        switch (_mode)
        {
            case PasswordDialogMode.InitialSetup:
                Title = "KrioPC — İlk Kurulum";
                SubtitleText.Text = "Yetkisiz değişiklikleri önlemek için bir yönetici parolası belirleyin (en az 6 karakter).";
                PrimaryPasswordLabel.Text = "Yeni Yönetici Parolası";
                ConfirmPasswordPanel.Visibility = Visibility.Visible;
                SubmitButton.Content = "Parolayı Kaydet";
                break;

            case PasswordDialogMode.Login:
                Title = "KrioPC — Yönetici Girişi";
                SubtitleText.Text = "Sistem koruma ayarlarına erişmek için yönetici parolasını girin.";
                PrimaryPasswordLabel.Text = "Yönetici Parolası";
                SubmitButton.Content = "Giriş Yap";
                break;

            case PasswordDialogMode.ChangePassword:
                Title = "KrioPC — Parola Değiştir";
                SubtitleText.Text = "Mevcut parolanızı doğrulayın ve yeni yönetici parolanızı belirleyin.";
                CurrentPasswordPanel.Visibility = Visibility.Visible;
                PrimaryPasswordLabel.Text = "Yeni Parola";
                ConfirmPasswordPanel.Visibility = Visibility.Visible;
                SubmitButton.Content = "Parolayı Güncelle";
                break;
        }
    }

    private void PasswordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Submit();
        }
    }

    private void SubmitButton_Click(object sender, RoutedEventArgs e) => Submit();

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Submit()
    {
        HideError();
        var settings = _settingsService.Load();

        if (_mode == PasswordDialogMode.Login)
        {
            string entered = PrimaryPasswordBox.Password;
            if (!PasswordHasher.Verify(entered, settings.PasswordHash ?? string.Empty, settings.PasswordSalt ?? string.Empty))
            {
                ShowError("Girilen yönetici parolası hatalı.");
                PrimaryPasswordBox.Clear();
                PrimaryPasswordBox.Focus();
                return;
            }

            DialogResult = true;
            Close();
            return;
        }

        if (_mode == PasswordDialogMode.ChangePassword)
        {
            string current = CurrentPasswordBox.Password;
            if (!PasswordHasher.Verify(current, settings.PasswordHash ?? string.Empty, settings.PasswordSalt ?? string.Empty))
            {
                ShowError("Mevcut parola hatalı.");
                CurrentPasswordBox.Clear();
                CurrentPasswordBox.Focus();
                return;
            }
        }

        string newPassword = PrimaryPasswordBox.Password;
        string confirmPassword = ConfirmPasswordBox.Password;

        if (newPassword.Length < 6)
        {
            ShowError("Parola en az 6 karakter uzunluğunda olmalıdır.");
            return;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            ShowError("Girilen parolalar birbiriyle eşleşmiyor.");
            return;
        }

        var (hash, salt) = PasswordHasher.CreateHash(newPassword);
        settings.PasswordHash = hash;
        settings.PasswordSalt = salt;
        _settingsService.Save(settings);

        DialogResult = true;
        Close();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        ErrorText.Text = string.Empty;
        ErrorText.Visibility = Visibility.Collapsed;
    }
}
