using System.Reflection;

namespace iMorphUpdater;

/// <summary>
/// Die originale, unveränderte RuniMorph.exe ist als Ressource eingebettet und wird beim Start
/// in den Arbeitsordner entpackt (nur wenn sie dort fehlt). Vor dem Schreiben wird geprüft, dass
/// die eingebettete Datei exakt dem Original entspricht.
/// </summary>
public static class Embedded
{
    public const string InjectorName = "RuniMorph.exe";

    /// <summary>SHA-256 der originalen RuniMorph.exe (identisch in iMorph 1.5.3431… und 1.5.3451…).</summary>
    public const string InjectorSha256 = "d4b0f5ec2c5a9d470aef752f5ae37f56c5d1c2842dd650aeb81906883640a775";

    public static void EnsureInjector(string dir)
    {
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, InjectorName);
        if (File.Exists(target)) return;

        using var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream(InjectorName)
            ?? throw new InvalidOperationException("Embedded " + InjectorName + " is missing from the program (build error).");
        var tmp = target + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                rs.CopyTo(fs);
            var actual = VersionTools.Sha256File(tmp);
            if (!actual.Equals(InjectorSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Embedded " + InjectorName + " does not match the original (SHA-256 " + actual + ").");
            File.Move(tmp, target, true);
            Log.Info(InjectorName + " extracted to the working folder.");
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }
}
