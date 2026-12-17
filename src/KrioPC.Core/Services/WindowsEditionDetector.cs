using Microsoft.Win32;

namespace KrioPC.Core.Services;

public enum ProtectionEngineType
{
    Uwf,
    SmartShield
}

public sealed record WindowsEditionInfo(
    string ProductName,
    string EditionId,
    bool SupportsUwf,
    ProtectionEngineType RecommendedEngine);

/// <summary>
/// Windows 10 ve 11 sürümünü algılayarak UWF desteğini belirler.
/// </summary>
public static class WindowsEditionDetector
{
    private static readonly string[] UwfSupportedKeywords =
    [
        "Education",
        "Enterprise",
        "IoT",
        "LTSC",
        "LTSB"
    ];

    public static WindowsEditionInfo DetectCurrent()
    {
        string productName = Environment.OSVersion.VersionString;
        string editionId = string.Empty;

        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is not null)
            {
                string? regProduct = key.GetValue("ProductName")?.ToString();
                string? regEdition = key.GetValue("EditionID")?.ToString();
                string? build = key.GetValue("CurrentBuildNumber")?.ToString();

                if (!string.IsNullOrWhiteSpace(regProduct))
                {
                    if (int.TryParse(build, out int buildNum) && buildNum >= 22000)
                        regProduct = regProduct.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase);
                    productName = regProduct;
                }

                if (!string.IsNullOrWhiteSpace(regEdition))
                    editionId = regEdition;
            }
        }
        catch
        {
            // Kayıt defteri okunamazsa varsayılan değerle devam et
        }

        return Evaluate(productName, editionId);
    }

    public static WindowsEditionInfo Evaluate(string productName, string editionId)
    {
        // Windows 10/11 "Pro Education", Pro tabanlı olduğu için Microsoft tarafından UWF engellidir (0x80070005).
        bool isProEducation =
            productName.Contains("Pro Education", StringComparison.OrdinalIgnoreCase) ||
            editionId.Equals("ProEducation", StringComparison.OrdinalIgnoreCase);

        bool supportsUwf = !isProEducation && UwfSupportedKeywords.Any(keyword =>
            productName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
            editionId.Contains(keyword, StringComparison.OrdinalIgnoreCase));

        ProtectionEngineType recommended = supportsUwf
            ? ProtectionEngineType.Uwf
            : ProtectionEngineType.SmartShield;

        return new WindowsEditionInfo(productName, editionId, supportsUwf, recommended);
    }
}
