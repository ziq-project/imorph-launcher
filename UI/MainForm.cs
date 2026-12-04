using System.ComponentModel;
using System.Diagnostics;

namespace iMorphUpdater;

public sealed class MainForm : Form
{
    private readonly Settings _s = Settings.Load();
    private readonly bool _noCheck;
    private readonly List<Control> _lockable = new();

    private Label _lblInstalled = null!, _lblLatest = null!, _lblStatus = null!, _lblProgress = null!;
    private TextBox _tbRepo = null!, _tbAddon = null!, _tbWork = null!, _log = null!;
    private CheckBox _cbStart = null!, _cbAuto = null!, _cbLaunch = null!;
    private DarkProgress _prog = null!;

    private string _installedVersion = "", _installedHash = "";
    private GhRelease? _release;          // neueres Release auf GitHub (nur gesetzt, wenn Update nötig)
    private string? _manualZip;           // manuell gewählte ZIP
    private string _manualVersion = "";
    private bool _busy, _installFailed;

    public MainForm(bool noCheck)
    {
        _noCheck = noCheck;
        Text = "iMorph Launcher";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 670);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);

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
            Text = "Sucht Updates auf GitHub, installiert sie sicher und startet iMorph unverändert.",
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

        L("GitHub-Repo", 24, 206, 170, 24, Theme.Muted);
        _tbRepo = T(200, 204, 536, _s.GitHubRepo);

        L("AddOn-Ordner (optional)", 24, 242, 170, 24, Theme.Muted);
        _tbAddon = T(200, 240, 440, _s.AddonDir);
        B("Wählen …", 650, 238, 86, 30, (_, _) => PickAddon());

        L("Arbeitsordner", 24, 278, 170, 24, Theme.Muted);
        _tbWork = T(200, 276, 440, AppPaths.AppDir, readOnly: true);
        B("Öffnen", 650, 274, 86, 30, (_, _) => OpenFolder(AppPaths.AppDir));

        _cbStart = C("Beim Start nach Updates suchen", 316, _s.CheckOnStart);
        _cbAuto = C("Updates ohne Rückfrage installieren", 342, _s.AutoInstall);
        _cbLaunch = C("iMorph nach dem Start automatisch starten (Umschalttaste gedrückt halten = Fenster behalten)", 368, _s.AutoLaunch);

        _prog = new DarkProgress { Left = 24, Top = 404, Width = 712, Height = 12 };
        Controls.Add(_prog);
        _lblProgress = L("", 24, 420, 712, 22, Theme.Muted);

        B("Nach Updates suchen", 24, 450, 226, 40, async (_, _) => await CheckAsync());
        B("Update installieren", 266, 450, 226, 40, async (_, _) => await InstallClickAsync(false), primary: true);
        B("iMorph starten", 508, 450, 228, 40, (_, _) => StartInjector());
        B("Backup wiederherstellen", 24, 498, 226, 36, async (_, _) => await RestoreClickAsync());
        B("Discord öffnen", 266, 498, 226, 36, (_, _) => OpenUrl(SourceProbe.DiscordUrl));
        B("ZIP manuell wählen …", 508, 498, 228, 36, async (_, _) => await PickZipAsync());

        _log = new TextBox
        {
            Left = 24, Top = 546, Width = 712, Height = 108, Multiline = true, ReadOnly = true,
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

    private void PickAddon()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "WoW-AddOn-Ordner für iMorph (…\\Interface\\AddOns\\iMorph). Leer lassen = im Arbeitsordner.",
            UseDescriptionForTitle = true,
        };
        if (Directory.Exists(_tbAddon.Text)) dlg.InitialDirectory = _tbAddon.Text;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _tbAddon.Text = dlg.SelectedPath;
        SaveFromUi();
    }

    private void SaveFromUi()
    {
        _s.InstallDir = AppPaths.AppDir;
        _s.GitHubRepo = _tbRepo.Text.Trim();
        _s.AddonDir = _tbAddon.Text.Trim();
        _s.CheckOnStart = _cbStart.Checked;
        _s.AutoInstall = _cbAuto.Checked;
        _s.AutoLaunch = _cbLaunch.Checked;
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

    private bool HasPending => _manualZip != null || _release != null;

    // ------------------------------------------------------------------ Start-Ablauf

    private async Task OnShownAsync()
    {
        try
        {
            _s.InstallDir = AppPaths.AppDir;
            Embedded.EnsureInjector(AppPaths.AppDir);
        }
        catch (Exception ex) { Fail("Vorbereitung fehlgeschlagen", ex); }

        RefreshInstalled();
        Log.Info("iMorph Launcher gestartet.");

        if (_noCheck) SetStatus("Start ohne Updateprüfung (--no-check).", Theme.Muted);
        else if (!_s.CheckOnStart) SetStatus("Updateprüfung beim Start ist deaktiviert.", Theme.Muted);
        else
        {
            await CheckAsync();
            if (_s.AutoInstall && _release != null) await InstallClickAsync(true);
        }

        bool keepWindow = (ModifierKeys & Keys.Shift) == Keys.Shift;
        if (_s.AutoLaunch && !keepWindow && !_installFailed && File.Exists(Path.Combine(AppPaths.AppDir, "iMorph.dll")))
        {
            if (StartInjector()) Close();
        }
    }

    private async Task CheckAsync()
    {
        if (_busy) return;
        SaveFromUi();
        RefreshInstalled();

        if (!GitHubClient.IsValidRepo(_s.GitHubRepo))
        {
            SetStatus("Bitte ein GitHub-Repo im Format benutzer/repo eintragen.", Theme.Warn);
            return;
        }

        SetBusy(true);
        try
        {
            SetStatus("Suche nach Updates …", Theme.Muted);
            SetProgress("Frage GitHub ab …", 0);
            _release = null;

            var rel = await GitHubClient.GetLatestAsync(_s.GitHubRepo, CancellationToken.None);
            _lblLatest.Text = rel.Version != "" ? rel.Version : rel.Tag;
            Log.Info($"Release {rel.Tag}: {rel.AssetName} (SHA-256 {(rel.Sha256 ?? "nicht angegeben")})");

            bool needsUpdate = _installedHash == "" || _installedVersion == "" ||
                               (rel.Version != "" && VersionTools.Compare(rel.Version, _installedVersion) > 0);
            if (needsUpdate)
            {
                _release = rel;
                SetStatus(_installedHash == ""
                    ? $"Erstinstallation: Version {_lblLatest.Text} ist bereit."
                    : $"Update verfügbar: {_lblLatest.Text}.", Theme.Ok);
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

    private async Task PickZipAsync()
    {
        using var dlg = new OpenFileDialog { Filter = "iMorph-ZIP (*.zip)|*.zip", Title = "iMorph-ZIP auswählen" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        SetBusy(true);
        try
        {
            var sha = await Task.Run(() => VersionTools.Sha256File(dlg.FileName));
            Log.Info($"SHA-256 von {Path.GetFileName(dlg.FileName)}: {sha}");
            _manualZip = dlg.FileName;
            _manualVersion = VersionTools.FromFileName(dlg.FileName) ?? "";
            _release = null;
            _lblLatest.Text = (_manualVersion == "" ? "unbekannt" : _manualVersion) + " (gewählte ZIP)";
            SetStatus("ZIP bereit. „Update installieren“ klicken.", Theme.Ok);
        }
        catch (Exception ex) { Fail("ZIP konnte nicht gelesen werden", ex); }
        finally { SetBusy(false); }
    }

    private async Task InstallClickAsync(bool silent)
    {
        if (_busy) return;
        SaveFromUi();

        if (!HasPending)
        {
            if (!silent)
                MessageBox.Show(this, "Es liegt kein Update vor. Zuerst „Nach Updates suchen“ klicken oder eine ZIP manuell wählen.",
                    "iMorph Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        SetBusy(true);
        try
        {
            string zip, ver;
            bool verified;
            if (_manualZip != null)
            {
                zip = _manualZip; ver = _manualVersion; verified = false;
            }
            else
            {
                var rel = _release!;
                SetStatus("Lade von GitHub …", Theme.Muted);
                var progress = new Progress<(long Done, long Total)>(p =>
                {
                    int pct = p.Total > 0 ? (int)(p.Done * 100 / p.Total) : 0;
                    SetProgress($"Download: {p.Done / 1048576.0:F2} / {p.Total / 1048576.0:F2} MB", pct);
                });
                zip = await GitHubClient.DownloadAsync(rel, AppPaths.DownloadDir, progress, CancellationToken.None);
                ver = rel.Version;
                verified = rel.Sha256 != null;
                Log.Info("Heruntergeladen: " + zip + (verified ? " (SHA-256 laut Release bestätigt)" : " (Release enthält keine SHA-256)"));
            }

            if (!File.Exists(zip)) throw new FileNotFoundException("ZIP nicht mehr vorhanden", zip);
            var sha = await Task.Run(() => VersionTools.Sha256File(zip));
            Log.Info($"SHA-256 {Path.GetFileName(zip)}: {sha}");

            if (!silent)
            {
                var integrity = verified
                    ? "Integrität: SHA-256 stimmt mit dem GitHub-Release überein."
                    : "Hinweis: Keine veröffentlichte Prüfsumme vorhanden. Geprüft wird nur die digitale Signatur der iMorph.dll.\nSHA-256: " + sha;
                var msg = $"Version {(ver == "" ? "unbekannt" : ver)} installieren?\n\nVorher wird ein Backup angelegt. WoW und der Injector müssen beendet sein.\n\n{integrity}";
                if (MessageBox.Show(this, msg, "iMorph Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    SetStatus("Installation abgebrochen – ZIP bleibt für später bereit.", Theme.Warn);
                    SetProgress("", 0);
                    return;
                }
            }
            else if (!verified)
            {
                throw new InvalidOperationException("Automatische Installation nur mit veröffentlichter SHA-256 im Release. Bitte manuell installieren.");
            }

            SetStatus("Installiere …", Theme.Muted);
            await Task.Run(() => Installer.Install(zip, ver, _s,
                (m, p) => SetProgress(m, p),
                text => (bool)Invoke(new Func<bool>(() =>
                    MessageBox.Show(this, text, "iMorph Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes))));

            _release = null; _manualZip = null;
            RefreshInstalled();
            SetStatus($"Update auf {(ver == "" ? "neue Version" : ver)} erfolgreich installiert.", Theme.Ok);
            Log.Info("Update installiert: " + ver);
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
        finally { SetBusy(false); }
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
