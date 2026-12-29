using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KrioPC.Core.Localization;

namespace KrioPC.App.Services;

public enum TrayVisualState
{
    Protected,
    Unprotected,
    PendingOrWarning
}

/// <summary>
/// Sistem tepsisi (System Tray) simgesini ve durum rengini yönetir.
/// </summary>
public sealed partial class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _openMenuItem;
    private readonly ToolStripMenuItem _refreshMenuItem;
    private readonly ToolStripMenuItem _exitMenuItem;
    private Icon? _currentIcon;
    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler? RefreshRequested;
    public event EventHandler? ExitRequested;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr hIcon);

    public TrayIconService()
    {
        var loc = LocalizationService.Instance;
        _openMenuItem = new ToolStripMenuItem(loc["TrayOpen"], null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        _refreshMenuItem = new ToolStripMenuItem(loc["TrayRefresh"], null, (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty));
        _exitMenuItem = new ToolStripMenuItem(loc["TrayExit"], null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        var menu = new ContextMenuStrip();
        menu.Items.Add(_openMenuItem);
        menu.Items.Add(_refreshMenuItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitMenuItem);

        _notifyIcon = new NotifyIcon
        {
            Text = "KrioPC",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenRequested?.Invoke(this, EventArgs.Empty);
        };
        UpdateState(TrayVisualState.PendingOrWarning, $"KrioPC — {loc["LoadingStatus"]}");
    }

    public void RefreshLocalization()
    {
        if (_disposed)
            return;

        var loc = LocalizationService.Instance;
        _openMenuItem.Text = loc["TrayOpen"];
        _refreshMenuItem.Text = loc["TrayRefresh"];
        _exitMenuItem.Text = loc["TrayExit"];
    }

    public void UpdateState(TrayVisualState state, string tooltipText)
    {
        if (_disposed)
            return;

        Color fillColor = state switch
        {
            TrayVisualState.Protected => Color.FromArgb(34, 197, 94),       // Yeşil (Korumalı)
            TrayVisualState.Unprotected => Color.FromArgb(239, 68, 68),     // Kırmızı (Çözülmüş)
            _ => Color.FromArgb(245, 158, 11)                               // Turuncu (Uyarı / Bekleyen)
        };

        Icon? oldIcon = _currentIcon;
        _currentIcon = CreateStatusIcon(fillColor);
        _notifyIcon.Icon = _currentIcon;
        _notifyIcon.Text = tooltipText.Length > 63 ? tooltipText[..63] : tooltipText;
        oldIcon?.Dispose();
    }

    public void ShowBalloon(string title, string message)
    {
        if (_disposed)
            return;

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.BalloonTipIcon = ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(3000);
    }

    private static Icon CreateStatusIcon(Color accentColor)
    {
        using var bitmap = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Koyu arka plan halkası
            using var bgBrush = new SolidBrush(Color.FromArgb(15, 23, 42));
            g.FillEllipse(bgBrush, 1, 1, 30, 30);

            // Durum rengi çerçeve
            using var ringPen = new Pen(accentColor, 3.2f);
            g.DrawEllipse(ringPen, 3, 3, 26, 26);

            // Merkezde "K" harfi
            using var font = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.White);
            using var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString("K", font, textBrush, new RectangleF(1, 2, 30, 30), sf);
        }

        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _currentIcon?.Dispose();
    }
}
