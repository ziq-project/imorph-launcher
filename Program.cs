namespace iMorphUpdater;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Nach einem Selbstupdate startet die neue Instanz, während die alte noch beendet wird: kurz warten.
        bool afterUpdate = args.Any(a => a.Equals("--after-update", StringComparison.OrdinalIgnoreCase));
        using var mutex = new Mutex(false, "iMorphLauncher.SingleInstance");
        bool created;
        try { created = mutex.WaitOne(afterUpdate ? 15000 : 0); }
        catch (AbandonedMutexException) { created = true; }
        if (!created)
        {
            MessageBox.Show("Der iMorph Launcher läuft bereits.", "iMorph Launcher",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.ThreadException += (_, e) =>
        {
            Log.Error("Unerwarteter Fehler", e.Exception);
            MessageBox.Show("Unerwarteter Fehler:\n" + e.Exception.Message + "\n\nDetails stehen im Log:\n" + AppPaths.LogFile,
                "iMorph Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };

        bool noCheck = args.Any(a => a.Equals("--no-check", StringComparison.OrdinalIgnoreCase));
        try { Application.Run(new MainForm(noCheck)); }
        finally { try { mutex.ReleaseMutex(); } catch { } }
    }
}
