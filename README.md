# OSC Stats

A VRChat companion for Windows. It shows your **fps**, hardware stats and what you're doing in the VRChat chatbox, in a SteamVR overlay, or both. It also brings Discord controls and popups, your SteamVR devices' battery, tracking smoothing and calibration, playspace tools, and speech-to-text with translation into VR. Everything is set up in one settings window.

## Features

- **Chatbox and overlay stats.** Each line can be turned on or off, renamed, reordered and sent to the chatbox, the overlay or both:
  - **FPS:** VRChat FPS (SteamVR in VR, desktop via ETW), frame time, averages, SteamVR fps and reprojection
  - **Hardware:** CPU and GPU (load, temperature, power, short model names), RAM and VRAM. Any sensor can come from LibreHardwareMonitor.
  - **VRChat:** VRChat's own CPU, GPU, RAM and VRAM use, time in VRChat, and the current world with instance type, region and players / max
  - **Now playing:** Spotify, YouTube, SoundCloud, TIDAL and other music apps, plus the title of the video playing in VRChat's video player
  - **Virtual Desktop latency** (optional), the clock, and your own custom lines
  - **Your own messages come first:** stats pause while you type in the chatbox
- **SteamVR overlay:** on your head or either hand, with sliders for position, rotation and size. It can fit to its text, is automatically invisible from behind, and the hand positions can be kept mirrored.
- **In VR:**
  - a themed, icon-only startup splash on SteamVR connection, fading in and out over 3 seconds
  - an OSC Stats panel in the SteamVR dashboard
  - SteamVR keybinds for every action
  - an option to start with SteamVR
- **Discord:**
  - mute, deafen and push-to-talk from your controllers (auto push-to-talk in VR)
  - Discord **message and call popups in VR** through Vesktop's XSOverlay add-on, without needing XSOverlay. Popups show profile pictures, emoji and custom emotes, and their position is adjustable.
  - When media changes, an OVR Toolkit-style **now-playing popup** briefly shows its album art, title, artist and player in the same adjustable popup position.
  - **Rich Presence** with your world, instance and fps
- **Devices and battery:** the battery of your headset and every controller and tracker (no limit), on a **wrist-watch overlay** (left or right hand) with **low-battery popups** at a % you choose (5–25%). Rename or hide each device from desktop or VR; the overlay stays hidden when no enabled device has battery data.
- **Tracking:**
  - **Smooth tracking** for the headset, controllers and trackers (three live sliders, using the OpenVR-SmoothTracking driver)
  - **Space calibration** built in, for mixing tracking systems (like Lighthouse trackers with a Quest). It can run **continuously**, check every few seconds, and **recalibrate on its own** when it drifts too far.
  - **Hides the calibration tracker** from VRChat and other games, so it can't be picked in full-body calibration
  - **Tracking Estimation** estimates where trackers move while tracking is lost, instead of letting them freeze or fly off, with a **strength** slider
- **Playspace** (like OVR Advanced Settings, made from scratch):
  - **space drag** with a sensitivity slider (up to 12×), and **reset**
  - **gravity** with a strength slider, a **height adjustment** in meters (up or down), and a **bed height** for lying in bed
  - **fix floor**, **height calibration** (controller on the floor, stand up straight), **hide the boundary**, and **mark the center** of your playspace
- **Chat:**
  - **speech to text** into the chatbox using Microsoft online speech recognition (with a Windows offline fallback), with a mic dropdown in the window and in VR and a typing bubble
  - **offline accuracy** tools: mic auto gain, an accuracy filter, your own words and phrases, and Windows voice training
  - a **translator** (MyMemory for free, DeepL or LibreTranslate) with 32 languages
  - a **transcript** of the session
  - **rotating chatbox status messages**
- **VRChat:**
  - **crash relaunch** straight back into the instance you were in (VR or desktop, like before)
  - **avatar height** (eye height) from VRChat's OSC, as a stat card too, and a native scaling slider from 0.05–10.00 metres in 0.01 m steps
  - **auto invite**: pick friends from a searchable desktop list or the scrollable VR dropdown with check marks; they're invited as soon as they request one. Optional reply message for everyone else, and accepting invites from the list (VRChat login with 2FA)
- **Your colors:** pick the accent, background, panel and text colors for the window and the VR panel.
- **Every tab in VR:** the SteamVR dashboard panel has the same 9 tabs as the window.
- **Updates:** automatically checks this repo's Releases and opens the same Accept / Decline prompt on desktop and in the SteamVR dashboard. Your settings are always kept.

## Screenshots

### Desktop window

| | |
|---|---|
| ![Stats](screenshots/desktop-1-stats.png) | ![Overlay](screenshots/desktop-2-overlay.png) |
| **Stats** | **Overlay** |
| ![Devices](screenshots/desktop-3-devices.png) | ![Tracking](screenshots/desktop-4-tracking.png) |
| **Devices** | **Tracking** |
| ![Playspace](screenshots/desktop-5-playspace.png) | ![Chat](screenshots/desktop-6-chat.png) |
| **Playspace** | **Chat** |
| ![VRChat](screenshots/desktop-7-vrchat.png) | ![Discord](screenshots/desktop-8-discord.png) |
| **VRChat** | **Discord** |
| ![Options](screenshots/desktop-9-options.png) | |
| **Options** | |

### SteamVR dashboard panel

| | |
|---|---|
| ![Stats](screenshots/vr-1-stats.png) | ![Overlay](screenshots/vr-2-overlay.png) |
| **STATS** | **OVERLAY** |
| ![Devices](screenshots/vr-3-devices.png) | ![Tracking](screenshots/vr-4-tracking.png) |
| **DEVICES** | **TRACKING** |
| ![Playspace](screenshots/vr-5-playspace.png) | ![Chat](screenshots/vr-6-chat.png) |
| **PLAYSPACE** | **CHAT** |
| ![VRChat](screenshots/vr-7-vrchat.png) | ![Discord](screenshots/vr-8-discord.png) |
| **VRCHAT** | **DISCORD** |
| ![Options](screenshots/vr-9-options.png) | |
| **OPTIONS** | |

## Download

Get the latest **zip** from [Releases](https://github.com/LittleMaiden/OSC-Stats/releases), unzip it anywhere and run `OscStats.exe`. Windows 10/11 with .NET Framework 4.7 or newer is needed, and that's built into Windows. SteamVR and LibreHardwareMonitor are optional.

## Start

1. In VRChat, turn OSC on: Action Menu → Options → OSC → Enabled.
2. Run `OscStats.exe`. The window opens, and the app keeps running in the system tray when you close it with the window's X.
   To quit for real, use any of these:
   - **✕ Quit** in the window's top bar
   - right-click the tray icon → **Quit OSC Stats**
   - **✕ Close OSC Stats** in the SteamVR dashboard panel (click it twice)

   On quitting, the chatbox is cleared. The app waits about 1.5 s after the last stats message so VRChat doesn't drop the clear. That's the only time OSC Stats empties it, besides turning **Send to VRChat** off. Pausing for chatting or switching to overlay-only leaves whatever is in the chatbox alone, and VRChat hides it on its own.
3. For desktop-mode FPS, click **Restart as administrator** in the window.

**Building from source:** close the app and run `build.bat`. Nothing needs installing; it uses the C# compiler built into Windows. Each build also makes **`OSC Stats.zip`**, a fresh install package without a personal `config.json`, for a GitHub release. Bump the version in `src\Program.cs` first.

`OscStats.exe` is all you need to copy. On startup it creates any missing files next to itself: `openvr_api.dll`, `actions.json` and `oscstats.vrmanifest` are built into the exe, and `config.json` gets default settings. It also offers to install LibreHardwareMonitor if it isn't there.

## In VR

- **Dashboard panel:** open the SteamVR dashboard and click the **OSC Stats** icon in the apps bar at the bottom. It has a tab for each tab of the window, used with your controller laser, in your colors:
  - **STATS:** send to the chatbox, Chatbox / Overlay / Both, pause stats, the chatbox preview, and each stat on or off
  - **OVERLAY:** show the stats overlay, Head / L hand / R hand, fit to text, opacity and size − / +, and what the overlay shows. It is always invisible from behind.
  - **DEVICES:** every device's battery with a per-device switch, plus the battery overlay switch, wrist (left / right), low-battery popup and its % − / +
  - **CHAT:** speech to text (listen, the **MIC** dropdown, send to chatbox, translate, target language), what you're saying and the last lines, the chatbox status messages, and the speech accuracy filter
  - **TRACKING:** the smoothing sliders with **Reset 10 / 10 / 30**, **Tracking Estimation** and its explanation/strength slider, and the space calibration controls: **CHANGE** devices, **CALIBRATE (15 S)**, switches, **CHECK** / **LIMIT**, and **CLEAR CALIBRATION** (click twice)
  - **PLAYSPACE:** space drag and sensitivity, gravity and strength, **RESET SPACE**, **FIX FLOOR**, **CALIBRATE HEIGHT**, calibrated-height 0.01 m slider (manual when automatic height calibration is off), **Bed Height** and **MEASURE**, hide the boundary and mark the center
  - **VRCHAT:** crash relaunch and **REJOIN LAST INSTANCE**, avatar height with the **height slider**, and auto invite / reply / accept invites
  - **DISCORD:** **MUTE** / **DEAFEN**, the Push-to-talk switch controlling Discord RPC mode, auto push-to-talk in VR, Discord popups, custom emotes, Rich Presence, and a test popup
  - **OPTIONS:** start with SteamVR, **Automatic updates** with an explanation and **Check for updates now**, SteamVR keybinds, version, and the accent color wheel

  Changes made in VR are saved and show in the desktop window too.
- **Start with SteamVR:** this switch (on the Overlay tab, or in the panel) is the same setting as SteamVR Settings → Startup / Shutdown → **Choose startup overlay apps** → OSC Stats. Changing it in either place updates the other.
  - When SteamVR starts OSC Stats, it goes straight to the tray without opening a window.

## The window

- **Stats**: one card per stat (FPS, CPU, GPU, RAM, VRAM, VRChat, SteamVR, music, instance, video, avatar height, status message, Clock, plus your own custom lines).
  - The switch turns a stat on or off.
  - The **CHATBOX** / **OVERLAY** pills choose where it appears.
  - Per-module **CHATBOX** pills default off on a fresh install, so the user chooses exactly what VRChat receives.
  - **▲ ▼** change the order.
  - **CUSTOMIZE** lets you set a custom name, the chatbox line and a separate overlay line. Click a `{placeholder}` chip to insert it.
  - The top card picks the output: Chatbox, Overlay or Both.
- **Overlay**: visibility, default position (head, left hand, right hand), live position and size editing with sliders (negative and positive, 0 in the middle; double-click a slider for 0), font, colors, opacity, and keybind help.
- **Devices**: the battery of every SteamVR device (headset, controllers, trackers), plus a separate **battery overlay** in your headset.
  - The overlay shows each device's name, a colored bar (green, yellow under 50%, red under 20%, blue while charging) and its %.
  - **Each device** in the list has a **name box** and a **switch**. Type a name to rename it on the overlay and in low-battery popups, or leave it empty for SteamVR's name. The switch shows or hides that device on the overlay. Settings are remembered per device by serial number.
  - The overlay is always fully see-through from behind.
  - It's a wrist watch on the **left hand** or **right hand**, placed with the same sliders. By default it's on the left wrist, and **Reset** puts it back there.
  - One position is kept, for the left hand. The right hand always uses its exact mirror image, whether you switch with **Attach to** or with the **Left hand → right hand** button, which also mirrors back. On the right hand the sliders show the mirrored numbers, and changing them changes both hands.
  - Show or hide it with the switch or the **Show / hide battery overlay** SteamVR keybind.
  - **Low battery popup**: a popup in your headset when a device drops to the % you pick with the **Warn at** slider (5–25%, 20% by default). It shows once per device until that device is charged. Turn it off with its switch.
  - There's no limit on how many devices are listed: the headset, every controller and every tracker always show, and the overlay grows to fit. A device SteamVR gives no battery for (for example Quest controllers through Virtual Desktop at times) shows "—" until it does; switch it off in the list to hide it.
  - Wireless headsets (Quest via Virtual Desktop, Pico) report their battery, and wired ones don't. Switch the headset off in the list to leave it out.
- **Tracking**:
  - **Smooth tracking**: three sliders (0–100) for the headset, controllers and trackers. They're sent live to the OpenVR-SmoothTracking SteamVR driver, which must be installed. Higher = smoother, with a little more lag. Defaults are 10 / 10 / 30, and **Reset** goes back to them. OSC Stats keeps the SmoothTracking app's own settings in step. Turn **Smoothing from OSC Stats** off to manage it with that app instead.
  - **Tracking Estimation** (off by default, with an **Estimation strength** slider 0–100%): when a tracker loses tracking, OSC Stats estimates where it moves instead of letting it freeze or fly off. Hover the **?** in VR for a reminder. Games see the estimate until tracking returns. Needs Space Calibrator's SteamVR driver.
  - **Space calibration**: lines up devices from a second tracking system, such as Lighthouse / Tundra trackers, with your headset's system, such as a Quest through Virtual Desktop. OSC Stats does the calibration itself and needs only the SteamVR driver that comes with [Space Calibrator](https://store.steampowered.com/app/3368750/) 1.5 (free on Steam). Close Space Calibrator's own app while using this.
    1. Pick a **reference device** (the headset or a controller) and a **target device** (a tracker from the other system). OSC Stats suggests the headset and the first tracker.
    2. Click **Calibrate (15 s)**. Hold the two devices tightly together and slowly move and turn them in every direction until it finishes. It shows the result's average error and turns on **Use calibration**. The offset is applied to every device of the target system and saved in `config.json`.
    3. **Continuous calibration**: for a tracker fixed to your headset or a controller. It keeps checking the alignment from the last ~20 s of movement while you play.
       - **Check every** (1–60 s, default 5 s): how often it checks.
       - **Recalibrate when off by** (1–50 mm, default 5 mm) **or turned by** (0.1–5°, default 1°): when the calibration in use has drifted further than that, it recalibrates automatically and blends the correction in smoothly. Smaller drift is left alone, so it doesn't keep nudging things.
       - The status shows how far off it currently is and when the next check is. The VR panel has **CHECK** and **LIMIT** steppers for the first two.
       - **Hide that tracker from games** (on by default): while continuous calibration is on, the target tracker is moved far out of reach for games. VRChat and other games can't see it or pick it in full-body calibration (T-pose). OSC Stats still reads its real position for the calibration.
    4. **Clear calibration** removes the offset again.
- **Playspace** (made from scratch, like OVR Advanced Settings' playspace tools):
  - **Space drag**: hold the button you bind in SteamVR ("Playspace: drag the space (hold, left / right hand)", for example the grip) and pull the world, to move up, down or anywhere without walking. **Drag sensitivity** slider (0.1× to 12×): 1 = the world moves exactly with your hand. Your real boundary stays where it really is.
  - **Reset space**: back to your real space. Also a SteamVR keybind, "Playspace: reset the space".
  - **Gravity** (off by default; strength slider in m/s², Earth = 9.8): after you drag yourself up, you fall back to the floor, never below it.
  - **Height adjustment** (−2 to +2 m, 0.01 m steps): raise or lower yourself on desktop; VR shows the latest calibrated height as a meter.
  - **Fix floor**: click, wait for the 2-second arming countdown, put either controller on the floor, then click its trigger once. The trigger used to press the UI button is ignored. **Playspace calibration: trigger click** is bound to either trigger by default and can be remapped in SteamVR Controller Bindings.
  - **Calibrate height**: click, wait 2 seconds, click the floor controller's trigger once, then stand upright during the 3-second countdown. The floor and measured height are updated together. A small SteamVR popup says **Stand up straight**, then confirms successful floor or height calibration with a fading text popup.
  - **Automatic height calibration** (off by default): it only controls whether Fix Floor continues automatically into the stand-up height phase. The separate VR calibrated-height control becomes a 0.50–2.50 m slider in 0.01 m steps when automatic height is off, so it can be adjusted manually.
  - Saved height adjustment, bed height and measured calibrated height values are restored after app boot and each SteamVR reconnect.
  - **Bed Height** (off by default): sets the game floor to your bed height by lowering the playspace by the mattress height. **Measure bed** uses a controller placed flat on the bed.
  - **Hide the boundary** (off by default): turns SteamVR's boundary walls off. Turning it back off restores your previous setting.
  - **Mark the center of the playspace**: a ring on the floor at the real middle of your room, even after you've dragged.
  - **Safety**: the moved space is undone when OSC Stats or SteamVR closes. If SteamVR closes while you're moved, a backup puts your real space back next time.
  - The VR panel has a **PLAYSPACE** tab with all of these.
- **Chat**:
  - **Speech to text**: **Listen** turns what you say into text in the VRChat chatbox, with the typing bubble while you talk. Your stats pause for **Keep it in the chatbox for** seconds (default 8).
    - **Speech engine**: **Microsoft online** is the default and uses Windows' online dictation for the best quality and broad language support (turn on Settings → Privacy & security → Speech → Online speech recognition). **Windows offline** needs no internet. The fallback option tries Microsoft online first and explains why if it has to use offline.
    - Pick the **language you speak** and the **Microphone**: Windows' default, or any mic by its full name, such as your headset's or Virtual Desktop's. The list re-scans whenever you open it. A specific mic uses the offline engine, because Windows' online dictation always listens to the default mic. The VR panel's CHAT tab has a **MIC** dropdown too: click it and pick any microphone from the list.
  - **Offline accuracy** (for Windows' offline engine, used with a chosen mic):
    - **Accuracy filter** (0–90%, default 50): how sure the engine must be before it sends; higher = fewer wrong words, but unclear speech is skipped. The last skipped guess is shown under it. Also on the VR panel's CHAT tab.
    - **Boost a quiet microphone** (on by default): automatic gain that raises a quiet mic (like Virtual Desktop's) to a steady speech level.
    - **Your words and phrases**: names, greetings and things you say a lot, one per line; they're recognised exactly.
    - **Train to my voice**: opens Windows' speech training; reading a few sentences teaches the offline engine your voice.
  - **Translator**: translates what you say (or type) before it goes to the chatbox.
    - **Services**: **MyMemory** (free, no key, about 5000 characters a day), **DeepL** (your API key; free keys end in `:fx`) or **LibreTranslate** (your own server, or a key).
    - **From** (or Detect) and **To**, from 32 languages.
    - **In the chatbox**: original + translation (shown with 🌐), translation only, or original only.
    - **Type a message** sends typed text the same way (Enter).
    - Your API key is saved only in your `config.json`, which is never uploaded.
  - **Transcript**: everything said or typed this session, with translations.
  - **Chatbox status**: your own status messages, one per line, taking turns every N seconds (default 10). Fresh installs start with **Welcome to OSC Stats!**. They show as the **Status message** card on the Stats tab. **Next message** skips ahead.
  - The VR panel has a **CHAT** tab: Listen, Send to chatbox, Translate, the target language (**CHANGE**), live speech and the last lines with translations, plus the status messages (on/off, now showing, **NEXT MESSAGE**, change every − / +).
- **VRChat**:
  - **Crash relaunch** (on by default): when VRChat closes without its normal quit (its log has no "HandleApplicationQuit"), OSC Stats starts it again through VRChat's own launcher, straight into the instance you were in, in VR or desktop (`--no-vr`) like before. **Wait before relaunching** (0–60 s, default 5). Closing VRChat yourself never relaunches it, and it stops after 3 relaunches in 10 minutes. **Rejoin last instance** starts VRChat into your last instance by hand. If VRChat is already open, it sends you an **invite** back to the instance you were in before the current one instead (for example after being sent home); accept it in VRChat's notifications. That needs your VRChat login.
  - **Avatar height**: your avatar's eye height in meters, read from VRChat's OSC output on port 9001 (only if no other OSC app is using that port). The **Avatar height** card on the Stats tab (`{avatarHeight}`) shows it in the chatbox or overlay. 
    - **Set avatar height** writes VRChat's native `/avatar/eyeheight` OSC endpoint in metres. The desktop and VR sliders run from 0.05 to 10.00 m in 0.01 m steps. Worlds can still disable or enforce avatar scaling.
  - **VRChat account**: log in with your username, password and 2FA code (authenticator app or email). The password is only sent to VRChat and never saved; the login session is kept encrypted for your Windows user in `%LOCALAPPDATA%\OSC Stats\vrchat_session.bin`. **Log out** removes it.
  - **Auto invite**:
    - **Auto invite the whitelist**: when someone on your whitelist sends you an invite request, they get an invite to your instance right away. **Choose people ▾** opens a dropdown of your VRChat friends with a search box; tick everyone who should be on the list. Their names are listed under the button.
    - **Reply to everyone else** (optional): other people's invite requests get your own **reply message**. Click **Save message to VRChat** after changing it; it's stored in one of your 12 VRChat "request invite" reply slots, and VRChat allows a change once an hour.
    - **Accept invites from the whitelist**: if VRChat is closed, OSC Stats starts it straight into their instance; while VRChat is running you get a popup instead (a running game can't be moved from outside).
    - Notifications arrive instantly through VRChat's pipeline, or are checked every 20 s if that can't connect.
  - The VR panel has a **VRCHAT** tab: relaunch on/off with its status and **REJOIN LAST INSTANCE**, native avatar scaling from 0.05–10.00 m, your account, the three invite switches, and a scrollable **Edit invite list** dropdown with check marks and page buttons.
- **Discord**: real mute / deafen / push-to-talk control through Discord Client Local RPC, VR popups (Vesktop add-on, popup position and test popup), custom emotes and Rich Presence.
- **Options**: OSC address and port, chatbox update rate, FPS settings, LibreHardwareMonitor sensors, tray behavior, **Updates** (version, Automatic updates, Check now), and a log.
  - **Colors**: your own **accent**, **background**, **panel** and **text** colors, set with the full color picker and VR accent wheel, plus **Reset colors**. All other shades are mixed from these four. The SteamVR panel changes right away; this window after **Restart OSC Stats**.
- **Right panel**: a live chatbox preview with the x/144 character count, an overlay preview, the overlay on/off switch, and status for VRChat, SteamVR, LibreHardwareMonitor and desktop FPS.

Changes save to `config.json` right away and apply live. You can still edit `config.json` by hand.

## Placeholders

| Placeholder | Value |
|---|---|
| `{fps}` `{fpsLabel}` `{frametime}` `{fpsSource}` | VRChat FPS, your label (default `fps`), frame time in ms, `VR` or `Desktop` |
| `{fpsAvg}` `{fpsAvg1m}` | Average FPS since VRChat was opened, and over the last minute |
| `{vrcCpu}` `{vrcGpu}` `{vrcRam}` `{vrcVram}` | VRChat's own usage: CPU % (of the whole CPU), GPU % (busiest GPU engine), RAM and dedicated VRAM in GB, the same numbers Task Manager shows for VRChat |
| `{vrcUptime}` `{vrcUptimeFull}` | How long VRChat has been open: `1h 05m` or `1:05:12` |
| `{vrFps}` `{hmdHz}` `{reproj}` | SteamVR: FPS of whatever VR game is running, headset refresh rate, % of frames reprojected |
| `{cpu}` `{cpuName}` | CPU usage %, CPU name |
| `{gpu}` `{gpuTemp}` `{gpuPower}` `{gpuName}` | GPU usage %, °C, watts, GPU name |
| `{vramUsed}` `{vramTotal}` | VRAM in GB |
| `{ramUsed}` `{ramTotal}` `{ramFree}` `{ramPct}` | RAM in use / max usable by Windows / free (GB), and % used |
| `{ramInstalled}` | RAM physically installed (GB) |
| `{cpuTemp}` `{cpuPower}` `{cpuClock}` `{vramTemp}` | From LibreHardwareMonitor (see below) |
| `{vdPing}` `{vdCodec}` `{vdHeadset}` | Virtual Desktop (optional): Wi-Fi latency to the headset in ms, video codec, headset name |
| `{spotifyTitle}` `{spotifyArtist}` `{spotifyTime}` | Spotify: song, artist, `1:23 / 3:45` |
| `{ytTitle}` `{ytChannel}` `{ytTime}` | YouTube / YouTube Music: video, channel, time |
| `{scTitle}` `{scArtist}` `{scTime}` | SoundCloud: track, artist, time |
| `{videoTitle}` `{videoChannel}` `{videoSite}` `{videoDuration}` | The video loaded in a world's video player |
| `{videoTime}` | How far into it you are: `12:34 / 1:49:18` when the length is known, otherwise time since it started; `(paused)` in worlds that report pausing |
| `{worldName}` `{instanceType}` `{instanceRegion}` `{instanceId}` | The world you're in; Public / Friends+ / Friends / Invite+ / Invite / Group…; region; instance number |
| `{players}` `{playersMax}` `{playersSoft}` | Players in the instance (you included) / the world's hard limit / its recommended limit |
| `{musicTitle}` `{musicArtist}` `{musicApp}` `{musicTime}` | Other music (TIDAL, Apple Music, Deezer, Amazon Music…): song, artist, which app, time |
| `{avatarHeight}` | Your avatar's eye height in meters (VRChat tab) |
| `{time}` | Clock (format in Options) |

VRChat cuts the chatbox at 144 characters.

- **Lines that hide themselves:** lines for things that aren't running hide themselves, such as FPS while VRChat is closed or music while nothing plays. Other missing values show as `--`.
- **No flicker:** when something briefly isn't detected, the last value stays up for **10 seconds** before its line hides, so lines don't flicker in and out. Change this under Options → **Wait before hiding a line** (0 = hide right away).

## Now playing (Spotify, YouTube, SoundCloud)

Each service has its own card, so you can switch each one on or off. A line only shows while something is **playing** on that service, and long titles are shortened.

- **Spotify:** read from the Spotify app through Windows' media controls.
- **YouTube and SoundCloud:** these play in a browser, and the browser only tells Windows "something is playing". OSC Stats works out which site it is by finding the title in a browser window's title.
  - So the YouTube or SoundCloud tab has to be the **active tab** in its window. The window can be minimized or behind other windows.
- **Supported browsers:** Chrome, Edge, Firefox, Brave, Opera, Vivaldi and Arc.
- **Other music:** covers **TIDAL** and any other music app that shows up in Windows' media controls, such as Apple Music, Amazon Music, Deezer, Qobuz, iTunes, MusicBee and foobar2000. It also covers those services' web players (for example listen.tidal.com) when the tab is the active one in its window. `{musicApp}` says which app it is.

## VRChat video player

The **VRChat video player** card shows the video loaded in a world's video player.

- **How it's detected:** OSC Stats reads VRChat's log, which records every video URL a world's player loads.
- **Movie worlds:** Popcorn Palace and other movie worlds that support VRCX write the movie's name into VRChat's log. OSC Stats uses that name first, for example `Paul (2011)` at Popcorn Palace, along with the movie's length.
- **Where the title comes from otherwise:**
  - YouTube and SoundCloud: the site's public preview info (oEmbed), with title and channel.
  - Vimeo: oEmbed, with title, channel and length.
  - Other sites: VRChat's own copy of yt-dlp, the same tool VRChat uses to play the video.
  - Direct files: the file name.
  - Streams with no name of their own: the line stays hidden, since there's nothing meaningful to show.
- **When it hides:** when the player shuts down, when you change worlds, after the video's length has passed (when it's known), or when VRChat closes.

## Instance

The **Instance** card shows the world you're in, its instance type and region, and **players / max**.

- **World, type, region and players:** these come from VRChat's log (world joins, plus players joining and leaving). They're counted from your last world join, so they're right even if OSC Stats started later.
- **The world's player limit:** this comes from VRChat's public world API. Only the world's ID is sent, no account or login. `{playersMax}` is the hard limit and `{playersSoft}` the recommended one.

## Overlay size

On the Overlay tab → Look:
- **Fit background to text** shrinks the overlay's background to the longest line. The text stays the same size in VR.
- **Padding** sets the space around the text.
- **Max texture width** sets the widest the background can get.
- Stats and battery overlays are automatically invisible from behind; there is no switch to accidentally expose their reversed back face.

## Discord

The **Discord** tab can mute, deafen and push-to-talk you through Discord Client Local RPC. It reads Discord's real state, so controls used directly in Discord stay synchronized.

1. **One-time authorization:** keep the Discord desktop app open and approve OSC Stats when Discord asks. While the application is unapproved, add the signed-in Discord account under **Developer Portal → OSC Stats → App Testers** (being the app/team owner alone is not enough), then click **Reconnect / authorize**.
2. **Controls:** use the **Mute / unmute**, **Deafen / undeafen** and **Hold to talk** buttons on the tab, or the SteamVR buttons and dashboard switch. The **Push-to-talk** switch directly changes Discord RPC between Push-to-Talk and Voice Activity mode.
3. **Auto push-to-talk in VR** (on by default):
   - Once VRChat is running in VR (steady for 4 seconds), the push-to-talk action becomes active without changing your current Discord mute state. Holding it temporarily unmutes you, then restores that state.
   - When VRChat closes or leaves VR, the current Discord mute state is left alone.
   - Discord stays on Voice Activity; the hold action temporarily unmutes a muted mic.
- **Discord PTT follows SteamVR** is optional and off by default. When enabled, SteamVR connecting changes Discord's own input mode to Push to Talk; SteamVR disconnecting changes it back to Voice Activity through Local RPC.
- **Staying in sync:** OSC Stats polls Discord's actual `mute` and `deaf` settings through RPC. **Reconnect / authorize** restarts the local authorization if the connection is lost.
- **Cancelling authorization:** if the Discord prompt is declined or cancelled, OSC Stats stays disconnected and does not ask again until you press **Reconnect / authorize**.
- **OAuth redirect:** In the Discord Developer Portal, add `http://127.0.0.1/callback` under **OAuth2 → Redirects**. OSC Stats sends that exact desktop redirect URI when exchanging the RPC authorization code.
- **Logs:** The current and previous run are stored as `%APPDATA%\OSCStats\logs\log.txt` and `log_old.txt`. Older runs are removed automatically.

### Discord popups in VR (Vesktop add-on, no XSOverlay needed)

Your Discord notifications (messages, calls) pop up in SteamVR just below eye level.

- **Messages:** the sender's **profile picture**, **@username** and **server · #channel** (or "Direct message"), then the message.
- **Calls:** the add-on sends no picture with calls, so OSC Stats reuses the caller's profile picture from their messages. It saves pictures in `%LOCALAPPDATA%\OSC Stats\avatars`, only on this PC. If they've never messaged you while OSC Stats was running, their initial shows instead.
- **User IDs:** the add-on doesn't send them, so the popup shows the @username.
- **Emoji:** shown as full-color pictures (downloaded once into `%LOCALAPPDATA%\OSC Stats\emoji`).
- **Custom server emotes:** the add-on turns them into just their name (`:pepeLaugh:`). OSC Stats looks the name up and shows the picture, animated if it is:
  - Twitch sub emotes (like `streamer1Hype`) come from the streamer's Twitch channel, through the public api.ivr.fi.
  - Twitch global emotes come from Twitch.
  - Other names come from [7TV](https://7tv.app).

  A name found nowhere stays as text, and the Options log notes it. A server's own one-off emote can't be shown. Turn the lookup off with **Show custom emotes** on the Discord tab. Only the emote name is sent, and pictures are kept in `%LOCALAPPDATA%\OSC Stats\emoji`.
- **GIFs, images, stickers and files:** the popup says what was sent instead of showing it or the link: "sent a GIF", "sent an image", "sent a sticker", "sent 2 images", "sent a video" or "sent a file". This covers uploads and GIF or image links (Tenor, Giphy, Klipy, Discord, or a direct `.gif` / `.png` link). Any message text comes first, as in "look at this · sent a GIF". Other links stay as they are.
- **Position:** the **Popup position** section on the Discord tab sets where it appears (head, left hand or right hand). Use the X/Y/Z and pitch/yaw/roll sliders and the width slider. **Show a popup for 20 s** keeps one up while you move it, and **Reset popup position** puts it back.

- **Requirements:** [Vesktop](https://vesktop.dev) with its **XSOverlay** add-on turned on (Vesktop → Settings → Plugins → XSOverlay). The XSOverlay app itself is **not** needed. The Discord tab shows a warning until the add-on is set up.
- **Port:** OSC Stats listens on the add-on's default port (42070), so nothing in Vesktop needs changing.
- **If XSOverlay is running:** it holds port 42070. OSC Stats takes over automatically once XSOverlay closes.
  - To run both, set another port on the Discord tab and click **Point Vesktop at OSC Stats**, with Vesktop closed. Then turn on **Also send them to XSOverlay**.
- **Test:** click **Send a test popup** to see one in your headset.

### Discord Rich Presence

While VRChat runs, your Discord profile shows what you're doing, for example **"Popcorn Palace · Friends+ · 4/32 · 90 fps"**, plus how long you've been in VRChat.

1. **Get an Application ID:** on [discord.com/developers](https://discord.com/developers/applications), click **New Application**. Its name is what your profile shows ("Playing VRChat", for example). Copy its **Application ID** into the Discord tab. No password, token or secret is needed.
2. **Turn it on:** switch on **Show VRChat on my Discord profile**, or use the **Discord Rich Presence on / off** SteamVR button.
3. **Customize:** set Line 1 and Line 2 with any `{placeholder}`.

- **Which Discord:** it works with the Discord app. With **Vesktop**, turn on Vesktop → Settings → **Rich Presence (arRPC)**; the tab warns you if that's off.
- **When it shows:** the activity disappears when VRChat closes or OSC Stats quits.

## Typing your own chatbox message

VRChat doesn't tell OSC apps when you type, so OSC Stats pauses itself in these ways:

- **Desktop:** while VRChat is the active window, pressing the chatbox key (**Y** by default) pauses the stats.
  - **Enter** keeps your message on screen for 15 s, then stats resume.
  - **Esc** resumes right away.
  - Only those three keys are watched, and only while VRChat is in front. Nothing you type is read or stored.
- **VR:** bind **Pause stats (I'm chatting) / resume** in SteamVR's Controller Bindings, and press it before typing. Press it again to resume, or it resumes on its own after 120 s.
- **The window:** the **Pause for chatting** button in the right panel does the same.

You can change the key and both times under Options → **When you type in the chatbox**.

## Where FPS comes from

- **VR:** from SteamVR's frame timing. It counts the frames the game actually delivers, so it matches your headset rate (e.g. 90) when the game keeps up. No admin is needed.
- **Desktop:** from DirectX present events (the same source PresentMon uses). This needs admin.

## Virtual Desktop (optional)

If Virtual Desktop is installed and streaming, the **Virtual Desktop** card shows:
- `{vdLatency}`: VD's own latency, the "Latency: 68 ms (VR)" number on the Streamer's **About** tab.
  - VD doesn't share this number any other way: there's no API or file, and its memory is protected. So OSC Stats captures the Streamer window with Windows' window-capture API and reads the number with Windows' built-in OCR. Nothing is saved.
  - It's only read while the Streamer window is **open on screen** (not minimized to the tray), every 2 seconds. Other windows on top of it don't matter. OSC Stats never opens, moves or minimizes VD's window.
  - The About tab has to stay selected in VD. VD remembers the last tab you had open.
  - While VD is in the tray, or the number can't be read, `{vdLatency}` uses the Wi-Fi ping.
- `{vdLatencySource}`: `VD VR` when the value is VD's own number, or `ping` when it's the fallback.
- `{vdPing}`: the Wi-Fi round-trip latency to your headset, measured every second and averaged over 5 seconds.
- `{vdCodec}` and `{vdHeadset}`: the codec and headset name, read from VD's settings file.

The status panel shows `VD: 68 ms latency` when it's reading VD's number. Otherwise it shows the ping and the reason, such as `VD in tray` or `open About tab`.

When VD isn't installed or isn't streaming, its line hides itself. To turn it off completely, use Options → Hardware → **Use Virtual Desktop**.

## LibreHardwareMonitor (CPU temp and any other sensor)

OSC Stats reads LibreHardwareMonitor's sensors through its **Remote Web Server** (port 8085, at `http://127.0.0.1:8085/data.json`). The first time you run OSC Stats, it offers to install LibreHardwareMonitor with winget and turn that web server on for you.

- If LibreHardwareMonitor isn't found when OSC Stats starts, it offers to install it with winget, turn on its web server and start it. If it's installed but not running, it offers to start it. Click **Don't ask again** to stop the prompt. You can still run it any time from Options → Hardware → **Install / start**.
- LibreHardwareMonitor has to be running. To start it with Windows without a UAC prompt, open it from the tray, then turn on Options → **Run On Windows Startup**.
- To add a sensor, go to Options → Hardware → Sensors and add one line per sensor: `placeholder = auto` or `placeholder = SensorId`. **Open sensor list** shows every sensor. For example:
  ```
  ramStickTemp = /memory/dimm/1/temperature/0
  nvmeTemp = /nvme/2/temperature/0
  ```
  You can then use `{ramStickTemp}` and `{nvmeTemp}` in any line.

## Keybinds

Keybinds are **SteamVR controller buttons**, set in SteamVR's keybinds.

- **Open the keybinds:** use the **⌨ Keybinds** button in the window's right-hand panel (it jumps to Options → Keybinds), or **KEYBINDS** on the SteamVR dashboard panel (it opens SteamVR's bindings screen in VR).
- Existing SteamVR keybind overrides are preserved on launch and updates; OSC Stats only restores missing default action/binding files.
- **Stat cards:** in a card's Customize panel, pick **SteamVR button → Custom toggle 1–6**, then bind that toggle in SteamVR. Several cards can share one toggle.
- **Actions you can bind:**
  - show / hide overlay
  - chatbox stats on / off
  - move overlay
  - pause for chatting
  - Custom toggle 1–6
  - Discord mute, deafen, push to talk (hold) and Rich Presence on / off
  - show / hide the battery overlay
  - Playspace: drag the space (hold, left or right hand) and reset the space
  - Playspace calibration: trigger click

**Default controller bindings:**
- **Left thumbstick click:** turns chatbox stats on/off.
- **Right thumbstick click:** shows or hides the stats overlay.
- **Either trigger (click):** floor and height calibration after starting it with the relevant calibration button.
- This works on Quest, Index, Windows Mixed Reality and HP Reverb. The Vive wand uses its trackpad click instead.
- With Virtual Desktop hand tracking, double-pinch either hand to show or hide the overlay.
- These defaults apply until you save your own bindings in SteamVR's keybinds.

## SteamVR keybinds

1. While OSC Stats is running, open SteamVR Settings → Controllers → **Manage Controller Bindings**.
2. Pick **OSC Stats** from the app list.
3. Bind any button or gesture (click, long press, double press…) to these actions:
   - **Show / hide stats overlay**
   - **Turn chatbox stats on / off**
   - **Move overlay (head > left hand > right hand)**
   - **Pause stats (I'm chatting) / resume**
   - **Custom toggle 1–6**: these switch the stat cards you picked in their Customize panels on and off
   - **Discord: mute / unmute**, **deafen / undeafen**, **push to talk (hold)** and **Rich Presence on / off**
   - **Show / hide battery overlay**
   - **Playspace calibration: trigger click**: after the 2-second arming delay, click once on the controller used for floor or height calibration; trigger is the default
   - **Playspace: drag the space (hold, left / right hand)** and **Playspace: reset the space**

## Updates

A few seconds after it starts, OSC Stats checks this repo's [Releases](https://github.com/LittleMaiden/OSC-Stats/releases) for a newer version when **Automatic updates** is enabled (the default). If one is found, the same prompt appears in the desktop UI and the SteamVR dashboard:

- **Update now**: downloads the release zip, closes, copies the new files in and starts again. Your `config.json` is never touched.
- **Decline**: dismisses that version. A newer version will still be offered.

Accepting or declining in either UI closes the prompt in both. Nothing is downloaded unless you choose **Update now**. Turn automatic checks off, or check manually, on the **Options** tab under **Updates**.

## License

MIT, see [LICENSE](LICENSE). OSC Stats includes Valve's OpenVR SDK (BSD 3-clause). Its notice and other credits are in [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt).
