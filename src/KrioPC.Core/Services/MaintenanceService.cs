using KrioPC.Core.Localization;
using KrioPC.Core.Models;

namespace KrioPC.Core.Services;

/// <summary>
/// Tek seferlik çözme ve zamanlı bakım/güncelleme görevlerini yönetir.
/// </summary>
public sealed class MaintenanceService
{
    public const string MaintenanceStartTaskName = "KrioPC_Bakim_Baslat";
    public const string MaintenanceEndTaskName = "KrioPC_Bakim_Bitir";
    public const string OneTimeRefreezeTaskName = "KrioPC_TekSeferlik_TekrarDondur";
    public const string AutoShutdownTaskName = "KrioPC_Otomatik_Kapatma";

    private readonly SettingsService _settingsService;
    private readonly string _serviceExePath;

    public MaintenanceService(SettingsService settingsService, string? serviceExePath = null)
    {
        _settingsService = settingsService;
        _serviceExePath = serviceExePath ?? Path.Combine(AppContext.BaseDirectory, "KrioPC.Service.exe");
    }

    /// <summary>
    /// Sistemi bir kez çözer; bakım bitip bilgisayar yeniden başlatıldığında otomatik tekrar dondurma işaretini koyar.
    /// </summary>
    public async Task<OperationResult> ScheduleOneTimeThawAsync(
        IProtectionEngine engine,
        CancellationToken cancellationToken = default)
    {
        OperationResult disableResult = await engine.DisableFilterAsync(cancellationToken);
        if (!disableResult.Success)
            return disableResult;

        KrioSettings settings = _settingsService.Load();
        settings.PendingOneTimeRefreeze = true;
        _settingsService.Save(settings);

        // Açılışta otomatik tekrar dondurma görevini kur (mevcutsa günceller)
        if (File.Exists(_serviceExePath))
        {
            string args = $"/Create /TN \"{OneTimeRefreezeTaskName}\" /TR \"\\\"{_serviceExePath}\\\" --auto-refreeze\" /SC ONSTART /RU SYSTEM /RL HIGHEST /F";
            await ProcessRunner.RunAsync("schtasks.exe", args, 15_000, cancellationToken);
        }

        return new OperationResult(
            true,
            LocalizationService.Instance["OpOneTimeThawReady"],
            RequiresRestart: true);
    }

    /// <summary>
    /// Haftalık bakım/güncelleme takvimini kaydeder ve Windows Görev Zamanlayıcı görevlerini kurar/kaldırır.
    /// </summary>
    public async Task<OperationResult> SaveMaintenanceScheduleAsync(
        MaintenanceSchedule schedule,
        CancellationToken cancellationToken = default)
    {
        KrioSettings settings = _settingsService.Load();
        settings.Maintenance = schedule;
        _settingsService.Save(settings);

        if (!schedule.Enabled)
        {
            await ProcessRunner.RunAsync("schtasks.exe", $"/Delete /TN \"{MaintenanceStartTaskName}\" /F", 15_000, cancellationToken);
            await ProcessRunner.RunAsync("schtasks.exe", $"/Delete /TN \"{MaintenanceEndTaskName}\" /F", 15_000, cancellationToken);
            return new OperationResult(true, LocalizationService.Instance["OpMaintDisabled"]);
        }

        if (!TimeSpan.TryParse(schedule.StartTime, out TimeSpan startTime))
            return new OperationResult(false, LocalizationService.Instance["OpMaintInvalidTime"]);

        int durationMinutes = Math.Clamp(schedule.DurationMinutes, 15, 360);
        TimeSpan endTime = startTime.Add(TimeSpan.FromMinutes(durationMinutes));
        if (endTime.TotalHours >= 24)
            endTime = endTime.Subtract(TimeSpan.FromHours(24));

        string dayCode = ToSchtasksDay(schedule.DayOfWeek);
        string startStr = $"{startTime.Hours:D2}:{startTime.Minutes:D2}";
        string endStr = $"{endTime.Hours:D2}:{endTime.Minutes:D2}";

        string startArgs = $"/Create /TN \"{MaintenanceStartTaskName}\" /TR \"\\\"{_serviceExePath}\\\" --maintenance-start\" /SC WEEKLY /D {dayCode} /ST {startStr} /RU SYSTEM /RL HIGHEST /F";
        string endArgs = $"/Create /TN \"{MaintenanceEndTaskName}\" /TR \"\\\"{_serviceExePath}\\\" --maintenance-end\" /SC WEEKLY /D {dayCode} /ST {endStr} /RU SYSTEM /RL HIGHEST /F";

        ProcessExecutionResult r1 = await ProcessRunner.RunAsync("schtasks.exe", startArgs, 15_000, cancellationToken);
        ProcessExecutionResult r2 = await ProcessRunner.RunAsync("schtasks.exe", endArgs, 15_000, cancellationToken);

        if (r1.ExitCode == 0 && r2.ExitCode == 0)
        {
            return new OperationResult(
                true,
                LocalizationService.Instance.Format("OpMaintSaved", schedule.DayOfWeek, startStr, endStr));
        }

        return new OperationResult(
            false,
            LocalizationService.Instance.Format("OpMaintFailed", $"{r1.CombinedOutput} {r2.CombinedOutput}".Trim()));
    }

    /// <summary>
    /// Okul çıkış saatinde bilgisayarın her gün otomatik kapanması için Windows görevini kurar/kaldırır.
    /// </summary>
    public async Task<OperationResult> SaveAutoShutdownScheduleAsync(
        bool enabled,
        string shutdownTimeText,
        CancellationToken cancellationToken = default)
    {
        KrioSettings settings = _settingsService.Load();
        settings.AutoShutdownEnabled = enabled;
        settings.AutoShutdownTime = shutdownTimeText.Trim();
        _settingsService.Save(settings);

        if (!enabled)
        {
            await ProcessRunner.RunAsync("schtasks.exe", $"/Delete /TN \"{AutoShutdownTaskName}\" /F", 15_000, cancellationToken);
            return new OperationResult(true, "Günlük otomatik kapatma görevi kapatıldı.");
        }

        if (!TimeSpan.TryParse(shutdownTimeText.Trim(), out TimeSpan ts))
            return new OperationResult(false, "Geçersiz saat biçimi. Lütfen SS:DD biçiminde girin (ör. 17:30).");

        string timeStr = $"{ts.Hours:D2}:{ts.Minutes:D2}";
        string args = $"/Create /TN \"{AutoShutdownTaskName}\" /TR \"shutdown.exe /s /t 60 /f\" /SC DAILY /ST {timeStr} /RU SYSTEM /RL HIGHEST /F";
        ProcessExecutionResult res = await ProcessRunner.RunAsync("schtasks.exe", args, 15_000, cancellationToken);

        return res.ExitCode == 0
            ? new OperationResult(true, $"Günlük otomatik kapatma her gün saat {timeStr} için ayarlandı.")
            : new OperationResult(false, $"Otomatik kapatma görevi kurulamadı: {res.CombinedOutput}");
    }

    public static string ToSchtasksDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "MON",
        DayOfWeek.Tuesday => "TUE",
        DayOfWeek.Wednesday => "WED",
        DayOfWeek.Thursday => "THU",
        DayOfWeek.Friday => "FRI",
        DayOfWeek.Saturday => "SAT",
        DayOfWeek.Sunday => "SUN",
        _ => "FRI"
    };

    public static string GetTurkishDayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Pazartesi",
        DayOfWeek.Tuesday => "Salı",
        DayOfWeek.Wednesday => "Çarşamba",
        DayOfWeek.Thursday => "Perşembe",
        DayOfWeek.Friday => "Cuma",
        DayOfWeek.Saturday => "Cumartesi",
        DayOfWeek.Sunday => "Pazar",
        _ => "Cuma"
    };
}
