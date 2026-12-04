using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace iMorphUpdater;

public sealed class ManifestEntry
{
    public string Target { get; set; } = "";
    public bool Existed { get; set; }
    public string? BackupFile { get; set; }
}

public sealed class Manifest
{
    public string Version { get; set; } = "";
    public string NewVersion { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public List<ManifestEntry> Entries { get; set; } = new();
}

public sealed record BackupInfo(string Dir, Manifest Manifest)
{
    public override string ToString() =>
        $"{Manifest.Created:yyyy-MM-dd HH:mm}  –  Version {(Manifest.Version == "" ? "unbekannt" : Manifest.Version)}  (vor Update auf {(Manifest.NewVersion == "" ? "unbekannt" : Manifest.NewVersion)})";
}

public static class Installer
{
    private const long MaxTotal = 200L * 1024 * 1024;
    private const int MaxEntries = 500;
    private const int KeepBackups = 10;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>SHA-256 der iMorph.dll im ZIP, ohne zu entpacken. Null, wenn nicht vorhanden.</summary>
    public static string? PeekDllHash(string zipPath)
    {
        try
        {
            using var z = ZipFile.OpenRead(zipPath);
            var e = z.Entries.FirstOrDefault(x => x.FullName.Equals("iMorph.dll", StringComparison.OrdinalIgnoreCase));
            if (e == null) return null;
            using var st = e.Open();
            return Convert.ToHexString(SHA256.HashData(st)).ToLowerInvariant();
        }
        catch { return null; }
    }

    public static void EnsureNotRunning(string installDir)
    {
        foreach (var p in Process.GetProcessesByName("RuniMorph"))
        {
            p.Dispose();
            throw new InvalidOperationException("Der Injector (RuniMorph.exe) läuft noch. Bitte zuerst beenden.");
        }
        foreach (var name in new[] { "iMorph.dll", "RuniMorph.exe" })
        {
            var path = Path.Combine(installDir, name);
            if (!File.Exists(path)) continue;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                throw new InvalidOperationException(name + " ist gesperrt – läuft WoW noch mit iMorph? Bitte WoW und den Injector beenden.");
            }
            catch (UnauthorizedAccessException)
            {
                throw new InvalidOperationException("Keine Schreibrechte auf " + name + ". Ordner liegt evtl. in 'Programme' – Updater als Administrator starten oder iMorph in einen normalen Ordner verschieben.");
            }
        }
    }

    // ---------------------------------------------------------------- Installation

    public static void Install(string zipPath, string version, Settings s,
        Action<string, int> report, Func<string, bool> confirm)
    {
        var inst = Path.GetFullPath(s.InstallDir);
        Directory.CreateDirectory(inst);

        report("Prüfe laufende Prozesse …", 5);
        EnsureNotRunning(inst);

        report("Entpacke ZIP in sicheren Zwischenordner …", 15);
        var stage = Extract(zipPath);
        try
        {
            var newDll = Path.Combine(stage, "iMorph.dll");
            var newExe = Path.Combine(stage, "RuniMorph.exe");
            if (!File.Exists(newDll) || !File.Exists(newExe))
                throw new InvalidDataException("Das ZIP enthält nicht iMorph.dll und RuniMorph.exe – kein gültiges iMorph-Paket.");

            report("Prüfe digitale Signatur der neuen iMorph.dll …", 30);
            if (!Trust.IsValid(newDll, out var err))
                throw new InvalidDataException("Die digitale Signatur der neuen iMorph.dll ist ungültig oder fehlt (" + err + "). Installation abgebrochen.");

            var oldSigner = Trust.Signer(Path.Combine(inst, "iMorph.dll"));
            var newSigner = Trust.Signer(newDll);
            if (oldSigner != null && newSigner != oldSigner &&
                !confirm($"Der Signaturgeber der neuen iMorph.dll unterscheidet sich von der installierten:\n\nAlt: {oldSigner}\nNeu: {newSigner}\n\nTrotzdem fortfahren?"))
                throw new OperationCanceledException("Vom Nutzer abgebrochen.");

            // Zuordnung Quelle -> Ziel
            var plan = new List<(string Src, string Dst)>();
            foreach (var file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(stage, file).Replace('\\', '/');
                var dst = MapTarget(rel, s, inst);
                if (dst == null) continue;
                plan.Add((file, dst));
            }

            report("Erstelle Backup der bisherigen Installation …", 45);
            var backupDir = Path.Combine(AppPaths.BackupDir, $"{DateTime.Now:yyyyMMdd-HHmmss}");
            var filesDir = Path.Combine(backupDir, "files");
            Directory.CreateDirectory(filesDir);
            var manifest = new Manifest { Version = s.InstalledVersion, NewVersion = version };
            var detected = VersionTools.DetectInstalled(s).Version;
            if (detected != "") manifest.Version = detected;

            int i = 0;
            foreach (var (_, dst) in plan)
            {
                var entry = new ManifestEntry { Target = dst, Existed = File.Exists(dst) };
                if (entry.Existed)
                {
                    entry.BackupFile = (i++).ToString("D4") + ".bak";
                    File.Copy(dst, Path.Combine(filesDir, entry.BackupFile), true);
                }
                manifest.Entries.Add(entry);
            }
            File.WriteAllText(Path.Combine(backupDir, "manifest.json"), JsonSerializer.Serialize(manifest, Json));

            report("Ersetze Dateien …", 65);
            try
            {
                foreach (var (src, dst) in plan)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    var tmp = dst + ".updnew";
                    File.Copy(src, tmp, true);
                    File.Move(tmp, dst, true);
                }

                report("Prüfe installierte Dateien …", 90);
                var installedHash = VersionTools.Sha256File(Path.Combine(inst, "iMorph.dll"));
                var stagedHash = VersionTools.Sha256File(newDll);
                if (!installedHash.Equals(stagedHash, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Prüfsumme der installierten iMorph.dll stimmt nicht mit dem ZIP überein.");

                s.InstalledVersion = version == "" ? "" : version;
                s.InstalledDllSha256 = installedHash;
                s.Save();
            }
            catch (Exception ex)
            {
                Log.Error("Installation fehlgeschlagen – stelle Backup wieder her", ex);
                report("Fehler – stelle Backup wieder her …", 90);
                try
                {
                    Rollback(manifest, filesDir);
                    foreach (var (_, dst) in plan) { try { File.Delete(dst + ".updnew"); } catch { } }
                }
                catch (Exception rex)
                {
                    throw new InvalidOperationException(
                        "Installation UND automatische Wiederherstellung sind fehlgeschlagen. Manuelles Backup liegt in:\n" + backupDir + "\n\n" + rex.Message, ex);
                }
                throw new InvalidOperationException("Installation fehlgeschlagen, das Backup wurde automatisch wiederhergestellt.\n" + ex.Message, ex);
            }

            Prune();
            report("Fertig.", 100);
        }
        finally
        {
            TryDeleteDir(stage);
        }
    }

    private static string? MapTarget(string rel, Settings s, string inst)
    {
        string baseDir, sub;
        if (rel.StartsWith("iMorph/", StringComparison.OrdinalIgnoreCase))
        {
            sub = rel.Substring(7);
            baseDir = !string.IsNullOrWhiteSpace(s.AddonDir)
                ? Path.GetFullPath(s.AddonDir)
                : Path.Combine(inst, "iMorph");
        }
        else
        {
            baseDir = inst;
            sub = rel;
        }

        var baseFull = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var dst = Path.GetFullPath(Path.Combine(baseFull, sub.Replace('/', Path.DirectorySeparatorChar)));
        if (!dst.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unsicherer Zielpfad: " + rel);
        return dst;
    }

    // ---------------------------------------------------------------- Sicheres Entpacken

    private static string Extract(string zipPath)
    {
        var root = Path.Combine(AppPaths.StagingDir, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        try
        {
            using var z = ZipFile.OpenRead(zipPath);
            if (z.Entries.Count > MaxEntries) throw new InvalidDataException("ZIP enthält zu viele Einträge.");

            long total = 0;
            foreach (var e in z.Entries)
            {
                var n = e.FullName.Replace('\\', '/');
                if (n.EndsWith("/")) continue; // Ordnereintrag

                var parts = n.Split('/');
                if (n.StartsWith("/") || n.Contains(':') || parts.Any(p => p == ".." || p == "" || p == "."))
                    throw new InvalidDataException("Unsicherer Pfad im ZIP (Path-Traversal-Schutz): " + e.FullName);

                var dest = Path.GetFullPath(Path.Combine(rootFull, n.Replace('/', Path.DirectorySeparatorChar)));
                if (!dest.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unsicherer Pfad im ZIP (Path-Traversal-Schutz): " + e.FullName);

                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var input = e.Open();
                using var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var buf = new byte[81920];
                int r;
                while ((r = input.Read(buf, 0, buf.Length)) > 0)
                {
                    total += r;
                    if (total > MaxTotal) throw new InvalidDataException("ZIP entpackt zu groß (Zip-Bomb-Schutz).");
                    output.Write(buf, 0, r);
                }
            }
            return root;
        }
        catch
        {
            TryDeleteDir(root);
            throw;
        }
    }

    // ---------------------------------------------------------------- Backups

    public static List<BackupInfo> ListBackups()
    {
        var list = new List<BackupInfo>();
        if (!Directory.Exists(AppPaths.BackupDir)) return list;
        foreach (var d in Directory.GetDirectories(AppPaths.BackupDir))
        {
            try
            {
                var mf = Path.Combine(d, "manifest.json");
                if (!File.Exists(mf)) continue;
                var m = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(mf));
                if (m != null) list.Add(new BackupInfo(d, m));
            }
            catch (Exception ex) { Log.Error("Backup nicht lesbar: " + d, ex); }
        }
        return list.OrderByDescending(b => b.Manifest.Created).ToList();
    }

    public static void Restore(BackupInfo b, Settings s, Action<string, int> report)
    {
        report("Prüfe laufende Prozesse …", 10);
        EnsureNotRunning(Path.GetFullPath(s.InstallDir));
        report("Stelle Backup wieder her …", 50);
        Rollback(b.Manifest, Path.Combine(b.Dir, "files"));

        var dll = Path.Combine(s.InstallDir, "iMorph.dll");
        s.InstalledVersion = b.Manifest.Version;
        s.InstalledDllSha256 = File.Exists(dll) ? VersionTools.Sha256File(dll) : "";
        s.Save();
        Log.Info("Backup wiederhergestellt: " + b.Dir);
        report("Backup wiederhergestellt.", 100);
    }

    private static void Rollback(Manifest m, string filesDir)
    {
        foreach (var e in m.Entries)
        {
            if (e.Existed && e.BackupFile != null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(e.Target)!);
                File.Copy(Path.Combine(filesDir, e.BackupFile), e.Target, true);
            }
            else if (!e.Existed && File.Exists(e.Target))
            {
                File.Delete(e.Target);
            }
        }
    }

    private static void Prune()
    {
        try
        {
            foreach (var old in ListBackups().Skip(KeepBackups)) TryDeleteDir(old.Dir);
        }
        catch { }
    }

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }
}
