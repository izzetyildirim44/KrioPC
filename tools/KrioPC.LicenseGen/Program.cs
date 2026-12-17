using KrioPC.Core.Licensing;

namespace KrioPC.LicenseGen;

/// <summary>
/// Yalnızca yazılım sahibi tarafından çevrimdışı kullanılan ECDSA P-256 lisans anahtarı üreticisi.
/// Gizli anahtar (private-keys/kriopc-license-private.pem) olmadan lisans üretilemez.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help", StringComparer.OrdinalIgnoreCase))
        {
            PrintUsage();
            return 0;
        }

        string licensedTo = GetArg(args, "--to") ?? string.Empty;
        string hwid = GetArg(args, "--hwid") ?? "*";
        string keyPath = GetArg(args, "--key") ?? Path.Combine(Directory.GetCurrentDirectory(), "private-keys", "kriopc-license-private.pem");
        int? days = int.TryParse(GetArg(args, "--days"), out int d) && d > 0 ? d : null;
        int seats = int.TryParse(GetArg(args, "--seats"), out int s) && s > 0 ? s : 1;

        if (string.IsNullOrWhiteSpace(licensedTo))
        {
            Console.Error.WriteLine("Hata: --to parametresi (lisans sahibi / okul adı) zorunludur.");
            return 1;
        }

        if (!File.Exists(keyPath))
        {
            Console.Error.WriteLine($"Hata: Gizli imzalama anahtarı bulunamadı: {keyPath}");
            return 1;
        }

        string privatePem = File.ReadAllText(keyPath);
        var payload = new LicensePayload
        {
            LicenseId = $"LIC-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
            LicensedTo = licensedTo.Trim(),
            HardwareId = hwid.Trim().ToUpperInvariant(),
            IssuedUtc = DateTime.UtcNow,
            ExpiresUtc = days.HasValue ? DateTime.UtcNow.AddDays(days.Value) : null,
            MaxSeats = seats
        };

        string licenseKey = LicenseService.SignLicense(payload, privatePem);

        Console.WriteLine("============================================================");
        Console.WriteLine("  KrioPC ECDSA P-256 İmzalı Lisans Anahtarı Üretildi");
        Console.WriteLine("============================================================");
        Console.WriteLine($"Lisans No     : {payload.LicenseId}");
        Console.WriteLine($"Lisans Sahibi : {payload.LicensedTo}");
        Console.WriteLine($"Donanım (HWID): {payload.HardwareId}");
        Console.WriteLine($"Koltuk Sayısı : {payload.MaxSeats}");
        Console.WriteLine($"Geçerlilik    : {(payload.ExpiresUtc.HasValue ? payload.ExpiresUtc.Value.ToString("dd.MM.yyyy") : "Süresiz")}");
        Console.WriteLine();
        Console.WriteLine("LİSANS ANAHTARI:");
        Console.WriteLine(licenseKey);
        Console.WriteLine("============================================================");
        return 0;
    }

    private static string? GetArg(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("KrioPC Çevrimdışı Lisans Anahtarı Üretici (v0.6)");
        Console.WriteLine("Kullanım:");
        Console.WriteLine("  KrioPC.LicenseGen --to \"Okul Adı\" [--hwid \"XXXX-XXXX-XXXX-XXXX\" | \"*\"] [--days 365] [--seats 30] [--key \"yol.pem\"]");
    }
}
