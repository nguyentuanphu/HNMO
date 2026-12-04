@echo off
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set VCPKG_ROOT=D:\WorkSpace\vcpkg
set PATH=C:\Program Files\CMake\bin;%PATH%;C:\Program Files (x86)\Microsoft Visual Studio\Installer
set L=C:\Users\nguye\AppData\Local\Temp\claude\5533083a9bf48040\34c4851c-81e8-4181-87ff-dcc05345e0fe\scratchpad
cd /d D:\WorkSpace\HNMO-win\client
cmake --preset windows-x64 -DBUILD_TESTING=ON > "%L%\d419-build.log" 2>&1 || exit /b 2
cmake --build --preset windows-x64-release -- -k 0 >> "%L%\d419-build.log" 2>&1 || exit /b 3
set MU_TOOLTIP_SNAPSHOT_UPDATE=1
ctest --test-dir out\build\windows-x64 -C Release -R "\[data\]" --output-on-failure --timeout 300 > "%L%\d419-run.log" 2>&1
echo CTEST EXIT %ERRORLEVEL% >> "%L%\d419-run.log"
set MU_TOOLTIP_SNAPSHOT_UPDATE=
ctest --test-dir out\build\windows-x64 -C Release -R "\[data\]" --output-on-failure --timeout 300 > "%L%\d419-run2.log" 2>&1
echo CTEST EXIT %ERRORLEVEL% >> "%L%\d419-run2.log"
