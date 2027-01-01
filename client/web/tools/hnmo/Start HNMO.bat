@echo off
rem Starts HNMO: the save game database, the game server with its admin panel,
rem and the web game (no browser opens automatically).
rem Silent mode (tray icon, no console window) by default.
rem Visible console window: pass /window (or --window / /console), set HNMO_WINDOW=1,
rem or set "ConsoleWindow": true in save\hnmo-settings.json.
rem No blocks in brackets: a folder like "HNMO (1)" would end them early.
cd /d "%~dp0"
rem Host account commands for a computer without a browser (HNMO must be running):
rem   "Start HNMO.bat" --create-admin --email you@example.com --server-name "My Server" [--name admin]
rem   "Start HNMO.bat" --reset-admin-password [--name admin]
rem Before you install an HNMO older than 1.0.9 (HNMO must be running): puts the Season 6.3 data back where it looks for it.
rem   "Start HNMO.bat" --move-world-data-back
if /i "%~1"=="--create-admin" goto :hostaccount
if /i "%~1"=="--reset-admin-password" goto :hostaccount
if /i "%~1"=="--move-world-data-back" goto :hostaccount

rem A zip downloaded from the internet marks every file it holds ("Mark of the Web"): Windows then checks each
rem program and slows the first start a lot. When the marker is there, take it off (once; the save folder is not touched).
if defined HNMO_UNBLOCKED goto :unblocked
if not exist "web\HNMO.dll" goto :unblocked
more < "web\HNMO.dll:Zone.Identifier" >nul 2>nul
if errorlevel 1 goto :unblocked
echo [--------------------]   0%%  Preparing the HNMO files (done once, a minute at most)...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='SilentlyContinue'; $save = Join-Path (Get-Location) 'save'; Get-ChildItem -Recurse -File -Force | Where-Object { -not $_.FullName.StartsWith($save, [System.StringComparison]::OrdinalIgnoreCase) } | Unblock-File" >nul 2>nul
:unblocked
set "HNMO_UNBLOCKED=1"
rem A problem at start (still in the zip, no game data) is shown in the window, which stays open.
if not exist "web\HNMO.dll" if not exist "web\HNMO.exe" goto :window
if not exist "Data\Monsters" if not exist "Data\packs" goto :window
if /i "%~1"=="/window" goto :window
if /i "%~1"=="--window" goto :window
if /i "%~1"=="/console" goto :window
if /i "%~1"=="--console" goto :window
if /i "%~1"=="-window" goto :window
if /i "%~1"=="--foreground" goto :window
if defined HNMO_WINDOW goto :window
if defined HNMO_CONSOLE goto :window
if exist "save\hnmo-settings.json" findstr /I /R /C:"\"ConsoleWindow\"[ ]*:[ ]*true" "save\hnmo-settings.json" >nul 2>nul && goto :window
if exist "launcher\Start HNMO.exe" goto :starttray
if not exist "launcher\start-hidden.vbs" goto :window
start "" wscript.exe //nologo "%~dp0launcher\start-hidden.vbs"
exit /b
:starttray
start "" "%~dp0launcher\Start HNMO.exe"
exit /b
:window
if defined HNMO_WINDOW goto :start
set "HNMO_WINDOW=1"
cmd /k call "%~f0" /window
exit /b
:start
title HNMO - close this window to stop the game
cd /d "%~dp0"
echo HNMO is starting. Please wait: the first start creates the save game database and can take
echo several minutes (later starts take about a minute). This window will show each step; keep it open.
echo A bar with a percentage shows how far the start is. When it reaches 100%%, the last lines
echo name the address to open (first start opens the sign-up page; press O to open the admin panel).
echo.
if not exist "web\HNMO.dll" if not exist "web\HNMO.exe" goto :notunzipped
if not exist "Data\Monsters" if not exist "Data\packs" goto :nodata
cd web
if exist "..\runtime\win-x64\dotnet.exe" goto :portable
HNMO.exe
goto :stopped
:portable
set "DOTNET_ROOT=%~dp0runtime\win-x64"
"..\runtime\win-x64\dotnet.exe" HNMO.dll
:stopped
echo.
echo HNMO has stopped. If it stopped by itself, the lines above say why
echo (the logs are in the "save\logs" folder). You can close this window.
goto :eof
:hostaccount
cd /d "%~dp0web"
if exist "..\runtime\win-x64\dotnet.exe" goto :hostaccountportable
HNMO.exe %*
exit /b
:hostaccountportable
set "DOTNET_ROOT=%~dp0runtime\win-x64"
"..\runtime\win-x64\dotnet.exe" HNMO.dll %*
exit /b
:notunzipped
echo HNMO can't start from inside the zip file.
echo Right-click HNMO.zip, choose "Extract All...", then open the extracted HNMO folder
echo and double-click "Start HNMO.bat" there.
goto :eof
:nodata
echo The game data is missing. Copy the Data folder of the game into "%~dp0Data".
goto :eof
