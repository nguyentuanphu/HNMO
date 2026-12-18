@echo off
setlocal
if "%VS_VCVARS64%"=="" set "VS_VCVARS64=%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat"
if "%VCPKG_ROOT%"=="" (echo ERROR: set VCPKG_ROOT>&2 & exit /b 1)
if "%CLIENT_DIR%"=="" set "CLIENT_DIR=%~dp0..\..\..\client"
if "%LOG_DIR%"=="" set "LOG_DIR=%TEMP%\hnmo-d419"
if not exist "%LOG_DIR%" mkdir "%LOG_DIR%"
call "%VS_VCVARS64%" >nul || exit /b 1
if not "%CMAKE_BIN%"=="" set "PATH=%CMAKE_BIN%;%PATH%"
if not "%VS_INSTALLER_DIR%"=="" set "PATH=%PATH%;%VS_INSTALLER_DIR%"
cd /d "%CLIENT_DIR%" || exit /b 1
cmake --preset windows-x64 -DBUILD_TESTING=ON > "%LOG_DIR%\d419-build.log" 2>&1 || exit /b 2
cmake --build --preset windows-x64-release -- -k 0 >> "%LOG_DIR%\d419-build.log" 2>&1 || exit /b 3
set MU_TOOLTIP_SNAPSHOT_UPDATE=1
ctest --test-dir out\build\windows-x64 -C Release -R "\[data\]" --output-on-failure --timeout 300 > "%LOG_DIR%\d419-run.log" 2>&1
echo CTEST EXIT %ERRORLEVEL% >> "%LOG_DIR%\d419-run.log"
set MU_TOOLTIP_SNAPSHOT_UPDATE=
ctest --test-dir out\build\windows-x64 -C Release -R "\[data\]" --output-on-failure --timeout 300 > "%LOG_DIR%\d419-run2.log" 2>&1
echo CTEST EXIT %ERRORLEVEL% >> "%LOG_DIR%\d419-run2.log"
