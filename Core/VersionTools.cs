using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace iMorphUpdater;

/// <summary>
/// Die iMorph-Binaries enthalten keine brauchbare Versionsinfo (FileVersion = 1.0.0.0).
/// Die echte Version steht nur im ZIP-Dateinamen, z. B. "iMorph-1.5.3431.60.1.71037.zip".
/// Der Updater erkennt die installierte Version deshalb über den SHA-256 der iMorph.dll:
/// bekannte Hashes (unten) + der beim letzten Update selbst gespeicherte Wert.
/// </summary>
public static class VersionTools
{
    private static readonly Regex ZipName = new(@"iMorph[-_ ]?v?(\d+(?:\.\d+){1,6})\.zip$", RegexOptions.IgnoreCase);

    /// <summary>SHA-256 der iMorph.dll -> Version. Wurde aus dem bereitgestellten Paket berechnet.</summary>
    public static readonly Dictionary<string, string> KnownDllHashes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0d8af2210235f925bddb03145412ddcd73ac8177844da729b74a354f176280cb"] = "1.5.3431.60.1.71037",
        ["45dc05a146422babf06af94f3d12e3a1b0ec51de4fb5f47e9ce61327524e6631"] = "1.5.3451.60.1.71139",
        ["d297b279933a882a84aae50b7c6d1ca8a8f4c1ea7b0d5dad8be995d061a10df7"] = "1.5.3521.60.1.71139",
        ["027c9f61741c78e4fba8d8178a3a238928822164db148a04f791a7453278333c"] = "1.5.3531.60.1.71309",
        ["e82ea773a6086123588ae03a56a3b1556119a635bc93f4766d818d5606d1e91f"] = "1.5.3541.60.1.71346",
        ["41c1291c4596368faf6e2ffd5d7a63852f05041f5b4a4eb239759dd260b59067"] = "1.5.3771.60.1.71427",
        ["d60350909acf2315823e6fabc2baf4c249290991722dbf074e1131a32b136d2b"] = "1.5.3811.60.1.71542",
        ["9bb640b92198ac8e0987376dda0779495a4a10fbebaab8fea0749a1520f24e33"] = "1.5.3881.60.1.71542",
        ["1e493f7ab9d68081adfe256d367953413f6fdcafe7105dd3ab191f5353be41e0"] = "1.5.3941.60.1.71619",
        ["91874b60f5ee0f99e402dac82587e38e82a44c20e9485bb34957561abca9b9e6"] = "1.5.3951.60.1.71619",
    };

    public static string? FromFileName(string path)
    {
        var m = ZipName.Match(Path.GetFileName(path));
        return m.Success ? m.Groups[1].Value : null;
    }

    public static int Compare(string a, string b)
    {
        var pa = a.Split('.').Select(x => long.TryParse(x, out var v) ? v : 0).ToArray();
        var pb = b.Split('.').Select(x => long.TryParse(x, out var v) ? v : 0).ToArray();
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            long x = i < pa.Length ? pa[i] : 0, y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }

    public static string Sha256File(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>Liefert (Version, Hash). Version ist leer, wenn sie nicht sicher bekannt ist; Hash leer, wenn keine DLL vorhanden ist.</summary>
    public static (string Version, string Hash) DetectInstalled(Settings s)
    {
        if (string.IsNullOrWhiteSpace(s.InstallDir)) return ("", "");
        var dll = Path.Combine(s.InstallDir, "iMorph.dll");
        if (!File.Exists(dll)) return ("", "");
        string hash;
        try { hash = Sha256File(dll); }
        catch (Exception ex) { Log.Error("iMorph.dll not readable", ex); return ("", ""); }

        if (KnownDllHashes.TryGetValue(hash, out var known)) return (known, hash);
        if (!string.IsNullOrEmpty(s.InstalledVersion) &&
            s.InstalledDllSha256.Equals(hash, StringComparison.OrdinalIgnoreCase))
            return (s.InstalledVersion, hash);
        return ("", hash);
    }
}
