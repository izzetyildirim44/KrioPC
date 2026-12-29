using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using KrioPC.Core.Localization;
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
    private bool _initializingLanguage = true;

    public PasswordWindow(SettingsService settingsService, PasswordDialogMode mode)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _mode = mode;

        LanguageComboBox.ItemsSource = LocalizationService.SupportedLanguages;
        LanguageComboBox.SelectedValue = LocalizationService.Instance.CurrentLanguage;
        _initializingLanguage = false;

        ApplyLocalization();
        ContentRendered += (_, _) => FocusPasswordInput();
    }

    private void FocusPasswordInput()
    {
        // Sistem tepsisinden çift tıklamayla açıldığında pencereyi öne getir ve imleci doğrudan parola kutusuna koy
        Topmost = true;
        Activate();
        Topmost = false;

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            Activate();
            PasswordBox target = _mode == PasswordDialogMode.ChangePassword
                ? CurrentPasswordBox
                : PrimaryPasswordBox;
            FocusManager.SetFocusedElement(this, target);
            target.Focus();
            Keyboard.Focus(target);
        });
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingLanguage || LanguageComboBox.SelectedValue is not string code)
            return;

        LocalizationService.Instance.SetLanguage(code);
        var settings = _settingsService.Load();
        settings.LanguageCode = code;
        _settingsService.Save(settings);
        ApplyLocalization();
    }

    private void ApplyLocalization()
    {
        var loc = LocalizationService.Instance;
        CurrentPasswordLabel.Text = loc["PwdCurrentLabel"];
        ConfirmPasswordLabel.Text = loc["PwdConfirmLabel"];
        CancelButton.Content = loc["BtnCancel"];

        switch (_mode)
        {
            case PasswordDialogMode.InitialSetup:
                Title = loc["PwdTitleSetup"];
                SubtitleText.Text = loc["PwdSubtitleSetup"];
                PrimaryPasswordLabel.Text = loc["PwdNewLabel"];
                ConfirmPasswordPanel.Visibility = Visibility.Visible;
                SubmitButton.Content = loc["PwdSaveBtn"];
                break;

            case PasswordDialogMode.Login:
                Title = loc["PwdTitleLogin"];
                SubtitleText.Text = loc["PwdSubtitleLogin"];
                PrimaryPasswordLabel.Text = loc["PwdLabel"];
                SubmitButton.Content = loc["PwdLoginBtn"];
                break;

            case PasswordDialogMode.ChangePassword:
                Title = loc["PwdTitleChange"];
                SubtitleText.Text = loc["PwdSubtitleChange"];
                CurrentPasswordPanel.Visibility = Visibility.Visible;
                PrimaryPasswordLabel.Text = loc["PwdNewLabel"];
                ConfirmPasswordPanel.Visibility = Visibility.Visible;
                SubmitButton.Content = loc["PwdUpdateBtn"];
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
        var loc = LocalizationService.Instance;
        var settings = _settingsService.Load();

        if (_mode == PasswordDialogMode.Login)
        {
            string entered = PrimaryPasswordBox.Password;
            if (!PasswordHasher.Verify(entered, settings.PasswordHash ?? string.Empty, settings.PasswordSalt ?? string.Empty))
            {
                ShowError(loc["ErrWrongPassword"]);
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
                ShowError(loc["ErrWrongCurrentPassword"]);
                CurrentPasswordBox.Clear();
                CurrentPasswordBox.Focus();
                return;
            }
        }

        string newPassword = PrimaryPasswordBox.Password;
        string confirmPassword = ConfirmPasswordBox.Password;

        if (newPassword.Length < 6)
        {
            ShowError(loc["ErrPasswordTooShort"]);
            return;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            ShowError(loc["ErrPasswordMismatch"]);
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
