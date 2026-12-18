using KrioPC.Core.Localization;

namespace KrioPC.Core.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void TumAvrupaDilleri_YuklenmeliVeEksiksizAnahtarIcermeli()
    {
        var loc = LocalizationService.Instance;
        IReadOnlyDictionary<string, string>? reference = loc.GetCatalog("tr");
        Assert.NotNull(reference);
        Assert.True(reference!.Count >= 80);

        Assert.Equal(20, LocalizationService.SupportedLanguages.Count);

        foreach (LanguageOption lang in LocalizationService.SupportedLanguages)
        {
            IReadOnlyDictionary<string, string>? catalog = loc.GetCatalog(lang.Code);
            Assert.True(catalog is not null, $"Dil kataloğu yüklenemedi: {lang.Code}");

            foreach (string key in reference.Keys)
            {
                Assert.True(
                    catalog!.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value),
                    $"Eksik veya boş çeviri anahtarı: [{lang.Code}] -> {key}");
            }
        }
    }

    [Theory]
    [InlineData("de", "Aktualisieren")]
    [InlineData("fr", "Actualiser")]
    [InlineData("es", "Actualizar")]
    [InlineData("it", "Aggiorna")]
    [InlineData("en", "Refresh")]
    [InlineData("tr", "Yenile")]
    public void SetLanguage_IlgiliDilinCevirisiniGetirmeli(string code, string expectedRefreshText)
    {
        var loc = LocalizationService.Instance;
        loc.SetLanguage(code);
        Assert.Equal(code, loc.CurrentLanguage);
        Assert.Equal(expectedRefreshText, loc["HeaderRefresh"]);
    }

    [Theory]
    [InlineData("de-DE", "de")]
    [InlineData("no", "nb")]
    [InlineData("uk-UA", "uk")]
    [InlineData("auto", "en")]
    [InlineData("", "en")]
    public void ResolveLanguageCode_BolgeselKodlariNormallestirmeli(string input, string expected)
    {
        string resolved = LocalizationService.Instance.ResolveLanguageCode(input);
        Assert.Equal(expected, resolved);
    }

    [Fact]
    public void VarsayilanDil_IngilizceOlmaliVeKullanimKilavuzuSeciliDildeGelmelidir()
    {
        Assert.Equal("en", new KrioPC.Core.Models.KrioSettings().LanguageCode);

        var loc = LocalizationService.Instance;
        loc.SetLanguage("en");
        Assert.Equal("Visual User Guide", loc["SettingsTabGuide"]);
        Assert.Equal("Update Available", loc["HeaderUpdateAvailable"]);

        loc.SetLanguage("tr");
        Assert.Equal("Görselli Kullanım Kılavuzu", loc["SettingsTabGuide"]);
        Assert.Equal("Güncelleme Mevcut", loc["HeaderUpdateAvailable"]);

        loc.SetLanguage("de");
        Assert.Equal("Visuelles Handbuch", loc["SettingsTabGuide"]);
    }
}
