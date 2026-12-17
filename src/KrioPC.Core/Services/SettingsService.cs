using System.Text.Json;
using KrioPC.Core.Models;

namespace KrioPC.Core.Services;

/// <summary>
/// Uygulama ayarlarını ProgramData altında güvenli bir JSON dosyasında saklar.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFilePath;

    public SettingsService(string? customSettingsFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customSettingsFilePath))
        {
            _settingsFilePath = customSettingsFilePath;
            return;
        }

        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string appFolder = Path.Combine(programData, "KrioPC");
        _settingsFilePath = Path.Combine(appFolder, "settings.json");
    }

    public string SettingsFilePath => _settingsFilePath;

    public KrioSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
                return new KrioSettings();

            string json = File.ReadAllText(_settingsFilePath);
            return JsonSerializer.Deserialize<KrioSettings>(json, SerializerOptions) ?? new KrioSettings();
        }
        catch
        {
            return new KrioSettings();
        }
    }

    public void Save(KrioSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string? directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        settings.LastUpdatedUtc = DateTime.UtcNow;
        string json = JsonSerializer.Serialize(settings, SerializerOptions);
        File.WriteAllText(_settingsFilePath, json);
    }
}
