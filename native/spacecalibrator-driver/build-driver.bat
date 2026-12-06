@echo off
rem Builds the Space Calibrator driver that OSC Stats installs (01spacecalibrator\bin\win64\driver_01spacecalibrator.dll).
rem Needs Visual Studio Build Tools (C++). The DLL is committed, so OSC Stats' build.bat doesn't need this.
setlocal
cd /d "%~dp0"
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
if not defined VS ( echo Visual Studio C++ build tools not found & exit /b 1 )
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cmake -S . -B build -G "NMake Makefiles" -DCMAKE_BUILD_TYPE=Release || exit /b 1
cmake --build build || exit /b 1
if not exist 01spacecalibrator\bin\win64 mkdir 01spacecalibrator\bin\win64
copy /y build\driver_01spacecalibrator.dll 01spacecalibrator\bin\win64\ >nul || exit /b 1
echo Built 01spacecalibrator\bin\win64\driver_01spacecalibrator.dll
