using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace KrioPC.Core.Licensing;

/// <summary>
/// Bilgisayarın benzersiz donanım kimliğini (HWID) üretir (örnek: A4F2-9C1B-7E30-8D5A).
/// </summary>
public static class HardwareIdProvider
{
    public static string GetCurrentHardwareId()
    {
        string machineGuid = ReadRegistryValue(@"SOFTWARE\Microsoft\Cryptography", "MachineGuid") ?? Environment.MachineName;
        string productId = ReadRegistryValue(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductId") ?? "WIN";
        string baseBoard = ReadRegistryValue(@"HARDWARE\DESCRIPTION\System\BIOS", "BaseBoardProduct") ?? string.Empty;
        string systemUuid = ReadRegistryValue(@"HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName") ?? string.Empty;

        string raw = $"{machineGuid}|{productId}|{baseBoard}|{systemUuid}|{Environment.ProcessorCount}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        string hex = Convert.ToHexString(hash)[..16];

        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    private static string? ReadRegistryValue(string subKeyPath, string valueName)
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(subKeyPath, writable: false);
            return key?.GetValue(valueName)?.ToString();
        }
        catch
        {
            return null;
        }
    }
}
