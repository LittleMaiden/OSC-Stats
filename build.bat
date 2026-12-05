@echo off
rem Builds the SteamVR driver and OscStats.exe (.NET Framework).
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set "DRIVER=native\oscstats-driver"
set "DRIVER_BUILD=%DRIVER%\build-release"
set "CMAKE=cmake.exe"
where /q cmake.exe
if errorlevel 1 (
  for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -find Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe`) do set "CMAKE=%%i"
)
"%CMAKE%" -S "%DRIVER%" -B "%DRIVER_BUILD%" -A x64
if errorlevel 1 exit /b 1
"%CMAKE%" --build "%DRIVER_BUILD%" --config Release
if errorlevel 1 exit /b 1
"%CMAKE%" --install "%DRIVER_BUILD%" --config Release --prefix "%DRIVER_BUILD%\payload"
if errorlevel 1 exit /b 1

rem Windows OCR (WinRT) references, used to read Virtual Desktop's latency
set WM=%WINDIR%\System32\WinMetadata
set FACADE=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1\Facades\System.Runtime.dll
if not exist "%FACADE%" set FACADE=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\System.Runtime.dll
set WINRUNTIME=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.7.1\Facades\System.Runtime.InteropServices.WindowsRuntime.dll
if not exist "%WINRUNTIME%" set WINRUNTIME=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\System.Runtime.InteropServices.WindowsRuntime.dll
rem Some Windows installs have the .NET Framework runtime but not its developer reference pack.
if not exist "%FACADE%" set FACADE=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.dll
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
  /r:System.Web.Extensions.dll /r:System.Net.Http.dll /r:System.Security.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Management.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "/r:%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\PresentationCore.dll" "/r:%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" /r:System.Xaml.dll ^
  "/r:%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationClient.dll" "/r:%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationTypes.dll" ^
  "/r:%FACADE%" "/r:%WINRUNTIME%" "/r:%WM%\Windows.Foundation.winmd" "/r:%WM%\Windows.Graphics.winmd" "/r:%WM%\Windows.Media.winmd" ^
  "/r:%WM%\Windows.Storage.winmd" "/r:%WM%\Windows.Globalization.winmd" "/r:%WM%\Windows.Security.winmd" ^
  /resource:src\openvr_api.dll,OscStats.openvr_api.dll /resource:OSCStats.ico,OscStats.app.ico /resource:actions.json,OscStats.actions.json ^
  /resource:oscstats.vrmanifest,OscStats.oscstats.vrmanifest ^
  /resource:src\discord-symbol.png,OscStats.discord-symbol.png ^
  /resource:OSCStats.ico,OscStats.Package.OSCStats.ico /resource:OSCStats.png,OscStats.Package.OSCStats.png ^
  /resource:README.md,OscStats.Package.README.md /resource:LICENSE,OscStats.Package.LICENSE /resource:THIRD_PARTY_NOTICES.txt,OscStats.Package.THIRD_PARTY_NOTICES.txt ^
  "/resource:Run as admin (desktop FPS).bat,OscStats.Package.Run as admin (desktop FPS).bat" ^
  /resource:"%DRIVER_BUILD%\payload\bin\win64\driver_oscstats.dll",OscStats.driver.driver_oscstats.dll ^
  /resource:"%DRIVER_BUILD%\payload\driver.vrdrivermanifest",OscStats.driver.driver.vrdrivermanifest ^
  /resource:bindings\oculus_touch.json,OscStats.bindings.oculus_touch.json /resource:bindings\knuckles.json,OscStats.bindings.knuckles.json ^
  /resource:bindings\vive_controller.json,OscStats.bindings.vive_controller.json /resource:bindings\holographic_controller.json,OscStats.bindings.holographic_controller.json ^
  /resource:bindings\hpmotioncontroller.json,OscStats.bindings.hpmotioncontroller.json /resource:bindings\vd_hand_controller.json,OscStats.bindings.vd_hand_controller.json ^
  /resource:bindings\pico_controller.json,OscStats.bindings.pico_controller.json /resource:bindings\frame_controller.json,OscStats.bindings.frame_controller.json ^
  src\Program.cs src\AppMaintenance.cs src\Engine.cs src\Core.cs src\ConfigStore.cs src\Stats.cs src\VrOverlay.cs src\VrKeyboardWindow.cs ^
src\UiControls.cs src\DecisionPopup.cs src\MainForm.cs src\LhmSetup.cs src\ChatGuard.cs src\VdOcr.cs src\WindowCapture.cs src\VrDashboard.cs src\VrDesktop.cs src\DesktopCapture.cs src\VrKeyboard.cs src\OverlayTexture.cs src\NowPlaying.cs src\TwitchStreaming.cs src\TwitchChatDisplay.cs src\Hotkeys.cs src\VrcVideo.cs src\Discord.cs src\DiscordPopups.cs src\DiscordRpcPopups.cs src\PhoneNotifications.cs src\RichPresence.cs src\PopupMedia.cs src\Devices.cs src\Updater.cs src\Tracking.cs src\Calibration.cs src\Chat.cs src\Playspace.cs src\SpaceDragDriver.cs src\SteamVrDriverInstall.cs src\Vrc.cs src\VrcOscQuery.cs src\VrGames.cs src\VrcAutomation.cs src\WindowsClipboard.cs src\PanelPointer.cs src\openvr_api.cs
if errorlevel 1 ( echo BUILD FAILED & pause & exit /b 1 )

if not exist openvr_api.dll copy /y src\openvr_api.dll . >nul
echo Built OscStats.exe

rem Fresh install zip (overwritten every build): the app and its SteamVR files, no personal config.json
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$stage = Join-Path (Resolve-Path -LiteralPath $env:TEMP).Path ('oscstats_zip_' + [guid]::NewGuid()); $s = Join-Path $stage 'OSC Stats'; $ErrorActionPreference = 'Stop'; try { New-Item -ItemType Directory $s -Force | Out-Null;" ^
  "foreach ($f in 'OscStats.exe','OSCStats.ico','OSCStats.png','openvr_api.dll','oscstats.vrmanifest','README.md','LICENSE','THIRD_PARTY_NOTICES.txt','Run as admin (desktop FPS).bat') { Copy-Item -LiteralPath $f $s };" ^
  "Compress-Archive -Path $s -DestinationPath 'OSC Stats.zip' -Force } finally { if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force } }"
if errorlevel 1 ( echo ZIP FAILED & exit /b 1 ) else ( echo Updated OSC Stats.zip )

rem Per-user installer: embeds the fresh-install zip and installs to %%LOCALAPPDATA%%\OSC Stats.
"%CSC%" /nologo /optimize+ /platform:x64 /target:winexe /out:"OSC Stats Setup.exe" /win32icon:OSCStats.ico /nowarn:1701 ^
  /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  /resource:"OSC Stats.zip",OscStats.Payload.zip /resource:OSCStats.ico,OscStats.SetupIcon.ico src\Installer.cs src\DecisionPopup.cs
if errorlevel 1 ( echo INSTALLER BUILD FAILED & pause & exit /b 1 )
echo Built OSC Stats Setup.exe
