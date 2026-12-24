using System.ServiceProcess;
using KrioPC.Core.Services;

namespace KrioPC.Service;

/// <summary>
/// KrioPC yerel Windows Hizmeti (LocalSystem).
/// - Kapanış / Yeniden Başlatma (OnShutdown): Mavi "Yeniden başlatılıyor..." ekranı sırasında
///   Akıllı Kalkan geri yüklemesini senkron tamamlar; böylece sonraki açılışta masaüstü 0 sn'de tertemiz gelir.
/// - Açılış (OnStart): Elektrik kesintisi gibi ani kapanışlarda Session 0 erken açılış aşamasında
///   (masaüstü gelmeden önce) kalan değişiklikleri geri yükler.
/// </summary>
internal sealed class KrioPcWindowsService : ServiceBase
{
    public const string NativeServiceName = "KrioPCService";
    private readonly Action<string> _log;

    public KrioPcWindowsService(Action<string> log)
    {
        _log = log;
        ServiceName = NativeServiceName;
        CanShutdown = true;
        CanStop = true;
        AutoLog = false;
    }

    protected override void OnStart(string[] args)
    {
        ExecuteRestore("Açılış (Session 0)", timeoutMs: 12_000);
    }

    protected override void OnShutdown()
    {
        ExecuteRestore("Kapanış (Pre-Reboot)", timeoutMs: 15_000);
        base.OnShutdown();
    }

    private void ExecuteRestore(string phase, int timeoutMs)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            var settingsService = new SettingsService();
            var engine = new SmartShieldEngine(settingsService);
            int restored = engine.RestoreAllFromBaseline(cts.Token);
            _log($"[{phase}] Akıllı Kalkan geri yükleme tamamlandı. İşlenen öğe: {restored}");
        }
        catch (OperationCanceledException)
        {
            _log($"[{phase}] Geri yükleme güvenlik zaman aşımına ({timeoutMs} ms) ulaştı.");
        }
        catch (Exception ex)
        {
            _log($"[{phase}] Geri yükleme hatası: {ex.Message}");
        }
    }
}
