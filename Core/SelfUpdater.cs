using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace iMorphUpdater;

public sealed record LauncherRelease(string Tag, string Version, Uri Url, long Size, string Sha256);

/// <summary>
/// Selbstaktualisierung des Launchers über GitHub-Releases mit Tag "launcher-vX.Y.Z" und dem Asset
/// "iMorph-Launcher.exe". Die EXE wird nur ausgetauscht, wenn ihre SHA-256 mit dem von GitHub
/// gelieferten Wert des Assets übereinstimmt. Eine laufende EXE lässt sich umbenennen, nicht überschreiben:
/// alt -> .old, neu -> Originalname, neue Instanz starten, die alte beendet sich, die neue löscht .old.
/// </summary>
public static class SelfUpdater
{
    public const string AssetName = "iMorph-Launcher.exe";
    private const long MaxBytes = 250L * 1024 * 1024;

    private static readonly Regex TagRx = new(@"^launcher-v(\d+(?:\.\d+){1,3})$");
    private static readonly Regex HexRx = new("^[0-9a-f]{64}$");
    private static readonly string[] Hosts =
    {
        "github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com",
    };

    public static string CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";
        }
    }

    public static bool StartedAfterUpdate =>
        Environment.GetCommandLineArgs().Any(a => a.Equals("--after-update", StringComparison.OrdinalIgnoreCase));

    private static HttpClient NewHttp()
    {
        var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("iMorphLauncher/" + CurrentVersion);
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        h.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return h;
    }

    /// <summary>Löscht die vom letzten Update übrig gebliebene alte EXE (wartet kurz, bis sie freigegeben ist).</summary>
    public static void CleanupOld()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe == null) return;
            var old = exe + ".old";
            for (int i = 0; i < 20 && File.Exists(old); i++)
            {
                try { File.Delete(old); }
                catch { Thread.Sleep(500); }
            }
            var dir = Path.Combine(AppPaths.Root, "selfupdate");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch { /* unkritisch */ }
    }

    // ------------------------------------------------------------ neueste Launcher-Version

    public static async Task<LauncherRelease?> GetLatestAsync(string repo, CancellationToken ct)
    {
        if (!PayloadClient.IsValidRepo(repo)) return null;

        using var http = NewHttp();
        using var resp = await http.GetAsync($"https://api.github.com/repos/{repo}/releases?per_page=30", ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"GitHub antwortete mit HTTP {(int)resp.StatusCode}.");

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        LauncherRelease? best = null;

        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var dr) && dr.ValueKind == JsonValueKind.True) continue;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            var m = TagRx.Match(tag);
            if (!m.Success) continue;
            var version = m.Groups[1].Value;

            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                if (!string.Equals(a.GetProperty("name").GetString(), AssetName, StringComparison.Ordinal)) continue;

                string? sha = null;
                if (a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String)
                {
                    var d = dg.GetString()!;
                    if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = d.Substring(7).ToLowerInvariant();
                }
                if (sha == null || !HexRx.IsMatch(sha)) { Log.Info($"Launcher-Release {tag}: keine SHA-256 von GitHub – wird nicht verwendet."); continue; }

                long size = a.GetProperty("size").GetInt64();
                if (size <= 0 || size > MaxBytes) continue;

                var url = new Uri(a.GetProperty("browser_download_url").GetString()!);
                if (url.Scheme != Uri.UriSchemeHttps || !url.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                    !url.AbsolutePath.StartsWith($"/{repo}/releases/download/", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (best == null || VersionTools.Compare(version, best.Version) > 0)
                    best = new LauncherRelease(tag, version, url, size, sha);
            }
        }
        return best;
    }

    // ------------------------------------------------------------ Download + Prüfung

    public static async Task<string> DownloadAsync(LauncherRelease rel, IProgress<(long Done, long Total)> progress, CancellationToken ct)
    {
        var dir = Path.Combine(AppPaths.Root, "selfupdate");
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, "iMorph-Launcher.new.exe");
        if (File.Exists(dest)) File.Delete(dest);

        using var http = NewHttp();
        var current = rel.Url;
        for (int hop = 0; hop < 5; hop++)
        {
            if (current.Scheme != Uri.UriSchemeHttps || !Hosts.Contains(current.Host, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Weiterleitung auf nicht erlaubten Host: " + current.Host);

            using var resp = await http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)resp.StatusCode is >= 300 and < 400)
            {
                var loc = resp.Headers.Location ?? throw new InvalidOperationException("Weiterleitung ohne Ziel.");
                current = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
                continue;
            }
            resp.EnsureSuccessStatusCode();

            try
            {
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
                        if (done > rel.Size) throw new InvalidDataException("Datei ist größer als erwartet.");
                        sha.TransformBlock(buf, 0, n, null, 0);
                        await dst.WriteAsync(buf.AsMemory(0, n), ct);
                        progress.Report((done, rel.Size));
                    }
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                var actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();

                if (done != rel.Size) throw new InvalidDataException("Download unvollständig.");
                if (!actual.Equals(rel.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 der neuen Launcher-Version stimmt nicht überein – verworfen.");

                using (var chk = File.OpenRead(dest))
                {
                    var magic = new byte[2];
                    if (chk.Read(magic, 0, 2) != 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z')
                        throw new InvalidDataException("Die heruntergeladene Datei ist keine Windows-Programmdatei.");
                }
                return dest;
            }
            catch
            {
                try { File.Delete(dest); } catch { }
                throw;
            }
        }
        throw new InvalidOperationException("Zu viele Weiterleitungen.");
    }

    // ------------------------------------------------------------ Austausch + Neustart

    /// <summary>Tauscht die laufende EXE gegen die geprüfte neue aus und startet sie. Bei Fehlern wird zurückgerollt.</summary>
    public static void SwapAndRestart(string newExe)
    {
        var cur = Environment.ProcessPath ?? throw new InvalidOperationException("Pfad der Programmdatei unbekannt.");
        var old = cur + ".old";

        try { if (File.Exists(old)) File.Delete(old); } catch { }
        File.Move(cur, old, true);               // laufende EXE umbenennen ist erlaubt
        try
        {
            File.Move(newExe, cur);
        }
        catch
        {
            try { if (File.Exists(cur)) File.Delete(cur); } catch { }
            try { File.Move(old, cur); } catch { }
            throw;
        }

        try
        {
            Process.Start(new ProcessStartInfo(cur, "--after-update")
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(cur)!,
            });
        }
        catch
        {
            try { File.Delete(cur); } catch { }
            try { File.Move(old, cur); } catch { }
            throw;
        }
    }
}
