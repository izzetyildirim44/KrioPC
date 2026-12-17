using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace KrioPC.App.Services;

/// <summary>
/// Sistem genelinde Ctrl+Alt+Shift+K kısayol tuşunu dinler.
/// </summary>
public sealed partial class GlobalHotkeyService : IDisposable
{
    private const int WmHotKey = 0x0312;
    private const int HotkeyId = 0x4B52; // "KR"
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint VkK = 0x4B;

    private HwndSource? _hwndSource;
    private bool _registered;

    public event EventHandler? HotkeyPressed;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(IntPtr hWnd, int id);

    public bool Register(Window window)
    {
        var helper = new WindowInteropHelper(window);
        IntPtr handle = helper.EnsureHandle();

        _hwndSource = HwndSource.FromHwnd(handle);
        _hwndSource?.AddHook(WndProc);

        _registered = RegisterHotKey(handle, HotkeyId, ModControl | ModAlt | ModShift, VkK);
        return _registered;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotKey && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_hwndSource is not null)
        {
            if (_registered)
            {
                UnregisterHotKey(_hwndSource.Handle, HotkeyId);
                _registered = false;
            }

            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }
}
