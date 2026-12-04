namespace iMorphUpdater;

public static class AppPaths
{
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iMorphLauncher");

    /// <summary>Arbeitsordner: RuniMorph.exe, iMorph.dll, AddOn-Dateien.</summary>
    public static string AppDir => Path.Combine(Root, "app");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string LogFile => Path.Combine(Root, "updater.log");
    public static string BackupDir => Path.Combine(Root, "backups");
    public static string StagingDir => Path.Combine(Root, "staging");
    public static string DownloadDir => Path.Combine(Root, "downloads");
}

public static class Log
{
    private static readonly object Gate = new();
    public static event Action<string>? Line;

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("FEHLER", ex == null ? message : message + ": " + ex);

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                var f = new FileInfo(AppPaths.LogFile);
                if (f.Exists && f.Length > 1_000_000)
                    File.Move(f.FullName, f.FullName + ".old", true);
                File.AppendAllText(AppPaths.LogFile, line + Environment.NewLine);
            }
            catch { /* Logging darf nie die Anwendung stoppen */ }
        }
        Line?.Invoke(line);
    }
}
