using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using KrioPC.Core.Models;

namespace KrioPC.Core.Services;

public interface IClassroomActionService
{
    OperationResult ShutdownComputer();
    OperationResult LockScreen(string message);
    OperationResult UnlockScreen();
    bool IsScreenLocked();
    OperationResult SavePushedFile(string fileName, string base64Content);
    string? CaptureScreenThumbnailBase64(int targetWidth = 320, int targetHeight = 180);
}

public sealed class ScreenLockState
{
    public bool Locked { get; set; }
    public string Message { get; set; } = "Dikkat! Lütfen öğretmeni dinleyin.";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Öğretmen konsolundan gelen sınıf kontrolü komutlarını (uzaktan kapatma, ekran kilidi,
/// masaüstüne dosya dağıtımı) yerel bilgisayarda güvenli biçimde uygular.
/// </summary>
public sealed class ClassroomActionService : IClassroomActionService
{
    public const int MaxPushedFileBytes = 15 * 1024 * 1024; // 15 MB

    public static string DefaultLockStatePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "KrioPC",
        "screen-lock.json");

    private readonly string _lockStatePath;
    private readonly string _targetDesktopDir;
    private readonly bool _launchUiOverlay;

    public ClassroomActionService(
        string? lockStatePath = null,
        string? targetDesktopDir = null,
        bool launchUiOverlay = true)
    {
        _lockStatePath = lockStatePath ?? DefaultLockStatePath;
        _targetDesktopDir = targetDesktopDir ?? Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        _launchUiOverlay = launchUiOverlay;
    }

    public OperationResult ShutdownComputer()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/s /t 5 /c \"KrioPC: Öğretmen bilgisayarı tarafından kapatılıyor.\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return new OperationResult(true, "Bilgisayar 5 saniye içinde kapatılacak.");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"Kapatma komutu başlatılamadı: {ex.Message}");
        }
    }

    public OperationResult LockScreen(string message)
    {
        try
        {
            string dir = Path.GetDirectoryName(_lockStatePath)!;
            Directory.CreateDirectory(dir);

            var state = new ScreenLockState
            {
                Locked = true,
                Message = string.IsNullOrWhiteSpace(message)
                    ? "Dikkat! Lütfen öğretmeni dinleyin."
                    : message.Trim(),
                UpdatedUtc = DateTime.UtcNow
            };

            File.WriteAllText(_lockStatePath, JsonSerializer.Serialize(state));

            if (_launchUiOverlay)
            {
                string appExe = Path.Combine(AppContext.BaseDirectory, "KrioPC.App.exe");
                if (File.Exists(appExe))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = appExe,
                        Arguments = "--lock-screen",
                        UseShellExecute = true
                    });
                }
            }

            return new OperationResult(true, "Ekran kilitlendi.");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"Ekran kilitlenemedi: {ex.Message}");
        }
    }

    public OperationResult UnlockScreen()
    {
        try
        {
            if (File.Exists(_lockStatePath))
                File.Delete(_lockStatePath);

            return new OperationResult(true, "Ekran kilidi kaldırıldı.");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"Ekran kilidi kaldırılamadı: {ex.Message}");
        }
    }

    public bool IsScreenLocked() => File.Exists(_lockStatePath);

    public OperationResult SavePushedFile(string fileName, string base64Content)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(base64Content))
                return new OperationResult(false, "Dosya adı veya içeriği boş olamaz.");

            string safeName = Path.GetFileName(fileName.Trim());
            if (string.IsNullOrWhiteSpace(safeName) || safeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return new OperationResult(false, "Geçersiz dosya adı.");

            byte[] bytes = Convert.FromBase64String(base64Content);
            if (bytes.Length > MaxPushedFileBytes)
                return new OperationResult(false, $"Dosya boyutu en fazla {MaxPushedFileBytes / (1024 * 1024)} MB olabilir.");

            Directory.CreateDirectory(_targetDesktopDir);
            string destPath = Path.Combine(_targetDesktopDir, safeName);
            File.WriteAllBytes(destPath, bytes);

            return new OperationResult(true, $"Dosya masaüstüne gönderildi: {safeName}");
        }
        catch (FormatException)
        {
            return new OperationResult(false, "Dosya içeriği geçerli Base64 biçiminde değil.");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"Dosya kaydedilemedi: {ex.Message}");
        }
    }

    public string? CaptureScreenThumbnailBase64(int targetWidth = 320, int targetHeight = 180)
    {
        nint screenDc = 0;
        nint memDc = 0;
        nint hBitmap = 0;
        nint oldObj = 0;
        try
        {
            int srcW = GetSystemMetrics(0); // SM_CXSCREEN
            int srcH = GetSystemMetrics(1); // SM_CYSCREEN
            if (srcW <= 0 || srcH <= 0)
                return null;

            screenDc = GetDC(0);
            if (screenDc == 0)
                return null;

            memDc = CreateCompatibleDC(screenDc);
            hBitmap = CreateCompatibleBitmap(screenDc, targetWidth, targetHeight);
            if (memDc == 0 || hBitmap == 0)
                return null;

            oldObj = SelectObject(memDc, hBitmap);
            SetStretchBltMode(memDc, 4); // HALFTONE
            StretchBlt(memDc, 0, 0, targetWidth, targetHeight, screenDc, 0, 0, srcW, srcH, 0x00CC0020); // SRCCOPY

            int stride = ((targetWidth * 3) + 3) & ~3;
            int imageSize = stride * targetHeight;
            byte[] pixels = new byte[imageSize];

            var bmi = new BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                biWidth = targetWidth,
                biHeight = targetHeight,
                biPlanes = 1,
                biBitCount = 24,
                biCompression = 0,
                biSizeImage = (uint)imageSize
            };

            int lines = GetDIBits(memDc, hBitmap, 0, (uint)targetHeight, pixels, ref bmi, 0);
            if (lines == 0)
                return null;

            byte[] bmp = new byte[54 + imageSize];
            bmp[0] = (byte)'B';
            bmp[1] = (byte)'M';
            BitConverter.TryWriteBytes(bmp.AsSpan(2, 4), bmp.Length);
            BitConverter.TryWriteBytes(bmp.AsSpan(10, 4), 54);
            BitConverter.TryWriteBytes(bmp.AsSpan(14, 4), 40);
            BitConverter.TryWriteBytes(bmp.AsSpan(18, 4), targetWidth);
            BitConverter.TryWriteBytes(bmp.AsSpan(22, 4), targetHeight);
            BitConverter.TryWriteBytes(bmp.AsSpan(26, 2), (short)1);
            BitConverter.TryWriteBytes(bmp.AsSpan(28, 2), (short)24);
            BitConverter.TryWriteBytes(bmp.AsSpan(34, 4), imageSize);
            Buffer.BlockCopy(pixels, 0, bmp, 54, imageSize);

            return Convert.ToBase64String(bmp);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (oldObj != 0 && memDc != 0) SelectObject(memDc, oldObj);
            if (hBitmap != 0) DeleteObject(hBitmap);
            if (memDc != 0) DeleteDC(memDc);
            if (screenDc != 0) ReleaseDC(0, screenDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hWnd, nint hDC);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint hdc, int nWidth, int nHeight);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint hObject);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint hdc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(nint hdcDest, int xDest, int yDest, int wDest, int hDest, nint hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, uint rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BitmapInfoHeader lpbmi, uint usage);
}
