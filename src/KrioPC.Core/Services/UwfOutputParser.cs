using System.Text.RegularExpressions;
using KrioPC.Core.Models;

namespace KrioPC.Core.Services;

/// <summary>
/// uwfmgr.exe komut çıktılarını ayrıştırır (İngilizce ve Türkçe Windows uyumlu).
/// </summary>
public static partial class UwfOutputParser
{
    [GeneratedRegex(@"([A-Za-z]:)")]
    private static partial Regex ExtractDriveRegex();

    [GeneratedRegex(@"(\d+)")]
    private static partial Regex NumberRegex();

    public static void ParseConfig(string output, ProtectionOverview overview)
    {
        if (string.IsNullOrWhiteSpace(output))
            return;

        bool inNextSession = false;
        DriveProtectionInfo? activeDrive = null;

        string[] lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();

            if (line.Contains("Next Session Settings", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Sonraki Oturum", StringComparison.OrdinalIgnoreCase))
            {
                inNextSession = true;
                activeDrive = null;
                continue;
            }

            if (line.Contains("Current Session Settings", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Geçerli Oturum", StringComparison.OrdinalIgnoreCase))
            {
                inNextSession = false;
                activeDrive = null;
                continue;
            }

            if (line.StartsWith("Filter state:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("Filtre durumu:", StringComparison.OrdinalIgnoreCase))
            {
                bool isOn = line.Contains("ON", StringComparison.OrdinalIgnoreCase) ||
                            line.Contains("AÇIK", StringComparison.OrdinalIgnoreCase);
                if (inNextSession)
                    overview.IsFilterEnabledNextBoot = isOn;
                else
                    overview.IsFilterEnabledCurrent = isOn;
                continue;
            }

            if (!inNextSession || overview.Overlay.MaxSizeMb == 1024)
            {
                if (line.StartsWith("Type:", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Tür:", StringComparison.OrdinalIgnoreCase))
                {
                    if (line.Contains("DISK", StringComparison.OrdinalIgnoreCase))
                        overview.Overlay.OverlayType = "Disk";
                    else if (line.Contains("RAM", StringComparison.OrdinalIgnoreCase))
                        overview.Overlay.OverlayType = "RAM";
                }
                else if (line.StartsWith("Maximum size:", StringComparison.OrdinalIgnoreCase) ||
                         line.StartsWith("En fazla boyut:", StringComparison.OrdinalIgnoreCase))
                {
                    int val = ExtractFirstInt(line);
                    if (val > 0) overview.Overlay.MaxSizeMb = val;
                }
                else if (line.StartsWith("Warning threshold:", StringComparison.OrdinalIgnoreCase))
                {
                    int val = ExtractFirstInt(line);
                    if (val > 0) overview.Overlay.WarningThresholdMb = val;
                }
                else if (line.StartsWith("Critical threshold:", StringComparison.OrdinalIgnoreCase))
                {
                    int val = ExtractFirstInt(line);
                    if (val > 0) overview.Overlay.CriticalThresholdMb = val;
                }
            }

            if (activeDrive is not null &&
                (line.StartsWith("Volume state:", StringComparison.OrdinalIgnoreCase) ||
                 line.StartsWith("Birim durumu:", StringComparison.OrdinalIgnoreCase)))
            {
                bool isProtected = (line.Contains("Protected", StringComparison.OrdinalIgnoreCase) &&
                                    !line.Contains("Unprotected", StringComparison.OrdinalIgnoreCase)) ||
                                   line.Contains("Korumalı", StringComparison.OrdinalIgnoreCase);

                if (inNextSession)
                    activeDrive.IsProtectedNextBoot = isProtected;
                else
                    activeDrive.IsProtectedCurrent = isProtected;
                continue;
            }

            if ((line.StartsWith("Volume ", StringComparison.OrdinalIgnoreCase) &&
                 !line.StartsWith("Volume ID:", StringComparison.OrdinalIgnoreCase) &&
                 !line.StartsWith("Volume state:", StringComparison.OrdinalIgnoreCase)) ||
                (line.StartsWith("Birim ", StringComparison.OrdinalIgnoreCase) &&
                 !line.StartsWith("Birim kimliği:", StringComparison.OrdinalIgnoreCase) &&
                 !line.StartsWith("Birim durumu:", StringComparison.OrdinalIgnoreCase)))
            {
                Match match = ExtractDriveRegex().Match(line);
                if (match.Success)
                {
                    string letter = match.Groups[1].Value.ToUpperInvariant();
                    activeDrive = overview.Drives.FirstOrDefault(d =>
                        d.DriveLetter.Equals(letter, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    activeDrive = null;
                }
            }
        }
    }

    public static void ParseExclusions(string driveLetter, string output, List<ExclusionItem> target)
    {
        if (string.IsNullOrWhiteSpace(output))
            return;

        bool capture = false;
        string[] lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Contains("Current Session", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Next Session", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Geçerli Oturum", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Sonraki Oturum", StringComparison.OrdinalIgnoreCase))
            {
                capture = true;
                continue;
            }

            if (capture && line.StartsWith('\\'))
            {
                if (!target.Any(x =>
                        x.Volume.Equals(driveLetter, StringComparison.OrdinalIgnoreCase) &&
                        x.Path.Equals(line, StringComparison.OrdinalIgnoreCase)))
                {
                    target.Add(new ExclusionItem { Volume = driveLetter, Path = line });
                }
            }
        }
    }

    public static int ExtractFirstInt(string text)
    {
        Match match = NumberRegex().Match(text);
        return match.Success && int.TryParse(match.Groups[1].Value, out int value) ? value : 0;
    }
}
