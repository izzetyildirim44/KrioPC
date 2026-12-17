namespace KrioPC.Core.Services;

/// <summary>
/// Bilgisayarın Windows 10/11 sürümüne göre en uygun koruma motorunu otomatik seçer.
/// </summary>
public static class ProtectionEngineFactory
{
    public static IProtectionEngine CreateAuto(SettingsService settingsService)
    {
        WindowsEditionInfo edition = WindowsEditionDetector.DetectCurrent();
        return edition.SupportsUwf
            ? new UwfProtectionEngine()
            : new SmartShieldEngine(settingsService);
    }
}
