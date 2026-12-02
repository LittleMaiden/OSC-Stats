@echo off
rem Builds OscStats.exe with the C# compiler that ships with Windows (.NET Framework 4).
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
rem Windows OCR (WinRT) references, used to read Virtual Desktop's latency
set WM=%WINDIR%\System32\WinMetadata
set FACADE=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1\Facades\System.Runtime.dll
if not exist "%FACADE%" set FACADE=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\System.Runtime.dll
set SPEECH=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1\System.Speech.dll
if not exist "%SPEECH%" set SPEECH=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\System.Speech.dll
set WINRUNTIME=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1\Facades\System.Runtime.InteropServices.WindowsRuntime.dll
if not exist "%WINRUNTIME%" set WINRUNTIME=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\System.Runtime.InteropServices.WindowsRuntime.dll
rem Some Windows installs have the .NET Framework runtime but not its developer reference pack.
if not exist "%FACADE%" set FACADE=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.dll
if not exist "%SPEECH%" set SPEECH=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\System.Speech.dll
if not exist "%WINRUNTIME%" set WINRUNTIME=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.InteropServices.WindowsRuntime.dll

rem openvr_api.dll is built into the exe (and written next to it at startup if missing)
if not exist src\openvr_api.dll (
  if exist openvr_api.dll ( copy /y openvr_api.dll src\ >nul ) else (
    copy /y "C:\Program Files (x86)\Steam\steamapps\common\SteamVR\bin\win64\openvr_api.dll" src\ >nul )
)
if not exist src\openvr_api.dll ( echo openvr_api.dll not found - install SteamVR & pause & exit /b 1 )

rem A real native multi-size icon is required for Explorer and the Windows taskbar.
powershell -NoProfile -ExecutionPolicy Bypass -File src\make-icon.ps1 OSCStats.ico OSCStats.png
if errorlevel 1 ( echo ICON BUILD FAILED & pause & exit /b 1 )

"%CSC%" /nologo /optimize+ /platform:x64 /target:winexe /out:OscStats.exe /win32icon:OSCStats.ico /nowarn:1701 ^
  /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Management.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "/r:%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll" "/r:%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" /r:System.Xaml.dll ^
  "/r:%FACADE%" "/r:%SPEECH%" "/r:%WINRUNTIME%" "/r:%WM%\Windows.Foundation.winmd" "/r:%WM%\Windows.Graphics.winmd" "/r:%WM%\Windows.Media.winmd" ^
  "/r:%WM%\Windows.Storage.winmd" "/r:%WM%\Windows.Globalization.winmd" "/r:%WM%\Windows.Security.winmd" ^
  /resource:src\openvr_api.dll,OscStats.openvr_api.dll /resource:OSCStats.ico,OscStats.app.ico /resource:actions.json,OscStats.actions.json ^
  /resource:oscstats.vrmanifest,OscStats.oscstats.vrmanifest ^
  /resource:bindings\oculus_touch.json,OscStats.bindings.oculus_touch.json /resource:bindings\knuckles.json,OscStats.bindings.knuckles.json ^
  /resource:bindings\vive_controller.json,OscStats.bindings.vive_controller.json /resource:bindings\holographic_controller.json,OscStats.bindings.holographic_controller.json ^
  /resource:bindings\hpmotioncontroller.json,OscStats.bindings.hpmotioncontroller.json /resource:bindings\vd_hand_controller.json,OscStats.bindings.vd_hand_controller.json ^
  src\Program.cs src\Engine.cs src\Core.cs src\ConfigStore.cs src\Stats.cs src\VrOverlay.cs ^
  src\UiControls.cs src\MainForm.cs src\LhmSetup.cs src\ChatGuard.cs src\VdOcr.cs src\WindowCapture.cs src\VrDashboard.cs src\OverlayTexture.cs src\NowPlaying.cs src\Hotkeys.cs src\VrcVideo.cs src\Discord.cs src\DiscordPopups.cs src\RichPresence.cs src\PopupMedia.cs src\Devices.cs src\Updater.cs src\Tracking.cs src\Calibration.cs src\Speech.cs src\Mic.cs src\Playspace.cs src\Vrc.cs src\openvr_api.cs
if errorlevel 1 ( echo BUILD FAILED & pause & exit /b 1 )

if not exist openvr_api.dll copy /y src\openvr_api.dll . >nul
echo Built OscStats.exe

rem Fresh install zip (overwritten every build): the app and its SteamVR files, no personal config.json
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$s = Join-Path $env:TEMP 'oscstats_zip\OSC Stats'; Remove-Item (Split-Path $s) -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $s -Force | Out-Null;" ^
  "foreach ($f in 'OscStats.exe','OSCStats.ico','OSCStats.png','openvr_api.dll','actions.json','oscstats.vrmanifest','README.md','LICENSE','THIRD_PARTY_NOTICES.txt','Run as admin (desktop FPS).bat') { Copy-Item -LiteralPath $f $s }; Copy-Item -LiteralPath 'bindings' $s -Recurse;" ^
  "Compress-Archive -Path $s -DestinationPath 'OSC Stats.zip' -Force; Remove-Item (Split-Path $s) -Recurse -Force"
if errorlevel 1 ( echo ZIP FAILED ) else ( echo Updated OSC Stats.zip )

rem Per-user installer: embeds the fresh-install zip and installs to %%LOCALAPPDATA%%\OSC Stats.
"%CSC%" /nologo /optimize+ /platform:x64 /target:winexe /out:"OSC Stats Setup.exe" /win32icon:OSCStats.ico /nowarn:1701 ^
  /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  /resource:"OSC Stats.zip",OscStats.Payload.zip /resource:OSCStats.ico,OscStats.SetupIcon.ico src\Installer.cs
if errorlevel 1 ( echo INSTALLER BUILD FAILED & pause & exit /b 1 )
echo Built OSC Stats Setup.exe
