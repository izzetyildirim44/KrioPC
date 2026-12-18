using System.Net;
using System.Net.Sockets;

namespace KrioPC.Core.Network;

public readonly record struct HostEndpoint(string Host, int Port);

/// <summary>
/// Tekil IP/bilgisayar adı, kısa IP aralığı (192.168.1.10-30), tam IP aralığı (192.168.1.10-192.168.1.30),
/// CIDR alt ağı (192.168.1.0/24) ve virgül/noktalı virgülle ayrılmış çoklu girişleri ayrıştırır.
/// </summary>
public static class IpRangeParser
{
    public const int MaxAddressesPerInput = 256;

    public static IReadOnlyList<HostEndpoint> Parse(string input, int defaultPort = NetworkDefaults.AgentHttpPort)
    {
        if (string.IsNullOrWhiteSpace(input))
            return Array.Empty<HostEndpoint>();

        var result = new List<HostEndpoint>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string[] tokens = input.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string rawToken in tokens)
        {
            if (string.IsNullOrWhiteSpace(rawToken))
                continue;

            (string body, int port) = ExtractOptionalPort(rawToken, defaultPort);

            if (TryExpandCidr(body, port, result, seen))
                continue;

            if (TryExpandRange(body, port, result, seen))
                continue;

            AddEndpoint(body, port, result, seen);
        }

        return result;
    }

    private static (string Body, int Port) ExtractOptionalPort(string token, int defaultPort)
    {
        int colonIdx = token.LastIndexOf(':');
        if (colonIdx > 0 && colonIdx < token.Length - 1)
        {
            string portPart = token[(colonIdx + 1)..].Trim();
            if (int.TryParse(portPart, out int parsed) && parsed is >= 1 and <= 65535)
                return (token[..colonIdx].Trim(), parsed);
        }

        return (token.Trim(), defaultPort);
    }

    private static bool TryExpandCidr(string body, int port, List<HostEndpoint> result, HashSet<string> seen)
    {
        int slashIdx = body.IndexOf('/');
        if (slashIdx <= 0 || slashIdx >= body.Length - 1)
            return false;

        string ipPart = body[..slashIdx].Trim();
        string prefixPart = body[(slashIdx + 1)..].Trim();
        if (!TryParseIPv4(ipPart, out uint ipVal) || !int.TryParse(prefixPart, out int prefix) || prefix < 0 || prefix > 32)
            return false;

        if (prefix < 24)
            throw new ArgumentException($"CIDR alt ağı en fazla /24 (en çok {MaxAddressesPerInput} adres) olabilir.");

        uint hostBits = (uint)(32 - prefix);
        uint mask = prefix == 0 ? 0u : ~((1u << (int)hostBits) - 1u);
        uint network = ipVal & mask;
        uint broadcast = network | ~mask;

        uint start = prefix <= 30 ? network + 1 : network;
        uint end = prefix <= 30 ? broadcast - 1 : broadcast;

        for (uint cur = start; cur <= end; cur++)
        {
            AddEndpoint(UIntToIPv4(cur), port, result, seen);
            if (cur == uint.MaxValue)
                break;
        }

        return true;
    }

    private static bool TryExpandRange(string body, int port, List<HostEndpoint> result, HashSet<string> seen)
    {
        int dashIdx = body.IndexOf('-');
        if (dashIdx <= 0 || dashIdx >= body.Length - 1)
            return false;

        string left = body[..dashIdx].Trim();
        string right = body[(dashIdx + 1)..].Trim();

        // Sol taraf IPv4 değilse tireli bilgisayar adıdır (ör. OGRENCI-01, AKILLI-TAHTA-01)
        if (!TryParseIPv4(left, out uint startIp))
            return false;

        uint endIp;
        if (TryParseIPv4(right, out uint fullEndIp))
        {
            endIp = fullEndIp;
        }
        else if (byte.TryParse(right, out byte endOctet))
        {
            byte startOctet = (byte)(startIp & 0xFF);
            if (endOctet < startOctet)
                throw new ArgumentException($"Geçersiz IP aralığı: '{body}' (bitiş başlangıçtan küçük olamaz).");

            endIp = (startIp & 0xFFFFFF00u) | endOctet;
        }
        else
        {
            return false;
        }

        if (endIp < startIp)
            throw new ArgumentException($"Geçersiz IP aralığı: '{body}' (bitiş başlangıçtan küçük olamaz).");

        ulong count = (ulong)endIp - startIp + 1;
        if (count > MaxAddressesPerInput)
            throw new ArgumentException($"Tek seferde en fazla {MaxAddressesPerInput} IP adresi eklenebilir (girilen: {count}).");

        for (uint cur = startIp; cur <= endIp; cur++)
        {
            AddEndpoint(UIntToIPv4(cur), port, result, seen);
            if (cur == uint.MaxValue)
                break;
        }

        return true;
    }

    private static void AddEndpoint(string host, int port, List<HostEndpoint> result, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(host))
            return;

        string key = $"{host}:{port}";
        if (!seen.Add(key))
            return;

        if (result.Count >= MaxAddressesPerInput)
            throw new ArgumentException($"Tek seferde en fazla {MaxAddressesPerInput} IP adresi eklenebilir.");

        result.Add(new HostEndpoint(host, port));
    }

    private static bool TryParseIPv4(string text, out uint value)
    {
        value = 0;
        if (text.Split('.').Length != 4)
            return false;

        if (!IPAddress.TryParse(text, out IPAddress? addr) || addr.AddressFamily != AddressFamily.InterNetwork)
            return false;

        byte[] b = addr.GetAddressBytes();
        value = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        return true;
    }

    private static string UIntToIPv4(uint value)
    {
        return $"{(value >> 24) & 0xFF}.{(value >> 16) & 0xFF}.{(value >> 8) & 0xFF}.{value & 0xFF}";
    }
}
