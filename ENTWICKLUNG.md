# iMorph Launcher – Entwicklung / Betrieb

`iMorph Launcher.exe` sucht beim Start neue iMorph-Dateien in diesem Repo, installiert sie sicher (mit Backup) und startet danach die **unveränderte, original eingebettete `RuniMorph.exe`**. Der Endbenutzer sieht nur den Launcher: keine ZIP, keine Dateien, keine Ordner.

> Hinweis: iMorph (`iMorph.dll`, `RuniMorph.exe`, AddOn) stammt von darklinux (OwnedCore/Discord). Ein öffentliches Repo gibt diese Dateien weiter – vorher dessen Erlaubnis einholen.

## Neue iMorph-Version einspielen

Die Dateien liegen im Ordner `payload/` des Repos:

```
payload/manifest.json      Version + SHA-256 + Größe jeder Datei
payload/iMorph.dll
payload/iMorph/iMorph.lua
payload/iMorph/iMorph.toc
```

Bei jeder neuen iMorph-ZIP: Dateien (ohne `RuniMorph.exe`, die ist im Launcher eingebettet) in `payload/` ersetzen, `manifest.json` mit der neuen Versionsnummer (steht im ZIP-Namen, z. B. `iMorph-1.5.3451.60.1.71139.zip`) und den neuen SHA-256-Werten aktualisieren, committen und pushen. Beim nächsten Start laden alle Launcher die neue Version. Es gibt keine ZIP-Dateien und keine iMorph-Releases.

`manifest.json`:
```json
{ "version": "1.5.3451.60.1.71139",
  "files": [ { "path": "iMorph.dll", "sha256": "…", "size": 349400 }, … ] }
```
Neue Versionen lässt du dir am einfachsten von Claude einspielen (ZIP geben, Dateien + Manifest werden erzeugt).

## Launcher bauen und veröffentlichen

1. **Lokal:** .NET 10 SDK installieren, `build.bat` starten → `dist\iMorph Launcher.exe` (einzelne Datei, keine Runtime nötig).
2. **Über GitHub:** *Actions → Build iMorph Launcher → Run workflow*, im Feld „Release-Tag“ z. B. `launcher-v1.1.0` eintragen (Format `launcher-vX.Y.Z` ist Pflicht). Die fertige `iMorph-Launcher.exe` erscheint unter *Releases*, dort laden sie die Endbenutzer. Ohne Tag entsteht nur ein Artifact. Auch ein gepushter Tag `launcher-v…` löst den Build aus.
3. **Pushen:** `push-to-github.bat` im Projektordner (Git for Windows nötig; Anmeldung über den Browser, kein Token im Projekt).

Das Icon (`Assets/iMorphLauncher.ico`, 16–256 px) ist als Programm-Icon der EXE und als Fenster-Icon eingebunden. Zeigt Windows nach dem Austausch noch das alte Icon, liegt das am Icon-Cache (Explorer neu starten oder Verknüpfung neu anlegen).

`.gitattributes` verhindert, dass Git Zeilenenden in `payload/` oder `Embedded/` verändert – das würde die Prüfsummen ungültig machen.

## Selbstaktualisierung des Launchers

Der Launcher prüft bei der Updateprüfung auch, ob es einen neueren **Launcher** gibt, und ersetzt sich dann selbst:

- Gesucht werden Releases mit Tag **`launcher-vX.Y.Z`**, die das Asset **`iMorph-Launcher.exe`** enthalten (genau das erzeugt der GitHub-Workflow). Die Version im Tag wird beim Build automatisch in die EXE geschrieben (`-p:Version=…`), nur so stimmen Tag und installierte Version überein.
- Ist die Version im Tag höher als die der laufenden EXE, wird die neue geladen und gegen die von GitHub gelieferte SHA-256 des Assets geprüft. Fehlt diese, wird das Release ignoriert.
- Erst danach: laufende EXE → `.old` umbenennen, neue EXE an ihren Platz, neue Instanz starten (`--after-update`), alte beendet sich, die neue löscht `.old`. Bei jedem Fehler wird zurückgerollt.
- Schleifenschutz: Nach einem Update wird nicht erneut geprüft (`--after-update`), und dieselbe Version wird nie zweimal installiert (`LauncherUpdatedTo` in `settings.json`).
- Das läuft immer still, ohne Rückfrage.
- Neue Launcher-Version veröffentlichen: *Actions → Build iMorph Launcher → Run workflow* mit Tag `launcher-v1.2.0` (immer höher als die letzte). Ein falsch benannter Tag bricht den Build ab.
- Gilt erst für Launcher ab dieser Version; ältere EXE-Dateien müssen einmal manuell ersetzt werden.
- **Sicherheit:** Wer in dein Repo Releases veröffentlichen kann, kann damit Programme auf allen Rechnern ausführen. Aktiviere für dein GitHub-Konto unbedingt die Zwei-Faktor-Anmeldung und gib keine Tokens weiter.
- Liegt die EXE in einem geschützten Ordner (z. B. „Programme“), schlägt der Austausch fehl; der Launcher läuft dann mit der alten Version weiter und schreibt es ins Protokoll.

## Bedienung des Launchers

- Start: prüft immer auf Updates (Launcher und iMorph) und installiert sie automatisch ohne Rückfrage. Ist iMorph/WoW noch offen, wartet das Update und der Launcher meldet es kurz im Status; nach dem Beenden genügt ein Klick auf *Nach Updates suchen*.
- Sichtbar für Endbenutzer: Versionsanzeige mit Status, Fortschritt, Protokollfeld und die Buttons *Nach Updates suchen* (sucht und installiert) und *iMorph starten*.
- Nicht in der Oberfläche, aber in `%LocalAppData%\iMorphLauncher\settings.json` änderbar: `GitHubRepo`, `AddonDir` (WoW-AddOn-Ordner statt Arbeitsordner), `AutoLaunch` (true = iMorph direkt nach dem Start/Update starten und Fenster schließen; Umschalttaste beim Start gedrückt halten = Fenster behalten).
- Backups liegen in `%LocalAppData%\iMorphLauncher\backups\` (ein Button zum Wiederherstellen ist für Endbenutzer ausgeblendet).
- `iMorph Launcher.exe --no-check` startet ohne Updateprüfung.
- Ohne Internet oder bei GitHub-Problemen startet iMorph trotzdem mit der vorhandenen Version.
- Beim ersten Start wird iMorph aus dem Repo installiert (Erstinstallation).

Dateien liegen in `%LocalAppData%\iMorphLauncher\` (`app\` = RuniMorph.exe + iMorph.dll, `backups\`, `settings.json`, `updater.log`).

## Versionserkennung

`iMorph.dll` und `RuniMorph.exe` haben keine brauchbare Versionsinfo (FileVersion 1.0.0.0). Die Version steht im `manifest.json`. Installiert erkannt wird sie über den SHA-256 der `iMorph.dll`: bekannte Hashes (1.5.3431…, 1.5.3451…, 1.5.3521.60.1.71139, 1.5.3531.60.1.71309) plus der beim letzten Update vom Launcher gespeicherte Wert.

## Sicherheit

- Download nur über https von `raw.githubusercontent.com`, keine Weiterleitungen, Größenlimits (50 MB je Datei, 100 MB gesamt).
- Jede Datei wird gegen die SHA-256 aus dem Manifest geprüft; bei Abweichung wird nichts installiert.
- Dateipfade im Manifest sind streng eingeschränkt (kein `..`, keine absoluten Pfade).
- Neue `iMorph.dll` muss eine intakte Authenticode-Signatur haben. iMorph signiert selbst (Zertifikat `CN=iMorph`, pro Version neu), Windows kennt das Zertifikat nicht (WinVerifyTrust 0x800B0109). Akzeptiert wird deshalb nur: vertrauenswürdig signiert, oder intakte Signatur von `CN=iMorph`. Unsigniert, manipuliert oder anderer Signierer = Abbruch; ein anderer Signierer als bei der installierten DLL fragt zusätzlich nach. Diese Signatur beweist keine Herkunft (jeder kann `CN=iMorph` erzeugen) – die Echtheit sichert allein das Repo.
- Nichts wird ausgeführt, bevor Download und Prüfungen abgeschlossen sind.
- Kein Update, solange `RuniMorph.exe` läuft oder `iMorph.dll`/`RuniMorph.exe` gesperrt sind (z. B. von WoW).
- Backup vor jedem Update (letzte 10), automatischer Rollback bei Fehlern.
- Eingebettete `RuniMorph.exe` wird vor dem Entpacken gegen den Original-SHA-256 geprüft.
- Keine Zugangsdaten, Tokens oder Cookies im Programm.
- Vertrauensbasis ist das Repo: Wer darin schreiben kann, bestimmt, was installiert wird (die Signaturprüfung der DLL begrenzt das Risiko).

## Grenzen

- Nicht unter Windows kompiliert/getestet (nur statisch geprüft). Ob `RuniMorph.exe` aus dem Arbeitsordner wie gewohnt injiziert, muss ein Test mit WoW zeigen.
- `raw.githubusercontent.com` wird bis zu ca. 5 Minuten zwischengespeichert; neue Versionen erscheinen also leicht verzögert.
- Virenscanner können ein Programm, das eine eingebettete EXE entpackt und startet, fälschlich melden (keine Code-Signatur).
