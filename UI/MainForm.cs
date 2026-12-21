using System.ComponentModel;
using System.Diagnostics;

namespace iMorphUpdater;

public sealed class MainForm : Form
{
    private readonly Settings _s = Settings.Load();
    private readonly bool _noCheck;
    private readonly List<Control> _lockable = new();

    private Label _lblVersion = null!, _lblProgress = null!;
    private StatusPill _pill = null!;
    private DarkProgress _prog = null!;
    private string _latest = "";

    private string _installedVersion = "", _installedHash = "";
    private Payload? _payload;            // neuere Version im Repo (nur gesetzt, wenn Update nötig)
    private bool _busy, _installFailed, _restarting;

    public MainForm(bool noCheck)
    {
        _noCheck = noCheck;
        Text = "iMorph Launcher";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 350);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        DoubleBuffered = true;
        try { if (Environment.ProcessPath is { } exe) Icon = Icon.ExtractAssociatedIcon(exe); } catch { /* Standard-Icon */ }

        BuildUi();
        Shown += async (_, _) => await OnShownAsync();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    // ------------------------------------------------------------------ UI-Aufbau

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Bg);
        // sanfter roter Schimmer oben in der Mitte
        float w = ClientSize.Width * 1.5f, h = ClientSize.Height * 1.1f;
        using var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddEllipse((ClientSize.Width - w) / 2f, -h / 2f, w, h);
        using var br = new System.Drawing.Drawing2D.PathGradientBrush(path)
        {
            CenterColor = Color.FromArgb(46, 24, 34),
            SurroundColors = new[] { Theme.Bg },
        };
        g.FillRectangle(br, ClientRectangle);
    }

    private static Bitmap? LoadLogo(int size)
    {
        try
        {
            using var st = typeof(MainForm).Assembly.GetManifestResourceStream("launcher.ico");
            if (st == null) return null;
            using var ico = new Icon(st, new Size(size, size));
            return ico.ToBitmap();
        }
        catch { return null; }
    }

    private Label Center(string text, int y, int h, Font font, Color color)
    {
        var l = new Label
        {
            Text = text, Left = 0, Top = y, Width = ClientSize.Width, Height = h, Font = font, ForeColor = color,
            BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true,
        };
        Controls.Add(l);
        return l;
    }

    private void BuildUi()
    {
        int cw = ClientSize.Width;
        const int ContentW = 440;
        int cx = (cw - ContentW) / 2;

        var logo = LoadLogo(128);
        if (logo != null)
            Controls.Add(new PictureBox
            {
                Image = logo, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent,
                Width = 104, Height = 104, Left = (cw - 104) / 2, Top = 22,
            });

        Center("iMorph", 130, 36, new Font("Segoe UI Semibold", 20f), Theme.Text);
        _lblVersion = Center("–", 167, 24, new Font("Segoe UI", 11f), Theme.Muted);

        _pill = new StatusPill { Top = 200 };
        Controls.Add(_pill);
        _pill.Set("Bereit.", Theme.Muted);

        _prog = new DarkProgress { Left = cx, Top = 246, Width = ContentW, Height = 6 };
        Controls.Add(_prog);
        _lblProgress = Center("", 254, 20, new Font("Segoe UI", 9f), Theme.Muted);

        var start = new RoundButton { Text = "iMorph starten", Left = cx, Top = 282, Width = ContentW, Height = 50 };
        start.Click += (_, _) => { if (StartInjector()) BeginAutoClose(); };
        Controls.Add(start);
        _lockable.Add(start);
    }

    // ------------------------------------------------------------------ Hilfsfunktionen

    private void Ui(Action a)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(a); else a();
    }

    private void SetStatus(string text, Color color) => Ui(() => _pill.Set(text, color));

    private void SetProgress(string text, int pct) => Ui(() => { _lblProgress.Text = text; _prog.Value = pct; });

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var c in _lockable) c.Enabled = !busy;
    }

    private void SaveFromUi()
    {
        _s.InstallDir = AppPaths.AppDir;
        _s.Save();
    }

    private void RefreshInstalled()
    {
        (_installedVersion, _installedHash) = VersionTools.DetectInstalled(_s);
        ShowVersion();
    }

    private void ShowVersion()
    {
        _lblVersion.Text = _installedHash == ""
            ? (_latest != "" ? _latest : "noch nicht installiert")
            : _installedVersion == "" ? $"unbekannte Version ({_installedHash[..8]}…)" : _installedVersion;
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
        else
        {
            await CheckAndInstallAsync();
            if (_restarting) return;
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
            _latest = pl.Version; Ui(ShowVersion);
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
            _latest = "";
            SetStatus("Updateprüfung nicht möglich: " + ex.Message, Theme.Warn);
            SetProgress("", 0);
        }
        finally { SetBusy(false); }
    }

    /// <summary>Sucht nach Updates (Launcher und iMorph) und installiert sie automatisch.</summary>
    private async Task CheckAndInstallAsync()
    {
        if (_busy) return;
        _installFailed = false;
        await CheckAsync();
        if (_restarting || _payload == null) return;
        await InstallPendingAsync();
    }

    private async Task InstallPendingAsync()
    {
        if (_busy || _payload == null) return;
        SaveFromUi();

        SetBusy(true);
        string? stage = null;
        try
        {
            var pl = _payload;
            Installer.EnsureNotRunning(Path.GetFullPath(_s.InstallDir));   // früh abbrechen, bevor etwas geladen wird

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
        catch (UpdateBlockedException ex)
        {
            _installFailed = true;
            Log.Info("Update wartet: " + ex.Message);
            SetStatus("Update wartet – bitte WoW und iMorph beenden und den Launcher neu starten.", Theme.Warn);
            SetProgress("", 0);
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

    private const int BlindCloseSeconds = 30;
    private static readonly string[] WowProcessNames = { "Wow", "WowClassic" };
    private System.Windows.Forms.Timer? _closeTimer;

    /// <summary>
    /// true = iMorph.dll ist in einem laufenden WoW geladen. blind = ein WoW-Prozess wurde gefunden,
    /// aber seine Module sind nicht lesbar (z. B. WoW als Administrator gestartet).
    /// </summary>
    private static bool IsInjected(out bool wowFound, out bool blind)
    {
        wowFound = false; blind = false;
        foreach (var name in WowProcessNames)
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    wowFound = true;
                    try
                    {
                        foreach (ProcessModule m in p.Modules)
                            if (string.Equals(m.ModuleName, "iMorph.dll", StringComparison.OrdinalIgnoreCase))
                                return true;
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                    {
                        blind = true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>Schließt den Launcher, sobald iMorph.dll im WoW-Prozess geladen ist.</summary>
    private void BeginAutoClose()
    {
        if (_closeTimer != null) return;
        int waited = 0;
        bool done = false;
        SetStatus("iMorph gestartet – warte auf Injektion …", Theme.Ok);
        _closeTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _closeTimer.Tick += (_, _) =>
        {
            waited++;
            if (done) { _closeTimer!.Stop(); Close(); return; }
            bool injected, wowFound, blind;
            try { injected = IsInjected(out wowFound, out blind); }
            catch { injected = false; wowFound = false; blind = true; }

            if (injected)
            {
                Log.Info("iMorph.dll im WoW-Prozess erkannt – Launcher wird geschlossen.");
                SetStatus("iMorph ist injiziert – Launcher schließt sich.", Theme.Ok);
                done = true;
            }
            else if (blind && waited >= BlindCloseSeconds)
            {
                Log.Info("Injektion nicht prüfbar (Zugriff verweigert) – Launcher wird nach Wartezeit geschlossen.");
                _closeTimer!.Stop();
                Close();
            }
            else if (!wowFound)
            {
                SetStatus("iMorph gestartet – warte auf WoW …", Theme.Ok);
            }
            else
            {
                SetStatus("iMorph gestartet – warte auf Injektion …", Theme.Ok);
            }
        };
        _closeTimer.Start();
    }

    private bool StartInjector()
    {
        SaveFromUi();
        try
        {
            Embedded.EnsureInjector(AppPaths.AppDir);
            if (!File.Exists(Path.Combine(AppPaths.AppDir, "iMorph.dll")))
            {
                SetStatus("iMorph ist noch nicht installiert – bitte Internetverbindung prüfen und den Launcher neu starten.", Theme.Warn);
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
