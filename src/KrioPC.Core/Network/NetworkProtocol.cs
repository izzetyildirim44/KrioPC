using System.Security.Cryptography;
using System.Text;

namespace KrioPC.Core.Network;

public static class NetworkDefaults
{
    public const int AgentHttpPort = 47470;
    public const int DiscoveryUdpPort = 47471;
    public const string DiscoveryRequestMagic = "KRIOPC_DISCOVER_V1";
    public const string TimestampHeader = "X-Krio-Timestamp";
    public const string SignatureHeader = "X-Krio-Signature";
    public const int MaxClockSkewSeconds = 120;
}

public sealed class AgentStatusDto
{
    public string MachineName { get; set; } = Environment.MachineName;
    public string IpAddress { get; set; } = string.Empty;
    public int Port { get; set; } = NetworkDefaults.AgentHttpPort;
    public string MacAddress { get; set; } = string.Empty;
    public string WindowsCaption { get; set; } = string.Empty;
    public string EngineMode { get; set; } = string.Empty;
    public bool IsProtectedCurrent { get; set; }
    public bool IsProtectedNextBoot { get; set; }
    public bool IsRestartRequired { get; set; }
    public bool IsUsbLocked { get; set; }
    public bool IsScreenLocked { get; set; }
    public bool IsInternetLocked { get; set; }
    public string GroupName { get; set; } = "Genel";
    public string OverallStatusText { get; set; } = "Bilinmiyor";
    public List<string> ProtectedDrives { get; set; } = [];
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

    public string Endpoint => $"{IpAddress}:{Port}";
    public string ProtectedDrivesText => ProtectedDrives.Count > 0 ? string.Join(", ", ProtectedDrives) : "Yok";
}

public sealed class RemoteCommandRequest
{
    /// <summary>
    /// Desteklenen komutlar: status, enable, disable, restart, shutdown, protect-drive, unprotect-drive,
    /// usb-lock, usb-unlock, lock-screen, unlock-screen, push-file, one-time-thaw
    /// </summary>
    public string Action { get; set; } = "status";
    public string? TargetDrive { get; set; }
    public string? Message { get; set; }
    public string? FileName { get; set; }
    public string? FileContentBase64 { get; set; }
}

public sealed class RemoteCommandResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool RequiresRestart { get; set; }
    public AgentStatusDto? Status { get; set; }
    public string? ScreenshotBase64 { get; set; }
}

public sealed class DiscoveryBeacon
{
    public string Magic { get; set; } = "KRIOPC_AGENT_V1";
    public string MachineName { get; set; } = Environment.MachineName;
    public int HttpPort { get; set; } = NetworkDefaults.AgentHttpPort;
    public string MacAddress { get; set; } = string.Empty;
    public string Version { get; set; } = "1.1.0";
}

/// <summary>
/// Yerel ağ komutlarını HMAC-SHA256 ve zaman damgası ile imzalar ve doğrular.
/// </summary>
public static class NetworkSecurity
{
    public static string ComputeSignature(string sharedSecret, long unixTimestampSeconds, string body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharedSecret);

        byte[] keyBytes = Encoding.UTF8.GetBytes(sharedSecret);
        byte[] dataBytes = Encoding.UTF8.GetBytes($"{unixTimestampSeconds}:{body}");
        byte[] mac = HMACSHA256.HashData(keyBytes, dataBytes);
        return Convert.ToHexString(mac);
    }

    public static bool VerifySignature(
        string sharedSecret,
        long unixTimestampSeconds,
        string body,
        string providedSignature,
        DateTimeOffset? nowOverride = null)
    {
        if (string.IsNullOrWhiteSpace(sharedSecret) || string.IsNullOrWhiteSpace(providedSignature))
            return false;

        long nowUnix = (nowOverride ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        if (Math.Abs(nowUnix - unixTimestampSeconds) > NetworkDefaults.MaxClockSkewSeconds)
            return false;

        string expected = ComputeSignature(sharedSecret, unixTimestampSeconds, body);
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expected);
        byte[] actualBytes = Encoding.UTF8.GetBytes(providedSignature.Trim().ToUpperInvariant());

        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}
