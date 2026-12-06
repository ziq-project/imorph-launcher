using System.ComponentModel;
using System.Diagnostics;

namespace iMorphUpdater;

public sealed class MainForm : Form
{
    private readonly Settings _s = Settings.Load();
    private readonly bool _noCheck;
    private readonly List<Control> _lockable = new();

    private Label _lblInstalled = null!, _lblLatest = null!, _lblStatus = null!, _lblProgress = null!;
    private TextBox _log = null!;
    private CheckBox _cbStart = null!, _cbAuto = null!;
    private DarkProgress _prog = null!;

    private string _installedVersion = "", _installedHash = "";
    private Payload? _payload;            // neuere Version im Repo (nur gesetzt, wenn Update nötig)
    private bool _busy, _installFailed, _restarting;

    public MainForm(bool noCheck)
    {
        _noCheck = noCheck;
        Text = "iMorph Launcher";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 480);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        try { if (Environment.ProcessPath is { } exe) Icon = Icon.ExtractAssociatedIcon(exe); } catch { /* Standard-Icon */ }

        BuildUi();
        Log.Line += l => Ui(() => _log.AppendText(l + Environment.NewLine));
        Shown += async (_, _) => await OnShownAsync();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    // ------------------------------------------------------------------ UI-Aufbau

    private Label L(string text, int x, int y, int w, int h = 22, Color? color = null)
    {
        var l = new Label { Text = text, Left = x, Top = y, Width = w, Height = h, ForeColor = color ?? Theme.Text, AutoEllipsis = true };
        Controls.Add(l);
        return l;
    }

    private Button B(string text, int x, int y, int w, int h, EventHandler click, bool primary = false)
    {
        var b = Theme.MakeButton(text, primary);
        b.SetBounds(x, y, w, h);
        b.Click += click;
        Controls.Add(b);
        _lockable.Add(b);
        return b;
    }

    private TextBox T(int x, int y, int w, string text, bool readOnly = false)
    {
        var t = Theme.MakeTextBox();
        t.SetBounds(x, y, w, 26);
        t.Text = text;
        t.ReadOnly = readOnly;
        Controls.Add(t);
        return t;
    }

    private CheckBox C(string text, int y, bool value)
    {
        var c = new CheckBox { Left = 24, Top = y, Width = 600, Height = 24, ForeColor = Theme.Text, Text = text, Checked = value };
        Controls.Add(c);
        return c;
    }

    private void BuildUi()
    {
        var header = new Panel { Left = 0, Top = 0, Width = 760, Height = 76, BackColor = Theme.Panel };
        Controls.Add(header);
        header.Controls.Add(new Label
        {
            Left = 24, Top = 10, Width = 500, Height = 40, Font = new Font("Segoe UI Semibold", 22f),
            ForeColor = Theme.Text, Text = "iMorph Launcher",
        });
        header.Controls.Add(new Label
        {
            Left = 26, Top = 50, Width = 700, Height = 20, ForeColor = Theme.Muted,
            Text = "Hält iMorph aktuell und startet es.",
        });
        header.Controls.Add(new Panel { Left = 0, Top = 74, Width = 760, Height = 2, BackColor = Theme.Accent });

        var card = new Panel { Left = 24, Top = 90, Width = 712, Height = 100, BackColor = Theme.Panel };
        Controls.Add(card);
        void Row(int y, string caption, out Label value)
        {
            card.Controls.Add(new Label { Text = caption, Left = 16, Top = y, Width = 160, Height = 24, ForeColor = Theme.Muted });
            value = new Label { Left = 180, Top = y, Width = 516, Height = 24, ForeColor = Theme.Text, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 9.5f) };
            card.Controls.Add(value);
        }
        Row(10, "Installierte Version", out _lblInstalled);
        Row(38, "Neueste verfügbare", out _lblLatest);
        Row(66, "Update-Status", out _lblStatus);
        _lblInstalled.Text = "–"; _lblLatest.Text = "–"; _lblStatus.Text = "Bereit.";

        _cbStart = C("Beim Start nach Updates suchen", 206, _s.CheckOnStart);
        _cbAuto = C("Updates ohne Rückfrage installieren", 232, _s.AutoInstall);

        _prog = new DarkProgress { Left = 24, Top = 270, Width = 712, Height = 12 };
        Controls.Add(_prog);
        _lblProgress = L("", 24, 286, 712, 22, Theme.Muted);

        B("Nach Updates suchen", 24, 316, 226, 40, async (_, _) => await CheckAsync());
        B("Update installieren", 266, 316, 226, 40, async (_, _) => await InstallClickAsync(false), primary: true);
        B("iMorph starten", 508, 316, 228, 40, (_, _) => StartInjector());

        _log = new TextBox
        {
            Left = 24, Top = 372, Width = 712, Height = 92, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Vertical, BackColor = Theme.Panel, ForeColor = Theme.Muted,
            BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 8.5f),
        };
        Controls.Add(_log);
    }

    // ------------------------------------------------------------------ Hilfsfunktionen

    private void Ui(Action a)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(a); else a();
    }

    private void SetStatus(string text, Color color) => Ui(() => { _lblStatus.Text = text; _lblStatus.ForeColor = color; });

    private void SetProgress(string text, int pct) => Ui(() => { _lblProgress.Text = text; _prog.Value = pct; });

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var c in _lockable) c.Enabled = !busy;
    }

    private void SaveFromUi()
    {
        _s.InstallDir = AppPaths.AppDir;
        _s.CheckOnStart = _cbStart.Checked;
        _s.AutoInstall = _cbAuto.Checked;
        _s.Save();
    }

    private void RefreshInstalled()
    {
        (_installedVersion, _installedHash) = VersionTools.DetectInstalled(_s);
        _lblInstalled.Text = _installedHash == ""
            ? "noch nicht installiert"
            : _installedVersion == "" ? $"unbekannt (iMorph.dll {_installedHash[..8]}…)" : _installedVersion;
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Link konnte nicht geöffnet werden", ex); }
    }

    private static void OpenFolder(string path)
    {
        try { Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Ordner konnte nicht geöffnet werden", ex); }
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        SetStatus(what, Theme.Err);
        SetProgress("", 0);
        MessageBox.Show(this, what + ":\n\n" + ex.Message + "\n\nLog: " + AppPaths.LogFile,
            "iMorph Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    // ------------------------------------------------------------------ Start-Ablauf

    private async Task OnShownAsync()
    {
        try
        {
            _s.InstallDir = AppPaths.AppDir;
            if (!PayloadClient.IsValidRepo(_s.GitHubRepo)) _s.GitHubRepo = Settings.DefaultRepo;
            Embedded.EnsureInjector(AppPaths.AppDir);
        }
        catch (Exception ex) { Fail("Vorbereitung fehlgeschlagen", ex); }

        RefreshInstalled();
        Log.Info($"iMorph Launcher {SelfUpdater.CurrentVersion} gestartet.");
        _ = Task.Run(SelfUpdater.CleanupOld);

        if (_noCheck) SetStatus("Start ohne Updateprüfung (--no-check).", Theme.Muted);
        else if (!_s.CheckOnStart) SetStatus("Updateprüfung beim Start ist deaktiviert.", Theme.Muted);
        else
        {
            await CheckAsync();
            if (_restarting) return;
            if (_s.AutoInstall && _payload != null) await InstallClickAsync(true);
        }

        bool keepWindow = (ModifierKeys & Keys.Shift) == Keys.Shift;
        if (_s.AutoLaunch && !keepWindow && !_installFailed && File.Exists(Path.Combine(AppPaths.AppDir, "iMorph.dll")))
        {
            if (StartInjector()) Close();
        }
    }

    /// <summary>Aktualisiert den Launcher selbst. Gibt true zurück, wenn die neue Version gestartet wurde (dieses Fenster schließt sich).</summary>
    private async Task<bool> SelfUpdateAsync()
    {
        if (_busy || SelfUpdater.StartedAfterUpdate || Environment.ProcessPath == null) return false;

        SetBusy(true);
        try
        {
            SetStatus("Prüfe Launcher-Version …", Theme.Muted);
            var rel = await SelfUpdater.GetLatestAsync(_s.GitHubRepo, CancellationToken.None);
            if (rel == null || VersionTools.Compare(rel.Version, SelfUpdater.CurrentVersion) <= 0) return false;
            if (_s.LauncherUpdatedTo == rel.Version)
            {
                Log.Info($"Launcher {rel.Version} wurde bereits installiert – kein erneutes Update.");
                return false;
            }
            Log.Info($"Neue Launcher-Version {rel.Version} (aktuell {SelfUpdater.CurrentVersion}).");

            if (!_s.AutoInstall &&
                MessageBox.Show(this, $"Eine neue Version des Launchers ({rel.Version}) ist verfügbar. Jetzt aktualisieren?\n\nDer Launcher startet danach neu.",
                    "iMorph Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return false;

            SetStatus($"Aktualisiere Launcher auf {rel.Version} …", Theme.Muted);
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                int pct = p.Total > 0 ? (int)(p.Done * 100 / p.Total) : 0;
                SetProgress($"Launcher-Update: {p.Done / 1048576.0:F1} / {p.Total / 1048576.0:F1} MB", pct);
            });
            var newExe = await SelfUpdater.DownloadAsync(rel, progress, CancellationToken.None);

            _s.LauncherUpdatedTo = rel.Version;
            _s.Save();
            SelfUpdater.SwapAndRestart(newExe);
            Log.Info("Launcher ersetzt, Neustart.");
            _restarting = true;
            Close();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Launcher-Update nicht möglich (wird übersprungen)", ex);
            SetProgress("", 0);
            return false;
        }
        finally { if (!_restarting) SetBusy(false); }
    }

    private async Task CheckAsync()
    {
        if (_busy) return;
        SaveFromUi();
        RefreshInstalled();

        if (!PayloadClient.IsValidRepo(_s.GitHubRepo))
        {
            SetStatus("Bitte ein GitHub-Repo im Format benutzer/repo eintragen.", Theme.Warn);
            return;
        }

        if (await SelfUpdateAsync()) return;

        SetBusy(true);
        try
        {
            SetStatus("Suche nach Updates …", Theme.Muted);
            SetProgress("Frage GitHub ab …", 0);
            _payload = null;

            var pl = await PayloadClient.GetManifestAsync(_s.GitHubRepo, CancellationToken.None);
            _lblLatest.Text = pl.Version;
            Log.Info($"Version im Repo: {pl.Version} ({pl.Files.Count} Dateien)");

            bool needsUpdate = _installedHash == ""
                || (_installedVersion != "" ? VersionTools.Compare(pl.Version, _installedVersion) > 0
                                            : !_installedHash.Equals(pl.DllSha256, StringComparison.OrdinalIgnoreCase));
            if (needsUpdate)
            {
                _payload = pl;
                SetStatus(_installedHash == ""
                    ? $"Erstinstallation: Version {pl.Version} ist bereit."
                    : $"Update verfügbar: {pl.Version}.", Theme.Ok);
            }
            else SetStatus("iMorph ist aktuell.", Theme.Ok);
            SetProgress("", 0);
        }
        catch (Exception ex)
        {
            Log.Error("Updateprüfung nicht möglich", ex);
            _lblLatest.Text = "nicht ermittelbar";
            SetStatus("Updateprüfung nicht möglich: " + ex.Message, Theme.Warn);
            SetProgress("", 0);
        }
        finally { SetBusy(false); }
    }

    private async Task InstallClickAsync(bool silent)
    {
        if (_busy) return;
        SaveFromUi();

        if (_payload == null)
        {
            if (!silent)
                MessageBox.Show(this, "Es liegt kein Update vor. Zuerst „Nach Updates suchen“ klicken.",
                    "iMorph Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        SetBusy(true);
        string? stage = null;
        try
        {
            var pl = _payload;
            if (!silent)
            {
                var msg = $"Version {pl.Version} installieren?\n\nVorher wird ein Backup angelegt. WoW und der Injector müssen beendet sein.";
                if (MessageBox.Show(this, msg, "iMorph Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    SetStatus("Installation abgebrochen.", Theme.Warn);
                    return;
                }
            }

            SetStatus("Lade Update …", Theme.Muted);
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                int pct = p.Total > 0 ? (int)(p.Done * 100 / p.Total) : 0;
                SetProgress($"Download: {p.Done / 1048576.0:F2} / {p.Total / 1048576.0:F2} MB", pct);
            });
            stage = await PayloadClient.DownloadAsync(pl, progress, CancellationToken.None);
            Log.Info("Download abgeschlossen, alle Prüfsummen stimmen mit dem Manifest überein.");

            SetStatus("Installiere …", Theme.Muted);
            var toInstall = stage;
            await Task.Run(() => Installer.Install(toInstall, pl.Version, _s,
                (m, p) => SetProgress(m, p),
                text => (bool)Invoke(new Func<bool>(() =>
                    MessageBox.Show(this, text, "iMorph Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes))));
            stage = null; // vom Installer aufgeräumt

            _payload = null;
            RefreshInstalled();
            SetStatus($"Update auf {pl.Version} erfolgreich installiert.", Theme.Ok);
            Log.Info("Update installiert: " + pl.Version);
        }
        catch (OperationCanceledException)
        {
            _installFailed = true;
            SetStatus("Installation abgebrochen.", Theme.Warn);
            SetProgress("", 0);
        }
        catch (Exception ex)
        {
            _installFailed = true;
            Fail("Update fehlgeschlagen", ex);
            RefreshInstalled();
        }
        finally
        {
            if (stage != null) { try { Directory.Delete(stage, true); } catch { } }
            SetBusy(false);
        }
    }

    private async Task RestoreClickAsync()
    {
        if (_busy) return;
        SaveFromUi();

        var backups = Installer.ListBackups();
        if (backups.Count == 0)
        {
            MessageBox.Show(this, "Es sind noch keine Backups vorhanden. Sie entstehen automatisch vor jedem Update.",
                "iMorph Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var pick = ListDialog.Pick(this, backups);
        if (pick == null) return;

        SetBusy(true);
        try
        {
            await Task.Run(() => Installer.Restore(pick, _s, (m, p) => SetProgress(m, p)));
            RefreshInstalled();
            SetStatus("Backup wiederhergestellt.", Theme.Ok);
        }
        catch (Exception ex) { Fail("Wiederherstellung fehlgeschlagen", ex); RefreshInstalled(); }
        finally { SetBusy(false); }
    }

    private bool StartInjector()
    {
        SaveFromUi();
        try
        {
            Embedded.EnsureInjector(AppPaths.AppDir);
            if (!File.Exists(Path.Combine(AppPaths.AppDir, "iMorph.dll")))
            {
                SetStatus("iMorph ist noch nicht installiert – bitte zuerst nach Updates suchen.", Theme.Warn);
                return false;
            }
            var exe = Path.Combine(AppPaths.AppDir, Embedded.InjectorName);
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = AppPaths.AppDir, UseShellExecute = true });
            Log.Info("RuniMorph.exe gestartet.");
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            SetStatus("Start abgebrochen (Administrator-Abfrage abgelehnt).", Theme.Warn);
            return false;
        }
        catch (Exception ex) { Fail("iMorph konnte nicht gestartet werden", ex); return false; }
    }
}
