using KrioPC.Core.Models;
using Microsoft.Win32;

namespace KrioPC.Core.Services;

/// <summary>
/// Windows USB depolama sürücüsünü (USBSTOR) yöneterek USB bellekleri kilitler veya açar.
/// Klavye ve fare (HID) cihazlarını etkilemez, yalnızca USB bellek/disk erişimini kısıtlar.
/// </summary>
public interface IUsbStorageService
{
    bool IsUsbStorageLocked();
    OperationResult SetUsbStorageLocked(bool locked);
}

public sealed class UsbStorageService : IUsbStorageService
{
    private const string UsbStorKeyPath = @"SYSTEM\CurrentControlSet\Services\USBSTOR";
    private const int StartManualEnabled = 3;
    private const int StartDisabled = 4;

    public bool IsUsbStorageLocked()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(UsbStorKeyPath, writable: false);
            object? value = key?.GetValue("Start");
            return value is int intVal && intVal == StartDisabled;
        }
        catch
        {
            return false;
        }
    }

    public OperationResult SetUsbStorageLocked(bool locked)
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(UsbStorKeyPath, writable: true);
            if (key is null)
            {
                return new OperationResult(
                    false,
                    "USBSTOR kayıt defteri anahtarı bulunamadı. Yönetici yetkisiyle çalıştığınızdan emin olun.");
            }

            key.SetValue("Start", locked ? StartDisabled : StartManualEnabled, RegistryValueKind.DWord);
            return new OperationResult(
                true,
                locked
                    ? "USB bellek erişimi kilitlendi. Yeni takılan USB bellekler engellenecektir."
                    : "USB bellek kilidi açıldı. USB depolama aygıtları yeniden kullanılabilir.");
        }
        catch (UnauthorizedAccessException)
        {
            return new OperationResult(false, "USB bellek kilidini değiştirmek için yönetici yetkisi gereklidir.");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, $"USB kilidi ayarlanamadı: {ex.Message}");
        }
    }
}
