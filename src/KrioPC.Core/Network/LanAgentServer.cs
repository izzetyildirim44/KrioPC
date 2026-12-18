using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using KrioPC.Core.Models;
using KrioPC.Core.Services;

namespace KrioPC.Core.Network;

/// <summary>
/// Sınıf bilgisayarında çalışarak öğretmen konsolundan gelen imzalı uzaktan yönetim
/// komutlarını kabul eden ve UDP keşif yanıtı veren hafif yerel ağ ajanı.
/// </summary>
public sealed class LanAgentServer : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IProtectionEngine _engine;
    private readonly IUsbStorageService _usbService;
    private readonly IInternetLockService _internetLockService;
    private readonly IClassroomActionService _classroomService;
    private readonly MaintenanceService _maintenanceService;
    private readonly Func<string> _sharedSecretProvider;
    private readonly int _httpPort;
    private readonly int _udpPort;
    private readonly bool _bindLocalhostOnly;

    private HttpListener? _httpListener;
    private UdpClient? _udpClient;
    private CancellationTokenSource? _cts;
    private Task? _httpLoopTask;
    private Task? _udpLoopTask;

    public event Action<string>? LogMessage;

    public bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;
    public int HttpPort => _httpPort;

    public LanAgentServer(
        IProtectionEngine engine,
        Func<string> sharedSecretProvider,
        int httpPort = NetworkDefaults.AgentHttpPort,
        int udpPort = NetworkDefaults.DiscoveryUdpPort,
        bool bindLocalhostOnly = false,
        IUsbStorageService? usbService = null,
        IClassroomActionService? classroomService = null,
        MaintenanceService? maintenanceService = null,
        IInternetLockService? internetLockService = null)
    {
        _engine = engine;
        _usbService = usbService ?? new UsbStorageService();
        _internetLockService = internetLockService ?? new InternetLockService();
        _classroomService = classroomService ?? new ClassroomActionService();
        _maintenanceService = maintenanceService ?? new MaintenanceService(new SettingsService());
        _sharedSecretProvider = sharedSecretProvider;
        _httpPort = httpPort;
        _udpPort = udpPort;
        _bindLocalhostOnly = bindLocalhostOnly;
    }

    public void Start()
    {
        if (IsRunning)
            return;

        _cts = new CancellationTokenSource();
        _httpListener = new HttpListener();

        string prefix = _bindLocalhostOnly
            ? $"http://127.0.0.1:{_httpPort}/"
            : $"http://+:{_httpPort}/";

        try
        {
            _httpListener.Prefixes.Add(prefix);
            _httpListener.Start();
        }
        catch (HttpListenerException) when (!_bindLocalhostOnly)
        {
            // Yönetici yetkisi yoksa veya URL ACL eksikse localhost'a geri dön
            _httpListener.Close();
            _httpListener = new HttpListener();
            _httpListener.Prefixes.Add($"http://127.0.0.1:{_httpPort}/");
            _httpListener.Start();
            Log("Uyarı: Ağ arayüzü dinlemesi için yönetici yetkisi gerekiyor; yalnızca yerel (127.0.0.1) dinleme başlatıldı.");
        }

        _httpLoopTask = Task.Run(() => RunHttpLoopAsync(_cts.Token));

        if (_udpPort > 0)
        {
            try
            {
                _udpClient = new UdpClient(_udpPort);
                _udpLoopTask = Task.Run(() => RunUdpDiscoveryLoopAsync(_cts.Token));
            }
            catch (SocketException ex)
            {
                Log($"UDP keşif dinleyicisi başlatılamadı (port {_udpPort}): {ex.Message}");
            }
        }

        Log($"KrioPC Yerel Ağ Ajanı başlatıldı (HTTP:{_httpPort}, UDP:{_udpPort}).");
    }

    public async Task StopAsync()
    {
        if (_cts is null)
            return;

        await _cts.CancelAsync();

        try { _httpListener?.Stop(); } catch { /* yok say */ }
        try { _httpListener?.Close(); } catch { /* yok say */ }
        try { _udpClient?.Close(); } catch { /* yok say */ }
        try { _udpClient?.Dispose(); } catch { /* yok say */ }

        if (_httpLoopTask is not null)
            try { await _httpLoopTask; } catch { /* yok say */ }

        if (_udpLoopTask is not null)
            try { await _udpLoopTask; } catch { /* yok say */ }

        _cts.Dispose();
        _cts = null;
        _httpListener = null;
        _udpClient = null;
        Log("KrioPC Yerel Ağ Ajanı durduruldu.");
    }

    private async Task RunHttpLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _httpListener is { IsListening: true })
        {
            HttpListenerContext context;
            try
            {
                context = await _httpListener.GetContextAsync().WaitAsync(ct);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleHttpRequestAsync(context, ct), ct);
        }
    }

    private async Task HandleHttpRequestAsync(HttpListenerContext context, CancellationToken ct)
    {
        HttpListenerRequest req = context.Request;
        HttpListenerResponse res = context.Response;

        try
        {
            if (!string.Equals(req.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(req.Url?.AbsolutePath, "/api/command", StringComparison.OrdinalIgnoreCase))
            {
                await WriteJsonAsync(res, 404, new RemoteCommandResponse
                {
                    Success = false,
                    Message = "Geçersiz uç nokta."
                }, ct);
                return;
            }

            string body;
            using (var reader = new StreamReader(req.InputStream, Encoding.UTF8))
            {
                body = await reader.ReadToEndAsync(ct);
            }

            string sharedSecret = _sharedSecretProvider();
            string? tsHeader = req.Headers[NetworkDefaults.TimestampHeader];
            string? sigHeader = req.Headers[NetworkDefaults.SignatureHeader];

            if (string.IsNullOrWhiteSpace(sharedSecret) ||
                !long.TryParse(tsHeader, out long unixTs) ||
                string.IsNullOrWhiteSpace(sigHeader) ||
                !NetworkSecurity.VerifySignature(sharedSecret, unixTs, body, sigHeader))
            {
                Log($"Yetkisiz ağ isteği reddedildi ({req.RemoteEndPoint}).");
                await WriteJsonAsync(res, 401, new RemoteCommandResponse
                {
                    Success = false,
                    Message = "Yetkisiz istek: Ağ güvenlik anahtarı hatalı veya zaman damgası geçersiz."
                }, ct);
                return;
            }

            RemoteCommandRequest? cmd = JsonSerializer.Deserialize<RemoteCommandRequest>(body, JsonOptions);
            if (cmd is null)
            {
                await WriteJsonAsync(res, 400, new RemoteCommandResponse
                {
                    Success = false,
                    Message = "Komut gövdesi okunamadı."
                }, ct);
                return;
            }

            RemoteCommandResponse response = await ExecuteCommandAsync(cmd, ct);
            await WriteJsonAsync(res, response.Success ? 200 : 400, response, ct);
        }
        catch (Exception ex)
        {
            Log($"İstek işlenirken hata: {ex.Message}");
            try
            {
                await WriteJsonAsync(res, 500, new RemoteCommandResponse
                {
                    Success = false,
                    Message = $"Sunucu hatası: {ex.Message}"
                }, ct);
            }
            catch { /* yok say */ }
        }
        finally
        {
            try { res.Close(); } catch { /* yok say */ }
        }
    }

    private async Task<RemoteCommandResponse> ExecuteCommandAsync(RemoteCommandRequest cmd, CancellationToken ct)
    {
        string action = cmd.Action.Trim().ToLowerInvariant();
        Log($"Uzaktan komut alındı: {action} {cmd.TargetDrive}".Trim());

        string? screenshotBase64 = null;
        OperationResult opResult = action switch
        {
            "status" => new OperationResult(true, "Durum başarıyla alındı."),
            "enable" => await _engine.EnableFilterAsync(ct),
            "disable" => await _engine.DisableFilterAsync(ct),
            "restart" => await _engine.RestartComputerAsync(ct),
            "shutdown" => _classroomService.ShutdownComputer(),
            "protect-drive" => await _engine.ProtectDriveAsync(cmd.TargetDrive ?? "C:", ct),
            "unprotect-drive" => await _engine.UnprotectDriveAsync(cmd.TargetDrive ?? "C:", ct),
            "usb-lock" => _usbService.SetUsbStorageLocked(true),
            "usb-unlock" => _usbService.SetUsbStorageLocked(false),
            "net-lock" => _internetLockService.SetInternetLocked(true),
            "net-unlock" => _internetLockService.SetInternetLocked(false),
            "lock-screen" => _classroomService.LockScreen(cmd.Message ?? "Dikkat! Lütfen öğretmeni dinleyin."),
            "unlock-screen" => _classroomService.UnlockScreen(),
            "push-file" => _classroomService.SavePushedFile(cmd.FileName ?? string.Empty, cmd.FileContentBase64 ?? string.Empty),
            "one-time-thaw" => await _maintenanceService.ScheduleOneTimeThawAsync(_engine, ct),
            "screenshot" => CaptureScreenshotResult(out screenshotBase64),
            _ => new OperationResult(false, $"Bilinmeyen komut: {action}")
        };

        ProtectionOverview overview = await _engine.GetOverviewAsync(ct);
        bool usbLocked = _usbService.IsUsbStorageLocked();
        bool screenLocked = _classroomService.IsScreenLocked();
        bool netLocked = _internetLockService.IsInternetLocked();
        string usbSuffix = usbLocked ? " | USB: Kilitli" : string.Empty;
        string netSuffix = netLocked ? " | İnternet: Kilitli" : string.Empty;
        string lockSuffix = screenLocked ? " | Ekran: Kilitli" : string.Empty;

        var statusDto = new AgentStatusDto
        {
            MachineName = Environment.MachineName,
            Port = _httpPort,
            MacAddress = WakeOnLanService.GetPrimaryMacAddress(),
            WindowsCaption = overview.WindowsCaption,
            EngineMode = overview.EngineMode,
            IsProtectedCurrent = overview.IsFilterEnabledCurrent,
            IsProtectedNextBoot = overview.IsFilterEnabledNextBoot,
            IsRestartRequired = overview.IsRestartRequired,
            IsUsbLocked = usbLocked,
            IsScreenLocked = screenLocked,
            IsInternetLocked = netLocked,
            OverallStatusText = $"{overview.OverallStatusText}{usbSuffix}{netSuffix}{lockSuffix}",
            ProtectedDrives = overview.Drives
                .Where(d => d.IsProtectedCurrent || d.IsProtectedNextBoot)
                .Select(d => d.DriveLetter)
                .ToList(),
            LastSeenUtc = DateTime.UtcNow
        };

        if (action is not ("status" or "screenshot"))
        {
            new AuditLogService().Append("LAN Ajanı", action, Environment.MachineName, opResult.Success, opResult.Message);
        }

        return new RemoteCommandResponse
        {
            Success = opResult.Success,
            Message = opResult.Message,
            RequiresRestart = opResult.RequiresRestart,
            Status = statusDto,
            ScreenshotBase64 = screenshotBase64
        };
    }

    private OperationResult CaptureScreenshotResult(out string? base64)
    {
        base64 = _classroomService.CaptureScreenThumbnailBase64(320, 180);
        return string.IsNullOrWhiteSpace(base64)
            ? new OperationResult(false, "Ekran görüntüsü alınamadı (aktif masaüstü oturumu yok).")
            : new OperationResult(true, "Ekran görüntüsü alındı.");
    }

    private async Task RunUdpDiscoveryLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udpClient is not null)
        {
            UdpReceiveResult received;
            try
            {
                received = await _udpClient.ReceiveAsync(ct);
            }
            catch
            {
                break;
            }

            string text = Encoding.UTF8.GetString(received.Buffer).Trim();
            if (!string.Equals(text, NetworkDefaults.DiscoveryRequestMagic, StringComparison.Ordinal))
                continue;

            var beacon = new DiscoveryBeacon
            {
                MachineName = Environment.MachineName,
                HttpPort = _httpPort,
                MacAddress = WakeOnLanService.GetPrimaryMacAddress()
            };

            byte[] replyBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(beacon, JsonOptions));
            try
            {
                await _udpClient.SendAsync(replyBytes, received.RemoteEndPoint, ct);
            }
            catch { /* yok say */ }
        }
    }

    private static async Task WriteJsonAsync(HttpListenerResponse res, int statusCode, RemoteCommandResponse payload, CancellationToken ct)
    {
        res.StatusCode = statusCode;
        res.ContentType = "application/json; charset=utf-8";
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOptions));
        res.ContentLength64 = bytes.Length;
        await res.OutputStream.WriteAsync(bytes, ct);
    }

    private void Log(string message) => LogMessage?.Invoke(message);

    public async ValueTask DisposeAsync() => await StopAsync();
}
