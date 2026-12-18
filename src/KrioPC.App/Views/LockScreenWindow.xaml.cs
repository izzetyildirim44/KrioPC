using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using KrioPC.Core.Services;

namespace KrioPC.App.Views;

public partial class LockScreenWindow : Window
{
    private readonly DispatcherTimer _pollTimer;
    private bool _allowClose;

    public LockScreenWindow()
    {
        InitializeComponent();
        RefreshMessage();

        _pollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _pollTimer.Tick += (_, _) => CheckLockState();
        _pollTimer.Start();
    }

    private void CheckLockState()
    {
        if (!File.Exists(ClassroomActionService.DefaultLockStatePath))
        {
            _pollTimer.Stop();
            _allowClose = true;
            Close();
            return;
        }

        RefreshMessage();
        if (!Topmost)
            Topmost = true;
    }

    private void RefreshMessage()
    {
        try
        {
            if (!File.Exists(ClassroomActionService.DefaultLockStatePath))
                return;

            string json = File.ReadAllText(ClassroomActionService.DefaultLockStatePath);
            ScreenLockState? state = JsonSerializer.Deserialize<ScreenLockState>(json);
            if (!string.IsNullOrWhiteSpace(state?.Message))
                LockMessageText.Text = state.Message;
        }
        catch
        {
            // Dosya aynı anda yazılıyorsa bir sonraki döngüde oku
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && File.Exists(ClassroomActionService.DefaultLockStatePath))
        {
            e.Cancel = true;
            return;
        }

        _pollTimer.Stop();
        base.OnClosing(e);
    }
}
