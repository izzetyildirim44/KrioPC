using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace KrioPC.Core.Network;

/// <summary>
/// Öğretmen / BT yöneticisi bilgisayarından yerel ağdaki KrioPC ajanlarını
/// keşfeder ve imzalı uzaktan komutlar gönderir.
/// </summary>
public sealed class LanConsoleClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;

    public LanConsoleClient(TimeSpan? timeout = null)
    {
        _httpClient = new HttpClient
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(8)
        };
    }

    /// <summary>
    /// Yerel ağda UDP yayın (broadcast) ile KrioPC ajanlarını keşfeder.
    /// </summary>
    public async Task<List<AgentStatusDto>> DiscoverAgentsAsync(
        int discoveryPort = NetworkDefaults.DiscoveryUdpPort,
        int waitMs = 1500,
        CancellationToken cancellationToken = default)
    {
        var discovered = new Dictionary<string, AgentStatusDto>(StringComparer.OrdinalIgnoreCase);

        using var udp = new UdpClient();
        udp.EnableBroadcast = true;
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        byte[] requestBytes = Encoding.UTF8.GetBytes(NetworkDefaults.DiscoveryRequestMagic);
        var broadcastEp = new IPEndPoint(IPAddress.Broadcast, discoveryPort);
        await udp.SendAsync(requestBytes, broadcastEp, cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(waitMs);

        while (!timeoutCts.IsCancellationRequested)
        {
            try
            {
                UdpReceiveResult reply = await udp.ReceiveAsync(timeoutCts.Token);
                string json = Encoding.UTF8.GetString(reply.Buffer);
                DiscoveryBeacon? beacon = JsonSerializer.Deserialize<DiscoveryBeacon>(json, JsonOptions);

                if (beacon is null || !string.Equals(beacon.Magic, "KRIOPC_AGENT_V1", StringComparison.Ordinal))
                    continue;

                string ip = reply.RemoteEndPoint.Address.ToString();
                string key = $"{ip}:{beacon.HttpPort}";
                if (!discovered.ContainsKey(key))
                {
                    discovered[key] = new AgentStatusDto
                    {
                        MachineName = beacon.MachineName,
                        IpAddress = ip,
                        Port = beacon.HttpPort,
                        MacAddress = beacon.MacAddress ?? string.Empty,
                        OverallStatusText = Localization.LocalizationService.Instance["LanStatusDiscovered"],
                        LastSeenUtc = DateTime.UtcNow
                    };
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Hatalı UDP paketlerini atla
            }
        }

        return discovered.Values.OrderBy(a => a.MachineName).ToList();
    }

    /// <summary>
    /// Tek bir hedef KrioPC ajanına HMAC-SHA256 imzalı komut gönderir.
    /// </summary>
    public async Task<RemoteCommandResponse> SendCommandAsync(
        string host,
        int port,
        string sharedSecret,
        RemoteCommandRequest command,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sharedSecret))
        {
            return new RemoteCommandResponse
            {
                Success = false,
                Message = "Ağ güvenlik anahtarı boş olamaz."
            };
        }

        string url = $"http://{host.Trim()}:{port}/api/command";
        string body = JsonSerializer.Serialize(command, JsonOptions);
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string signature = NetworkSecurity.ComputeSignature(sharedSecret, timestamp, body);

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Add(NetworkDefaults.TimestampHeader, timestamp.ToString());
        request.Headers.Add(NetworkDefaults.SignatureHeader, signature);

        try
        {
            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
            string responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            RemoteCommandResponse? parsed = JsonSerializer.Deserialize<RemoteCommandResponse>(responseBody, JsonOptions);
            if (parsed is not null)
            {
                if (parsed.Status is not null)
                {
                    parsed.Status.IpAddress = host.Trim();
                    parsed.Status.Port = port;
                }
                return parsed;
            }

            return new RemoteCommandResponse
            {
                Success = response.IsSuccessStatusCode,
                Message = $"HTTP {(int)response.StatusCode}: {responseBody}"
            };
        }
        catch (Exception ex)
        {
            return new RemoteCommandResponse
            {
                Success = false,
                Message = $"Bağlantı hatası ({host}:{port}): {ex.Message}"
            };
        }
    }

    /// <summary>
    /// Birden çok sınıf bilgisayarına aynı komutu paralel olarak gönderir.
    /// </summary>
    public async Task<Dictionary<string, RemoteCommandResponse>> SendBulkCommandAsync(
        IEnumerable<AgentStatusDto> targets,
        string sharedSecret,
        RemoteCommandRequest command,
        CancellationToken cancellationToken = default)
    {
        var tasks = targets.Select(async target =>
        {
            RemoteCommandResponse result = await SendCommandAsync(
                target.IpAddress, target.Port, sharedSecret, command, cancellationToken);
            return (Key: target.Endpoint, Result: result);
        });

        var pairs = await Task.WhenAll(tasks);
        return pairs.ToDictionary(p => p.Key, p => p.Result);
    }

    public void Dispose() => _httpClient.Dispose();
}
