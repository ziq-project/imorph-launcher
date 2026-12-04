namespace iMorphUpdater;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        using var mutex = new Mutex(true, "iMorphUpdater.SingleInstance", out bool created);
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
        Application.Run(new MainForm(noCheck));
    }
}
