using System.Text.Json;

namespace iMorphUpdater;

/// <summary>Eigene Einstellungen des Starters. Enthält bewusst keine Zugangsdaten oder Tokens.</summary>
public sealed class Settings
{
    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    /// <summary>Arbeitsordner mit RuniMorph.exe + iMorph.dll (wird vom Starter selbst verwaltet).</summary>
    public string InstallDir { get; set; } = "";
    public string AddonDir { get; set; } = "";
    public const string DefaultRepo = "ziq-project/imorph-launcher";
    public string GitHubRepo { get; set; } = DefaultRepo;
    public bool CheckOnStart { get; set; } = true;
    public bool AutoInstall { get; set; } = true;
    public bool AutoLaunch { get; set; } = false;
    /// <summary>Zuletzt per Selbstupdate installierte Launcher-Version (verhindert Update-Schleifen).</summary>
    public string LauncherUpdatedTo { get; set; } = "";
    public string InstalledVersion { get; set; } = "";
    public string InstalledDllSha256 { get; set; } = "";

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new Settings();
        }
        catch (Exception ex) { Log.Error("Einstellungen nicht lesbar", ex); }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            var tmp = AppPaths.SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opt));
            File.Move(tmp, AppPaths.SettingsFile, true);
        }
        catch (Exception ex) { Log.Error("Einstellungen nicht speicherbar", ex); }
    }
}
