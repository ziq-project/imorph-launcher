@echo off
rem Baut "iMorph Launcher.exe" als einzelne, eigenstaendige Datei (Windows x64).
rem Voraussetzung: .NET 10 SDK  (https://dotnet.microsoft.com/download)
cd /d "%~dp0"
dotnet --version >nul 2>&1 || (echo .NET SDK nicht gefunden. Bitte .NET 10 SDK installieren. & pause & exit /b 1)
dotnet publish iMorphLauncher.csproj -c Release -o dist
if errorlevel 1 (echo Build fehlgeschlagen. & pause & exit /b 1)
echo.
echo Fertig: dist\iMorph Launcher.exe
pause
