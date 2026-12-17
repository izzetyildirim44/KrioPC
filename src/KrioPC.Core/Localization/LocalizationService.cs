using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace KrioPC.Core.Localization;

public sealed record LanguageOption(string Code, string NativeName);

/// <summary>
/// KrioPC çoklu dil servisi (20 Avrupa dili gömülü kaynak olarak desteklenir).
/// </summary>
public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    public static IReadOnlyList<LanguageOption> SupportedLanguages { get; } =
    [
        new("tr", "Türkçe"),
        new("en", "English"),
        new("de", "Deutsch"),
        new("fr", "Français"),
        new("es", "Español"),
        new("it", "Italiano"),
        new("pt", "Português"),
        new("nl", "Nederlands"),
        new("pl", "Polski"),
        new("ru", "Русский"),
        new("uk", "Українська"),
        new("cs", "Čeština"),
        new("hu", "Magyar"),
        new("ro", "Română"),
        new("sv", "Svenska"),
        new("el", "Ελληνικά"),
        new("bg", "Български"),
        new("da", "Dansk"),
        new("fi", "Suomi"),
        new("nb", "Norsk")
    ];

    private readonly Dictionary<string, Dictionary<string, string>> _catalogs = new(StringComparer.OrdinalIgnoreCase);
    private string _currentLanguage = "tr";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string CurrentLanguage => _currentLanguage;

    private LocalizationService()
    {
        LoadEmbeddedCatalogs();
    }

    public string this[string key] => GetString(key);

    public string GetString(string key)
    {
        if (_catalogs.TryGetValue(_currentLanguage, out var currentDict) &&
            currentDict.TryGetValue(key, out string? val) &&
            !string.IsNullOrEmpty(val))
        {
            return val;
        }

        if (_catalogs.TryGetValue("en", out var enDict) &&
            enDict.TryGetValue(key, out string? enVal) &&
            !string.IsNullOrEmpty(enVal))
        {
            return enVal;
        }

        if (_catalogs.TryGetValue("tr", out var trDict) &&
            trDict.TryGetValue(key, out string? trVal) &&
            !string.IsNullOrEmpty(trVal))
        {
            return trVal;
        }

        return key;
    }

    public string Format(string key, params object[] args)
    {
        string template = GetString(key);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch
        {
            return template;
        }
    }

    public void SetLanguage(string? languageCode)
    {
        string resolved = ResolveLanguageCode(languageCode);
        if (string.Equals(_currentLanguage, resolved, StringComparison.OrdinalIgnoreCase))
            return;

        _currentLanguage = resolved;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    public string ResolveLanguageCode(string? preferredCode)
    {
        if (!string.IsNullOrWhiteSpace(preferredCode) &&
            !preferredCode.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            string normalized = NormalizeCode(preferredCode);
            if (_catalogs.ContainsKey(normalized))
                return normalized;
        }

        string osLang = NormalizeCode(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        if (_catalogs.ContainsKey(osLang))
            return osLang;

        return _catalogs.ContainsKey("en") ? "en" : "tr";
    }

    public IReadOnlyDictionary<string, string>? GetCatalog(string languageCode)
    {
        return _catalogs.TryGetValue(NormalizeCode(languageCode), out var dict) ? dict : null;
    }

    private static string NormalizeCode(string code)
    {
        string c = code.Trim().ToLowerInvariant();
        if (c.Contains('-'))
            c = c.Split('-')[0];
        return c == "no" ? "nb" : c;
    }

    private void LoadEmbeddedCatalogs()
    {
        Assembly asm = typeof(LocalizationService).Assembly;
        const string prefix = "KrioPC.Core.Localization.Lang.";

        foreach (string resName in asm.GetManifestResourceNames())
        {
            if (!resName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !resName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string code = resName[prefix.Length..^5].ToLowerInvariant();
            using Stream? stream = asm.GetManifestResourceStream(resName);
            if (stream is null)
                continue;

            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(stream);
            if (dict is not null)
                _catalogs[code] = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
        }
    }
}
