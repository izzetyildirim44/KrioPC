using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace KrioPC.Core.Network;

/// <summary>
/// Yerel ağ üzerinden kapalı bilgisayarları açmak için Wake-on-LAN (Magic Packet) servisi.
/// </summary>
public static class WakeOnLanService
{
    public static string GetPrimaryMacAddress()
    {
        try
        {
            NetworkInterface? nic = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n =>
                    n.OperationalStatus == OperationalStatus.Up &&
                    n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    n.NetworkInterfaceType != NetworkInterfaceType.Tunnel &&
                    n.GetPhysicalAddress().GetAddressBytes().Length == 6)
                .OrderByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
                .FirstOrDefault();

            if (nic is null)
                return string.Empty;

            return string.Join(":", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
        }
        catch
        {
            return string.Empty;
        }
    }

    public static byte[] ParseMacAddress(string macAddress)
    {
        if (string.IsNullOrWhiteSpace(macAddress))
            throw new ArgumentException("MAC adresi boş olamaz.");

        string clean = macAddress.Trim()
            .Replace(":", string.Empty)
            .Replace("-", string.Empty)
            .Replace(".", string.Empty);

        if (clean.Length != 12)
            throw new ArgumentException($"Geçersiz MAC adresi: '{macAddress}'");

        byte[] bytes = new byte[6];
        for (int i = 0; i < 6; i++)
        {
            bytes[i] = Convert.ToByte(clean.Substring(i * 2, 2), 16);
        }

        return bytes;
    }

    public static byte[] BuildMagicPacket(byte[] macBytes)
    {
        if (macBytes.Length != 6)
            throw new ArgumentException("MAC adresi 6 bayt olmalıdır.");

        byte[] packet = new byte[6 + 16 * 6];
        for (int i = 0; i < 6; i++)
            packet[i] = 0xFF;

        for (int i = 0; i < 16; i++)
            Buffer.BlockCopy(macBytes, 0, packet, 6 + i * 6, 6);

        return packet;
    }

    public static async Task SendWakeAsync(string macAddress, CancellationToken ct = default)
    {
        byte[] macBytes = ParseMacAddress(macAddress);
        byte[] packet = BuildMagicPacket(macBytes);

        using var udp = new UdpClient();
        udp.EnableBroadcast = true;
        await udp.SendAsync(packet, new IPEndPoint(IPAddress.Broadcast, 9), ct);
        await udp.SendAsync(packet, new IPEndPoint(IPAddress.Broadcast, 7), ct);
    }
}
