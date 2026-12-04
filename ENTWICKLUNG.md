# iMorph Launcher – Entwicklung / Betrieb

Ein Programm statt zwei: `iMorph Launcher.exe` sucht beim Start ein neueres iMorph-Release auf GitHub, installiert es sicher (mit Backup) und startet danach die **unveränderte, original eingebettete `RuniMorph.exe`**. Der Endbenutzer sieht nur den Launcher.

> Hinweis: iMorph (`iMorph.dll`, `RuniMorph.exe`) stammt von darklinux (OwnedCore/Discord). Wer beides öffentlich weitergibt, sollte vorher dessen Erlaubnis einholen.

## Bauen und veröffentlichen

1. **Bauen:** .NET 10 SDK installieren, `build.bat` starten → `dist\iMorph Launcher.exe` (eine einzelne Datei, keine Runtime nötig).
   Alternativ baut GitHub die EXE selbst (kein .NET auf deinem Rechner nötig): *Actions → Build iMorph Launcher → Run workflow*, im Feld „Release-Tag“ z. B. `launcher-v1.0.0` eintragen. Die fertige `iMorph-Launcher.exe` erscheint danach unter *Releases* (als Vorabversion, damit sie die iMorph-Updates nicht verdeckt). Ohne Tag entsteht nur ein Artifact. Auch ein gepushter Tag `launcher-v…` löst den Build aus.
2. **Zu GitHub pushen:** `push-to-github.bat` im Projektordner (Git for Windows nötig; Anmeldung über den Browser, kein Token im Projekt).

## Update-Quelle einrichten (einmalig pro iMorph-Version)

Der Launcher liest das **neueste Release** von `ziq-project/imorph-launcher` (öffentlich, ohne Login):

1. Im Repo: *Releases → Draft a new release*.
2. Tag z. B. `v1.5.3451.60.1.71139`.
3. Die originale ZIP anhängen. **Der Dateiname muss die Version enthalten**, z. B. `iMorph-1.5.3451.60.1.71139.zip` (aus dem Namen liest der Launcher die Version).
4. Veröffentlichen. GitHub zeigt für das Asset automatisch eine SHA-256 an; der Launcher erzwingt sie nach dem Download. Alternativ eine Datei `SHA256SUMS` mit anhängen.

Launcher-Builds aus dem Workflow (Tag `launcher-v…`) werden als *Vorabversion* veröffentlicht und stören deshalb die iMorph-Updates nicht.

## Bedienung

- Start: prüft (Standard) auf Updates und installiert sie ohne Rückfrage, **nur wenn das Release eine SHA-256 hat**; sonst Rückfrage bzw. manuell.
- Haken in der Oberfläche: *Beim Start nach Updates suchen*, *Updates ohne Rückfrage installieren*, *iMorph automatisch starten* (Umschalttaste beim Start gedrückt halten = Fenster behalten).
- `iMorph Launcher.exe --no-check` startet ohne Updateprüfung.
- Buttons: Nach Updates suchen · Update installieren · iMorph starten · Backup wiederherstellen · Discord öffnen · ZIP manuell wählen.
- Ohne Internet oder bei GitHub-Problemen startet iMorph trotzdem mit der vorhandenen Version.
- Beim ersten Start wird iMorph aus dem neuesten Release installiert (Erstinstallation).

Dateien liegen in `%LocalAppData%\iMorphLauncher\` (`app\` = RuniMorph.exe + iMorph.dll, `backups\`, `settings.json`, `updater.log`).

## Versionserkennung

`iMorph.dll` und `RuniMorph.exe` haben keine brauchbare Versionsinfo (FileVersion 1.0.0.0). Die Version steht im ZIP-Namen. Installiert erkannt wird sie über den SHA-256 der `iMorph.dll`: bekannte Hashes (1.5.3431.60.1.71037, 1.5.3451.60.1.71139) plus der beim letzten Update vom Launcher selbst gespeicherte Wert.

## Sicherheit

- Nichts wird ausgeführt, bevor Download, SHA-256-Prüfung und Signaturprüfung abgeschlossen sind.
- Download nur über https von github.com (Weiterleitungen werden Host für Host geprüft), max. 100 MB.
- Neue `iMorph.dll` braucht gültige Authenticode-Signatur (WinVerifyTrust); anderer Signaturgeber als bisher = Warnung mit Rückfrage.
- ZIP-Schutz: Path-Traversal, max. 500 Einträge, max. 200 MB entpackt.
- Kein Update, solange `RuniMorph.exe` läuft oder `iMorph.dll`/`RuniMorph.exe` gesperrt sind (z. B. von WoW).
- Backup vor jedem Update (letzte 10), automatischer Rollback bei Fehlern.
- Eingebettete `RuniMorph.exe` wird vor dem Entpacken gegen den Original-SHA-256 geprüft.
- Keine Zugangsdaten, Tokens oder Cookies im Programm.

## Grenzen

- Nicht unter Windows kompiliert/getestet (nur statisch geprüft). Ob `RuniMorph.exe` aus dem Arbeitsordner wie gewohnt injiziert, muss ein Test mit WoW zeigen.
- GitHub ohne Login: ca. 60 Abfragen pro Stunde und IP.
- Virenscanner können ein Programm, das eine eingebettete EXE entpackt und startet, fälschlich melden (keine Code-Signatur).
