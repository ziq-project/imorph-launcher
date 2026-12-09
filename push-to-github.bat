@echo off
rem Legt im aktuellen Ordner ein Git-Repo an und pusht nach GitHub.
rem Die Anmeldung erledigt Git for Windows selbst (Browser-Login). Es werden keine Tokens gespeichert.
cd /d "%~dp0"
where git >nul 2>&1 || (echo Git fehlt. Bitte "Git for Windows" installieren: https://git-scm.com/download/win & pause & exit /b 1)
if not exist ".git" git init -b main
git remote get-url origin >nul 2>&1 || git remote add origin https://github.com/ziq-project/imorph-launcher.git
git config user.name >nul 2>&1 || git config user.name "ziq-project"
git config user.email >nul 2>&1 || git config user.email "ziq-project@users.noreply.github.com"
git add -A
git commit -m "iMorph Launcher"
git pull --rebase -X theirs origin main
git push -u origin main
echo.
echo Fertig. Bei Fehlern bitte die Meldung oben ansehen.
pause
