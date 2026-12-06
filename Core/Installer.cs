using System.Diagnostics;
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

/// <summary>Update ist vorübergehend blockiert (iMorph/WoW läuft noch) – kein Fehler im eigentlichen Sinn.</summary>
public sealed class UpdateBlockedException : InvalidOperationException
{
    public UpdateBlockedException(string message) : base(message) { }
}

public static class Installer
{
    private const int KeepBackups = 10;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void EnsureNotRunning(string installDir)
    {
        foreach (var p in Process.GetProcessesByName("RuniMorph"))
        {
            p.Dispose();
            throw new UpdateBlockedException("Der Injector (RuniMorph.exe) läuft noch. Bitte zuerst beenden.");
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
                throw new UpdateBlockedException(name + " ist gesperrt – läuft WoW noch mit iMorph? Bitte WoW und den Injector beenden.");
            }
            catch (UnauthorizedAccessException)
            {
                throw new InvalidOperationException("Keine Schreibrechte auf " + name + ". Ordner liegt evtl. in 'Programme' – Updater als Administrator starten oder iMorph in einen normalen Ordner verschieben.");
            }
        }
    }

    // ---------------------------------------------------------------- Installation

    /// <summary>Installiert die bereits geprüften Dateien aus <paramref name="stage"/> (wird danach gelöscht).</summary>
    public static void Install(string stage, string version, Settings s,
        Action<string, int> report, Func<string, bool> confirm)
    {
        var inst = Path.GetFullPath(s.InstallDir);
        Directory.CreateDirectory(inst);

        report("Prüfe laufende Prozesse …", 5);
        EnsureNotRunning(inst);

        try
        {
            var newDll = Path.Combine(stage, "iMorph.dll");
            if (!File.Exists(newDll))
                throw new InvalidDataException("Das Paket enthält keine iMorph.dll.");

            report("Prüfe digitale Signatur der neuen iMorph.dll …", 30);
            // iMorph signiert mit einem selbst erstellten Zertifikat (CN=iMorph, pro Version neu). Windows kennt
            // dessen Stammzertifikat nie (0x800B0109). Akzeptiert wird daher: gültig+vertrauenswürdig, oder
            // intakte Signatur (nur Vertrauenskette unbekannt) von "CN=iMorph". Alles andere bricht ab.
            var newSigner = Trust.Signer(newDll);
            int rc = Trust.Verify(newDll);
            const int UntrustedRoot = unchecked((int)0x800B0109);
            bool sigOk = rc == 0 || (rc == UntrustedRoot && string.Equals(newSigner, "CN=iMorph", StringComparison.OrdinalIgnoreCase));
            if (!sigOk)
                throw new InvalidDataException($"Die digitale Signatur der neuen iMorph.dll ist ungültig oder fehlt (WinVerifyTrust 0x{rc:X8}, Signierer: {newSigner ?? "keiner"}). Installation abgebrochen.");
            if (rc != 0)
                Log.Info("Hinweis: iMorph.dll ist selbst signiert (CN=iMorph); Windows kennt das Zertifikat nicht. Integrität wird über die SHA-256-Prüfsummen im Repo sichergestellt.");

            var oldSigner = Trust.Signer(Path.Combine(inst, "iMorph.dll"));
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
                    throw new IOException("Prüfsumme der installierten iMorph.dll stimmt nicht mit dem Download überein.");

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
