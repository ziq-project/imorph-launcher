using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace iMorphUpdater;

public sealed record GhRelease(string Repo, string Tag, string Version, string AssetName, Uri AssetUrl, long Size, string? Sha256);

public sealed class GitHubException : Exception
{
    public GitHubException(string message) : base(message) { }
}

/// <summary>
/// Update-Quelle: das jeweils neueste Release eines öffentlichen GitHub-Repos (owner/repo).
/// Keine Zugangsdaten. Die Prüfsumme kommt vom Release selbst (GitHub-"digest" des Assets
/// oder eine Datei SHA256SUMS / &lt;asset&gt;.sha256) und wird nach dem Download erzwungen.
/// </summary>
public static class GitHubClient
{
    private const long MaxBytes = 100L * 1024 * 1024;

    private static readonly Regex RepoRx = new(@"^[A-Za-z0-9_.-]{1,100}/[A-Za-z0-9_.-]{1,100}$");
    private static readonly Regex HexRx = new("^[0-9a-f]{64}$");

    private static readonly string[] DownloadHosts =
    {
        "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
    };

    public static bool IsValidRepo(string repo) => RepoRx.IsMatch((repo ?? "").Trim());

    private static HttpClient NewHttp(bool follow = true)
    {
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = follow }) { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("iMorphLauncher/1.0");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        h.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return h;
    }

    // ------------------------------------------------------------ neuestes Release

    public static async Task<GhRelease> GetLatestAsync(string repo, CancellationToken ct)
    {
        repo = (repo ?? "").Trim();
        if (!IsValidRepo(repo)) throw new GitHubException("Ungültiges Repo. Erwartet: benutzer/repo");

        using var http = NewHttp();
        using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/releases/latest", ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new GitHubException("Kein Release gefunden. Repo falsch geschrieben, nicht öffentlich oder noch kein Release veröffentlicht.");
        if ((int)resp.StatusCode is 403 or 429)
            throw new GitHubException("GitHub-Abfragelimit erreicht (ohne Anmeldung ca. 60 Abfragen/Stunde). Später erneut versuchen.");
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";

        JsonElement? zip = null;
        string? sumsUrl = null;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && zip == null) zip = a.Clone();
            if (name.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                sumsUrl = a.GetProperty("browser_download_url").GetString();
        }
        if (zip == null) throw new GitHubException($"Das Release {tag} enthält keine ZIP-Datei.");

        var asset = zip.Value;
        var assetName = asset.GetProperty("name").GetString()!;
        var url = new Uri(asset.GetProperty("browser_download_url").GetString()!);
        long size = asset.GetProperty("size").GetInt64();

        var expectedPrefix = $"/{repo}/releases/download/";
        if (url.Scheme != Uri.UriSchemeHttps || !url.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            !url.AbsolutePath.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
            throw new GitHubException("Unerwartete Download-Adresse im Release – Abbruch.");

        string? sha = null;
        if (asset.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String)
        {
            var d = dg.GetString()!;
            if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                sha = d.Substring(7).ToLowerInvariant();
        }
        if (sha == null)
            sha = await TrySumsAsync(http, repo, sumsUrl, assetName, ct);
        if (sha != null && !HexRx.IsMatch(sha)) sha = null;

        var version = VersionTools.FromFileName(assetName) ?? Regex.Match(tag, @"\d+(\.\d+)+").Value;
        return new GhRelease(repo, tag, version, assetName, url, size, sha);
    }

    private static async Task<string?> TrySumsAsync(HttpClient http, string repo, string? sumsUrl, string assetName, CancellationToken ct)
    {
        try
        {
            if (sumsUrl == null) return null;
            var u = new Uri(sumsUrl);
            if (u.Host != "github.com" || !u.AbsolutePath.StartsWith($"/{repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) return null;
            var text = await http.GetStringAsync(u, ct);
            foreach (var line in text.Split('\n'))
            {
                var m = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
                if (m.Success && m.Groups[2].Value.Trim().Equals(assetName, StringComparison.OrdinalIgnoreCase))
                    return m.Groups[1].Value.ToLowerInvariant();
            }
        }
        catch (Exception ex) { Log.Error("SHA256SUMS nicht lesbar", ex); }
        return null;
    }

    // ------------------------------------------------------------ Download

    public static async Task<string> DownloadAsync(GhRelease rel, string destDir,
        IProgress<(long Done, long Total)> progress, CancellationToken ct)
    {
        if (rel.Size <= 0 || rel.Size > MaxBytes)
            throw new GitHubException("Dateigröße unplausibel oder über 100 MB – Abbruch.");

        Directory.CreateDirectory(destDir);
        using var http = NewHttp(follow: false);
        http.Timeout = TimeSpan.FromMinutes(10);

        var current = rel.AssetUrl;
        for (int hop = 0; hop < 5; hop++)
        {
            if (current.Scheme != Uri.UriSchemeHttps || !DownloadHosts.Contains(current.Host, StringComparer.OrdinalIgnoreCase))
                throw new GitHubException("Weiterleitung auf nicht erlaubten Host: " + current.Host);

            using var resp = await http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)resp.StatusCode is >= 300 and < 400)
            {
                var loc = resp.Headers.Location ?? throw new GitHubException("Weiterleitung ohne Ziel.");
                current = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
                continue;
            }
            resp.EnsureSuccessStatusCode();

            var final = Path.Combine(destDir, SafeName(rel.AssetName));
            var part = Path.Combine(destDir, Guid.NewGuid().ToString("N") + ".part");
            try
            {
                using var sha = SHA256.Create();
                long done = 0;
                await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                await using (var dst = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buf = new byte[81920];
                    int n;
                    while ((n = await src.ReadAsync(buf, ct)) > 0)
                    {
                        done += n;
                        if (done > MaxBytes) throw new GitHubException("Download überschreitet 100 MB – Abbruch.");
                        sha.TransformBlock(buf, 0, n, null, 0);
                        await dst.WriteAsync(buf.AsMemory(0, n), ct);
                        progress.Report((done, rel.Size));
                    }
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                var actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();

                if (done != rel.Size)
                    throw new GitHubException($"Download unvollständig ({done} von {rel.Size} Bytes).");
                if (rel.Sha256 != null && !rel.Sha256.Equals(actual, StringComparison.OrdinalIgnoreCase))
                    throw new GitHubException($"SHA-256 stimmt NICHT mit dem Release überein!\nErwartet: {rel.Sha256}\nBerechnet: {actual}\nDie Datei wird verworfen.");

                using (var chk = File.OpenRead(part))
                {
                    var magic = new byte[2];
                    if (chk.Read(magic, 0, 2) != 2 || magic[0] != (byte)'P' || magic[1] != (byte)'K')
                        throw new GitHubException("Die heruntergeladene Datei ist kein ZIP.");
                }

                File.Move(part, final, true);
                return final;
            }
            catch
            {
                try { File.Delete(part); } catch { }
                throw;
            }
        }
        throw new GitHubException("Zu viele Weiterleitungen.");
    }

    private static string SafeName(string name)
    {
        name = Path.GetFileName(name);
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(name)) name = "iMorph-download.zip";
        return name;
    }
}
