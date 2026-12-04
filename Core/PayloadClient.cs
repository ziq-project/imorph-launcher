using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace iMorphUpdater;

public sealed record PayloadFile(string Path, string Sha256, long Size);

public sealed record Payload(string Repo, string Version, List<PayloadFile> Files)
{
    public string DllSha256 => Files.First(f => f.Path.Equals("iMorph.dll", StringComparison.OrdinalIgnoreCase)).Sha256;
    public long TotalSize => Files.Sum(f => f.Size);
}

public sealed class PayloadException : Exception
{
    public PayloadException(string message) : base(message) { }
}

/// <summary>
/// Update-Quelle: Ordner "payload" im öffentlichen GitHub-Repo (Branch main).
///   payload/manifest.json   -> { "version": "...", "files": [ { "path", "sha256", "size" } ] }
///   payload/iMorph.dll, payload/iMorph/...  -> die Dateien selbst
/// Jede Datei wird nach dem Download gegen die SHA-256 aus dem Manifest geprüft. Keine Zugangsdaten.
/// </summary>
public static class PayloadClient
{
    private const string Branch = "main";
    private const string Dir = "payload";
    private const long MaxFile = 50L * 1024 * 1024;
    private const long MaxTotal = 100L * 1024 * 1024;
    private const int MaxFiles = 50;

    private static readonly Regex RepoRx = new(@"^[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}$");
    private static readonly Regex VersionRx = new(@"^\d+(\.\d+){1,6}$");
    private static readonly Regex HexRx = new("^[0-9a-f]{64}$");
    private static readonly Regex PathRx = new(@"^[A-Za-z0-9_.\- ]+(/[A-Za-z0-9_.\- ]+)*$");

    public static bool IsValidRepo(string repo) => RepoRx.IsMatch((repo ?? "").Trim());

    private static string Base(string repo) => $"https://raw.githubusercontent.com/{repo}/{Branch}/{Dir}/";

    private static HttpClient NewHttp()
    {
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("iMorphLauncher/1.0");
        h.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        return h;
    }

    private static Uri FileUri(string repo, string relPath) =>
        new(Base(repo) + string.Join("/", relPath.Split('/').Select(Uri.EscapeDataString)));

    // ------------------------------------------------------------ Manifest

    public static async Task<Payload> GetManifestAsync(string repo, CancellationToken ct)
    {
        repo = (repo ?? "").Trim();
        if (!IsValidRepo(repo)) throw new PayloadException("Ungültiges Repo. Erwartet: benutzer/repo");

        using var http = NewHttp();
        using var resp = await http.GetAsync(FileUri(repo, "manifest.json"), ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new PayloadException("Noch keine iMorph-Dateien im Repo gefunden (payload/manifest.json fehlt oder Repo ist nicht öffentlich).");
        if ((int)resp.StatusCode == 429)
            throw new PayloadException("GitHub-Abfragelimit erreicht. Später erneut versuchen.");
        resp.EnsureSuccessStatusCode();
        if ((resp.Content.Headers.ContentLength ?? 0) > 1_000_000)
            throw new PayloadException("Manifest ist unplausibel groß.");

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        var version = root.GetProperty("version").GetString() ?? "";
        if (!VersionRx.IsMatch(version)) throw new PayloadException("Manifest: ungültige Versionsnummer.");

        var files = new List<PayloadFile>();
        long total = 0;
        foreach (var f in root.GetProperty("files").EnumerateArray())
        {
            var path = f.GetProperty("path").GetString() ?? "";
            var sha = (f.GetProperty("sha256").GetString() ?? "").ToLowerInvariant();
            var size = f.GetProperty("size").GetInt64();

            if (!PathRx.IsMatch(path) || path.Split('/').Any(p => p == "." || p == ".."))
                throw new PayloadException("Manifest: unzulässiger Dateipfad: " + path);
            if (!HexRx.IsMatch(sha)) throw new PayloadException("Manifest: ungültige SHA-256 für " + path);
            if (size <= 0 || size > MaxFile) throw new PayloadException("Manifest: unplausible Größe für " + path);
            total += size;
            files.Add(new PayloadFile(path, sha, size));
        }
        if (files.Count == 0 || files.Count > MaxFiles) throw new PayloadException("Manifest: unplausible Dateianzahl.");
        if (total > MaxTotal) throw new PayloadException("Manifest: Gesamtgröße über 100 MB.");
        if (!files.Any(f => f.Path.Equals("iMorph.dll", StringComparison.OrdinalIgnoreCase)))
            throw new PayloadException("Manifest enthält keine iMorph.dll.");
        if (files.Select(f => f.Path.ToLowerInvariant()).Distinct().Count() != files.Count)
            throw new PayloadException("Manifest: doppelte Dateipfade.");

        return new Payload(repo, version, files);
    }

    // ------------------------------------------------------------ Download in Zwischenordner

    /// <summary>Lädt alle Dateien in einen neuen Zwischenordner und prüft jede gegen ihre SHA-256. Gibt den Ordner zurück.</summary>
    public static async Task<string> DownloadAsync(Payload p, IProgress<(long Done, long Total)> progress, CancellationToken ct)
    {
        var stage = Path.Combine(AppPaths.StagingDir, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var stageFull = System.IO.Path.GetFullPath(stage).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;

        try
        {
            using var http = NewHttp();
            long overall = 0;
            foreach (var f in p.Files)
            {
                var dest = System.IO.Path.GetFullPath(System.IO.Path.Combine(stageFull, f.Path.Replace('/', System.IO.Path.DirectorySeparatorChar)));
                if (!dest.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase))
                    throw new PayloadException("Unsicherer Zielpfad: " + f.Path);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest)!);

                using var resp = await http.GetAsync(FileUri(p.Repo, f.Path), HttpCompletionOption.ResponseHeadersRead, ct);
                resp.EnsureSuccessStatusCode();

                using var sha = SHA256.Create();
                long done = 0;
                await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                await using (var dst = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buf = new byte[81920];
                    int n;
                    while ((n = await src.ReadAsync(buf, ct)) > 0)
                    {
                        done += n;
                        if (done > f.Size) throw new PayloadException($"{f.Path}: Datei ist größer als im Manifest angegeben.");
                        sha.TransformBlock(buf, 0, n, null, 0);
                        await dst.WriteAsync(buf.AsMemory(0, n), ct);
                        progress.Report((overall + done, p.TotalSize));
                    }
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                overall += done;

                var actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
                if (done != f.Size || !actual.Equals(f.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new PayloadException($"{f.Path}: Prüfsumme stimmt nicht mit dem Manifest überein. " +
                        "Möglicherweise wird das Update gerade veröffentlicht – bitte in einigen Minuten erneut versuchen. Es wurde nichts installiert.");
            }
            return stage;
        }
        catch
        {
            try { Directory.Delete(stage, true); } catch { }
            throw;
        }
    }
}
