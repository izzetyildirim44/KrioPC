using System.Text.Json;

namespace KrioPC.Core.Services;

public sealed class AuditLogEntry
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Category { get; set; } = "Sistem";
    public string Action { get; set; } = string.Empty;
    public string Target { get; set; } = Environment.MachineName;
    public bool Success { get; set; } = true;
    public string Result { get; set; } = string.Empty;

    public string TimeDisplay => TimestampUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
    public string StatusBadge => Success ? "Başarılı" : "Hata";
}

/// <summary>
/// KrioPC koruma, bakım, USB, internet kilidi ve yerel ağ işlemlerini tarihli olarak kaydeder.
/// </summary>
public sealed class AuditLogService
{
    private const int MaxRetainedEntries = 500;
    private static readonly object SyncLock = new();

    public static string DefaultLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "KrioPC",
        "audit.jsonl");

    private readonly string _logPath;

    public AuditLogService(string? logPath = null)
    {
        _logPath = logPath ?? DefaultLogPath;
    }

    public void Append(string category, string action, string target, bool success, string result)
    {
        try
        {
            var entry = new AuditLogEntry
            {
                TimestampUtc = DateTime.UtcNow,
                Category = category,
                Action = action,
                Target = string.IsNullOrWhiteSpace(target) ? Environment.MachineName : target,
                Success = success,
                Result = result
            };

            lock (SyncLock)
            {
                string dir = Path.GetDirectoryName(_logPath)!;
                Directory.CreateDirectory(dir);
                File.AppendAllText(_logPath, JsonSerializer.Serialize(entry) + Environment.NewLine);

                string[] lines = File.ReadAllLines(_logPath);
                if (lines.Length > MaxRetainedEntries)
                {
                    File.WriteAllLines(_logPath, lines.Skip(lines.Length - MaxRetainedEntries));
                }
            }
        }
        catch
        {
            // Günlük yazma hatası ana akışı kesmemeli
        }
    }

    public List<AuditLogEntry> ReadRecent(int maxCount = 200)
    {
        var list = new List<AuditLogEntry>();
        try
        {
            lock (SyncLock)
            {
                if (!File.Exists(_logPath))
                    return list;

                foreach (string line in File.ReadAllLines(_logPath).Reverse())
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;

                    try
                    {
                        AuditLogEntry? item = JsonSerializer.Deserialize<AuditLogEntry>(line);
                        if (item is not null)
                        {
                            list.Add(item);
                            if (list.Count >= maxCount)
                                break;
                        }
                    }
                    catch
                    {
                        // Bozuk satır atlanır
                    }
                }
            }
        }
        catch
        {
            // Okuma hatasında boş liste döndür
        }

        return list;
    }

    public void Clear()
    {
        try
        {
            lock (SyncLock)
            {
                if (File.Exists(_logPath))
                    File.Delete(_logPath);
            }
        }
        catch
        {
            // Yok say
        }
    }
}
