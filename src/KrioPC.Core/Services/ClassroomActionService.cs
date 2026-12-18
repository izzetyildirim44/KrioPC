using System.Diagnostics;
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
}
