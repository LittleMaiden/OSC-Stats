# OSC Stats

[A quick guide to OSC Stats features](#feature-guide) · [v1.4.1 changes](#whats-new-in-141) · [Download v1.4.1](https://github.com/LittleMaiden/OSC-Stats/releases/tag/v1.4.1) · [Full release notes](https://github.com/LittleMaiden/OSC-Stats/releases/tag/v1.4.1)

OSC Stats is a Windows companion for VRChat. It puts live stats and activity in the VRChat chatbox and SteamVR, with tools for tracking, playspace, Discord, media, streaming, and more.

## What's new in 1.4.1 ([full notes](https://github.com/LittleMaiden/OSC-Stats/releases/tag/v1.4.1))

- **Replies while asleep:** while Sleep Mode is on, OSC Stats can answer invites and invite requests with your own messages. Turn them on in **VRChat → Replies while asleep**, type each message, and choose **Save … to VRChat** (VRChat keeps replies in your message slots and allows a change about once an hour). People on your auto invite whitelist still get invited.
- **Reply popups:** when someone replies to an invite you sent or an invite you requested, a popup shows who it was and their message. Turn it off with **Show reply popups** in the Auto invite section.

## What's new in 1.4.0 ([full notes](https://github.com/LittleMaiden/OSC-Stats/releases/tag/v1.4.0))

- **Space Calibrator is built in:** the calibration driver now comes inside OSC Stats. It's pushrax's [OpenVR Space Calibrator](https://github.com/pushrax/OpenVR-SpaceCalibrator) driver, extended for OSC Stats. Nothing is downloaded any more. **Install driver** installs it straight from the app, and a driver installed by an older OSC Stats is updated automatically the next time OSC Stats starts while SteamVR is closed.
- **Redesigned desktop window:** the tabs are now a sidebar on the left, so every tab fits without scrolling sideways, and the window opens wider (1440 × 800).
- **Choose your controller for the playspace:** one **Controller** drop-down (desktop Playspace tab and the VR PLAYSPACE tab) picks the controller for both Space Drag and floor calibration. **Auto detect** is the default. The list shows your connected controllers and every controller type SteamVR knows (Valve, HTC, Meta, Pico and more). A chosen controller is used directly, even when it's from a different tracking system than the one SteamVR gives the hand role to (for example Virtual Desktop hand tracking next to your controllers, or Lighthouse controllers with a Quest).
- **Playspace changes are never turned down:** drag, Fix Floor, Calibrate Height, Recenter and Measure bed always do what you asked. If SteamVR won't save a change, OSC Stats fills in the room data it wants and tries again, and if it still refuses, applies the change as a preview. Floor and height results are no longer rejected for being far from the old floor, uneven controllers or a moving headset.
- **Debug logs:** `%APPDATA%\OSCStats\logs\debug` has `playspace.txt` (drag, every playspace write and fallback) and `calibration.txt` (floor, height, bed, controller models and tracking calibration).
- **More accurate floor:** Fix Floor, Calibrate Height and Measure bed now find the floor from the controller's 3D model, the way it's lying, instead of assuming every controller sits 4 cm off the floor.
- **Room Setup isn't required:** the Playspace tools work in whatever space SteamVR is using, with or without a saved room, and OSC Stats no longer asks you to run Room Setup.
- **Dark everywhere:** text boxes, lists, number boxes, drop-downs, scrollbars and the window's title bar follow the dark theme instead of showing white Windows borders.
- **VR Desktop tab:** the hint text under **Frame rate** and **Open on desktop on startup** is no longer cut off.
- New screenshots of every desktop tab and every SteamVR dashboard tab.

## What's new in 1.3.8 ([full notes](RELEASE_NOTES_1.3.8.md))

- **New VR desktop:** rebuilt from scratch in the style of [Desktop+](https://github.com/elvissteinjr/DesktopPlus). Each monitor is captured on the GPU at its own resolution and sent to SteamVR only when the screen changes. In the SteamVR dashboard, the **monitor icon** next to the instance button swaps the OSC Stats tab to the desktop; in game, the **Open desktop** keybind opens it. The toolbar under the desktop scales with the desktop, in the dashboard and in game, and has **View all** for every monitor in your Windows layout and **Switch task** (Win+Tab). A readout beside it shows the desktop's CPU, GPU, VRAM, RAM and FPS.
- **Desktop tab** in the VR menu: frame rate (30–240 FPS), **Open on desktop on startup** (on by default), size, curvature, transparency and position.
- **Smarter keyboard:** the OSC Stats keyboard opens on its own only when you click into a text field, and its **Win** keys press the Windows key on the desktop.
- **OSC Stats menu keybind:** **Open / close the OSC Stats menu** opens the full menu in game, with OSC Stats' own laser so VRChat keeps full resolution. Keybind menus have their own rendering settings and a 60 FPS toggle.
- **VRChat:** invites open in the VRChat you're already running; **Use IRL height** follows your calibrated height; the Games tab can launch VRChat and SteamVR from install folders you set.
- **Playspace:** Space Drag was rebuilt to work like OpenVR Advanced Settings'. It no longer needs a driver, doesn't snap you back or flicker, and is smoothed so high sensitivities don't jitter. **Recenter playspace** and **Go to center** buttons are on the desktop and in VR.
- **Discord popups from the Discord app:** **Popups from** picks None, Vencord / Vesktop, or the normal Discord app. See [Discord popups in VR](#discord-popups-in-vr).
- **Safer installs:** Setup offers to close a running OSC Stats, installs LibreHardwareMonitor if it's missing, checks every file by SHA-256 hash, and never replaces your settings or keybinds. Uninstalling can also remove drivers and LibreHardwareMonitor.
- **Also:** accent color by hex code, Windows clipboard in the keyboard, resource usage presets, and fixes for the clock card in the chatbox and Virtual Desktop latency reading GPU memory.

## Feature guide

### Stats and chatbox

- Monitor VRChat FPS, frame time and averages; desktop FPS; SteamVR FPS and reprojection; CPU, GPU, RAM and VRAM; VRChat resource use; world, instance and player count; avatar height; and time in VRChat.
- Add cards for Spotify, YouTube, SoundCloud, other media, VRChat video, Virtual Desktop latency, the clock, and custom lines.
- Choose whether each card appears in the VRChat chatbox, SteamVR overlay, or both. Rename cards and customize separate chatbox and overlay formats.
- Pause stats while typing so your own chatbox message stays visible. Send rotating status messages and view a session transcript.

### SteamVR overlays and dashboard

- Place the stats, battery, Now Playing, Discord popup, keyboard, calibration, and Twitch chat overlays on your head or either hand, with adjustable position, rotation, size, opacity, and rendering quality where supported.
- Fit the stats overlay to its text. Overlays are hidden from behind; battery and other device overlays have live controls.
- Open the OSC Stats dashboard from SteamVR for stats, overlay, devices, tracking, playspace, chat, VRChat, Discord, options, games, stream, and input controls.
- Bind actions in SteamVR, start OSC Stats with SteamVR, and reorder dashboard tabs from the desktop Options page.

### VRChat

- Relaunch after a crash or rejoin the last instance. Save up to three accounts, with account-specific invite lists.
- Set an avatar eye-height target, or have it follow your calibrated real height with **Use IRL height**; read native eye and face tracking status; or configure VRCFaceTracking.
- Use Sleep Mode with an inactivity prompt, manual controls, configurable wake detection, and optional status, microphone, and SteamVR resolution changes.
- Manage invite requests with a whitelist, automatic replies, accept controls, and requester prompts. Browse instance players and their profile actions.

### Tracking and playspace

- Smooth headset, controller, and tracker movement; estimate tracker movement during tracking loss; and calibrate mixed tracking systems continuously or manually.
- Hide a calibration tracker from games while still using it for calibration. Align a tracker set and recover automatically from calibration drift.
- Drag the playspace or go to its center, adjust drag sensitivity and floor height, use gravity or bed height, fix the floor, calibrate standing height, hide the boundary, and mark the room center.

### Body Tracking (camera full-body tracking)

- Use a webcam for full-body tracking: OSC Stats follows your body with Google's BlazePose model, run by Windows on your graphics card, and sends **hip, feet and knee** trackers to VRChat as OSC trackers. No SteamVR driver is needed.
- Click **Download pose model** once (12.8 MB, Google's BlazePose "full" model converted to ONNX, Apache-2.0). It's saved in `%LOCALAPPDATA%\OSC Stats\models` and checked after download.
- Pick your camera, turn on **Body tracking**, then **Calibrate**: stand facing the camera in a T-pose with your headset on. That tells OSC Stats which way the camera points and your size, so the trackers line up with your headset. Recalibrate when you move the camera.
- The tab shows the camera picture with your **skeleton** drawn over it, and the trackers sent to VRChat as yellow dots. Smoothing and knee trackers can be adjusted. The VR panel has a **BODY** tab with the same skeleton view, switches and calibrate button.
- In VRChat, turn OSC on and calibrate full-body (T-pose) as usual. Keep your whole body in view, about 2–3 m from the camera, with one person in the picture.

### Devices and battery

- List every SteamVR headset, controller, and tracker. Rename or hide devices and show their battery on a left- or right-wrist overlay.
- Set low-battery popups and thresholds. Device names and visibility are saved per device.

### Discord

- Control mute, deafen, and push-to-talk through Discord Local RPC, with optional automatic push-to-talk in VR and SteamVR-following behavior.
- Show Discord message and call popups as native SteamVR overlays, from Vencord / Vesktop or the normal Discord app. Emotes, emoji, profile pictures, popup placement, and test notifications are supported.
- Show VRChat world and session details on your Discord profile with Rich Presence. No application ID setup is needed.

### Media and streaming

- Detect Spotify and supported browser media, including YouTube, SoundCloud, TIDAL, and other Windows media sessions. Show VRChat video titles and playback time.
- Connect Twitch chat, search recent messages, moderate a channel, display emotes and activity alerts, and attach a configurable chat overlay in VR.

### Desktop and app tools

- Choose a tab order that is shared with SteamVR. Customize the app theme, keyboard layout, overlay rendering, and hardware-monitor sensors.
- Check for updates and install, repair, reinstall, or uninstall OSC Stats, optionally with its settings, drivers, and LibreHardwareMonitor. Install a version from a local OSC Stats Setup .exe or OSC Stats .zip; your settings are kept.
- Pick a **Resource usage** preset (Low, Medium, High, Ultra) to cap the VR desktop's frame rate.
- **VR desktop** (a built-in take on [Desktop+](https://github.com/elvissteinjr/DesktopPlus)): in the SteamVR dashboard, the **monitor icon** next to the instance button swaps the OSC Stats tab for your desktop, and the **Menu** button on the desktop toolbar swaps back. With **Open on desktop on startup** (on by default), the tab starts on the desktop. In game, bind **Open / close the desktop** under SteamVR keybinds to float it in front of you.
  - **Fast:** each monitor is captured on the GPU with Desktop Duplication at its own resolution and handed straight to SteamVR. Nothing passes through the CPU, and a frame is only sent when the screen changes, at most at the frame rate you set. Moving the mouse doesn't redraw the desktop. A monitor on a different GPU from the headset uses a slower screen copy (30 FPS).
  - **Toolbar:** Menu / Hide, previous and next monitor, **View all** (every monitor in your Windows layout), Keyboard, **Switch task** (Win+Tab, Windows' Task View), Pin in game (dashboard), and in game Move (hold the trigger on it and carry the desktop), Recenter, and − / + for size. It sits under the desktop and scales with it, in the dashboard and in game, and is never wider than the desktop.
  - **Usage readout:** beside the toolbar, what the desktop costs right now: CPU, GPU, VRAM, RAM and frames sent per second.
  - **Desktop tab** in the VR menu: frame rate (30–240 FPS), **Open on desktop on startup**, **Prioritize desktop rendering**, size, curvature, transparency (in the dashboard too) and position (in the room, or on your left or right hand). In the room it always turns and tilts to face you. In game it only takes your controllers while you point at it or its toolbar, so you can still move and turn. The same look settings are under Overlay rendering → **Desktop environment** on the desktop.
  - Point with SteamVR's laser and pull the trigger to click (hold to drag); the stick or touchpad scrolls. The OSC Stats keyboard comes up only when you click into a text field, and its **Win** keys press the Windows key.
- OSC Stats' own laser (in-game menu and Instance Players panels) now starts from the controller tip at the same angle as SteamVR's laser.

**Quick links:** [Download and start](#download) · [Screenshots](#screenshots) · [SteamVR controls](#in-vr) · [Window settings](#the-window) · [Placeholders](#placeholders) · [Discord setup](#discord) · [Twitch](#stream)

## Screenshots
## Download

Get **OSC Stats Setup.exe** or the portable **zip** from [Releases](https://github.com/LittleMaiden/OSC-Stats/releases). Setup installs for your Windows account in `%LOCALAPPDATA%\OSC Stats` without administrator access. If OSC Stats is running, it offers to close it first. Every file is checked against its SHA-256 hash after installing, and your `config.json` and SteamVR keybinds are never replaced. For the zip, unzip it anywhere and run `OscStats.exe`. Windows 10/11 with .NET Framework 4.7 or newer is needed, and that's built into Windows. SteamVR and LibreHardwareMonitor are optional. Setup installs LibreHardwareMonitor with winget unless you untick it.

## Start

1. In VRChat, turn OSC on: Action Menu → Options → OSC → Enabled.
2. Run `OscStats.exe`. The window opens, and the app keeps running in the system tray when you close it with the window's X.
   To quit for real, use any of these:
   - **✕ Quit** in the window's top bar
   - right-click the tray icon → **Quit OSC Stats**
   - the red **✕** button in the SteamVR dashboard panel's header (click it twice)

   On quitting, the chatbox is cleared. The app waits about 1.5 s after the last stats message so VRChat doesn't drop the clear. That's the only time OSC Stats empties it, besides turning **Send to VRChat** off. Pausing for chatting or switching to overlay-only leaves whatever is in the chatbox alone, and VRChat hides it on its own.
3. For desktop-mode FPS, click **Restart as administrator** in the window.

**Building from source:** close the app and run `build.bat`. It uses the C# compiler that comes with the .NET Framework, so no Visual Studio is needed. The build also makes **`OSC Stats.zip`** and **`OSC Stats Setup.exe`** without a personal `config.json`. Bump the version in `src\Program.cs` and `src\Installer.cs` before a release.

`OscStats.exe` is all you need to copy. On startup it creates any missing files next to itself: `openvr_api.dll`, `actions.json` and `oscstats.vrmanifest` are built into the exe, and `config.json` gets default settings. If local hardware monitoring is enabled, OSC Stats starts an existing LibreHardwareMonitor installation in the tray.

## In VR

- **Dashboard panel:** open the SteamVR dashboard and click the **OSC Stats** icon in the apps bar at the bottom. It has a tab for each tab of the window, used with your controller laser, in your colors:
  - **STATS:** send to the chatbox, Chatbox / Overlay / Both, pause stats, the chatbox preview, and each stat on or off
  - **OVERLAY:** show the stats overlay, Head / L hand / R hand, fit to text, opacity and size − / +, and what the overlay shows. It is always invisible from behind.
  - **DEVICES:** every device's battery with a per-device switch, plus the battery overlay switch, wrist (left / right), low-battery popup and its % − / +
  - **CHAT:** type and send a message, view the session transcript, and change rotating status messages
  - **TRACKING:** smoothing sliders, Tracking Estimation, and space calibration. The **Reference** and **Target** dropdowns use names from **Devices** and remember the selected pair across restarts and reconnects. OSC Stats starts one calibration at launch when both saved devices are tracking. Hold them together and slowly move and turn them during the 15-second capture.
  - **PLAYSPACE:** space drag and sensitivity, gravity and strength, **RESET SPACE**, **GO TO CENTER**, **FIX FLOOR**, **CALIBRATE HEIGHT**, **Use both controllers for the floor**, a **Calibrated standing height** slider from 0.50 to 2.50 m in 0.01 m steps, **Bed Height** and **MEASURE**, hide the boundary and mark the center
  - **VRCHAT:** crash relaunch and **REJOIN LAST INSTANCE**, avatar height with **Use IRL height** or the **height slider**, and auto invite / reply / accept invites
  - **DISCORD:** **MUTE** / **DEAFEN**, the Push-to-talk switch controlling Discord RPC mode, auto push-to-talk in VR, Discord popups, custom emotes, Rich Presence, and a test popup
  - **OPTIONS:** start with SteamVR, automatic updates, SteamVR keybinds, tracking drivers, app maintenance, **Resource usage**, and **Light mode**. Light mode is the default on desktop and in the SteamVR dashboard. Floating stats and battery overlays default to white text on black in light mode.
  - **GAMES:** launch or restart VRChat. **Restart SteamVR** waits for SteamVR to reconnect, then reopens VRChat if it was running and requests a rejoin when the instance address is available.
  - **STREAM:** Twitch sign-in, recent chat, and the chat overlay. Attach it to your headset or either hand and adjust position, rotation, window scale, and font size. Pick the font family on the desktop.
  - **DESKTOP:** **Show the desktop here**, the VR desktop's frame rate (30–240 FPS), **Open on desktop on startup**, **Prioritize desktop rendering**, and its size, curvature, transparency and position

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
- **Options** opens from the accent-colored gear in the upper-right corner of the desktop window and the SteamVR dashboard.
- The SteamVR dashboard header shows OSC Stats' CPU and GPU usage, dedicated VRAM, and RAM. These readings stay in the dashboard.
- **OSC Send** and **Receive** in the SteamVR header show recent traffic over five seconds. Send counts packets accepted by the local UDP socket.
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
  - **Smooth tracking**: three sliders (0–100) for the headset, controllers and trackers. OSC Stats sends those values to the OpenVR-SmoothTracking driver and updates its settings. Higher values smooth more with a little more lag. **Reset** restores 10 / 10 / 30.
  - **Tracking Estimation** (off by default, with an **Estimation strength** slider 0–100%): when a tracker loses tracking, OSC Stats estimates where it moves instead of letting it freeze or fly off. Hover the **?** in VR for a reminder. Games see the estimate until tracking returns. Needs the Space Calibrator driver built into OSC Stats.
  - **Space calibration**: lines up devices from a second tracking system, such as Lighthouse / Tundra trackers, with your headset's system, such as a Quest through Virtual Desktop. The Space Calibrator driver is built into OSC Stats: on desktop or in VR, open **Options → Tracking drivers** and choose **Install driver**, then start or restart SteamVR. Nothing is downloaded. It's pushrax's [OpenVR Space Calibrator](https://github.com/pushrax/OpenVR-SpaceCalibrator) driver with the additions OSC Stats needs (its source is in `native/spacecalibrator-driver`). If another Space Calibrator driver is registered with SteamVR, OSC Stats unregisters it (its files are left alone) so SteamVR loads the built-in one. Close the Space Calibrator app while OSC Stats applies offsets.
    1. Pick a **reference device** (the headset or a controller) and a **target device** (a tracker from the other system). OSC Stats suggests the headset and the first tracker.
    2. Click **Calibrate (15 s)**. Hold the two devices tightly together and slowly move and turn them in every direction until it finishes. It shows the result's average error and turns on **Use calibration**. The offset is applied to every device of the target system and saved in `config.json`.
       Use **Edit offset** to enter translation in meters and rotation in degrees for the target tracking system. Pause Continuous calibration before editing.
    3. **Continuous calibration**: for a tracker fixed to your headset or a controller. It keeps checking the alignment from the last ~20 s of movement while you play.
    4. **Align tracker set (3 s)**: select one body tracker with valid tracking. Place the top of a headset-system controller directly under it and hold the trigger for 3 seconds while both devices stay steady. The position correction applies to all body trackers in the selected tracker’s tracking system for the SteamVR session. Their rotations are preserved. **Contact offset** defaults to 6 cm and can be adjusted for different controller and tracker shapes.
       - **Check every** (1–60 s, default 5 s): how often it checks.
       - **Recalibrate when off by** (1–50 mm, default 5 mm) **or turned by** (0.1–5°, default 1°): when the calibration in use has drifted further than that, it recalibrates automatically and blends the correction in smoothly. Smaller drift is left alone, so it doesn't keep nudging things.
       - The status shows how far off it currently is and when the next check is. The VR panel has **CHECK** and **LIMIT** steppers for the first two.
       - **Hide that tracker from games** (on by default): while continuous calibration is on, the target tracker is moved far out of reach for games. VRChat and other games can't see it or pick it in full-body calibration (T-pose). OSC Stats still reads its real position for the calibration.
    4. **Clear calibration** removes the offset again.
- **Playspace**:
  - **Space Drag** needs no driver. Bind **Playspace: drag the space (left hand)** or **(right hand)** to a button under **SteamVR keybinds**. Press and hold the button to drag, and release it to stop. Press the other hand's button to switch hands. **Drag sensitivity** ranges from 0.1× to 20×.
  - **Recenter playspace** moves your saved playspace so where you're standing becomes its center, and saves it to SteamVR like Room Setup would. Facing direction, floor height and the boundary's place on your real walls stay the same.
  - **Go to center** moves you to the center of your playspace, like a drag.
  - **Reset space** clears the drag offset and keeps your configured height and bed settings. You can also bind **Playspace: reset the space** in SteamVR. Drag moves only SteamVR's standing origin, like OpenVR Advanced Settings, so the boundary moves with the dragged world until you reset. OSC Stats backs up your real room before the first move and puts it back on **Reset space**, when it closes, or the next time it starts if it stopped while you were moved. The hand is smoothed, so high sensitivities don't jitter.
  - Space Drag works like [OpenVR Advanced Settings](https://github.com/openvr-advanced-settings/openvr-advancedsettings)': the drag hand is read from SteamVR's raw tracking space. OSC Stats uses its own implementation. Don't use Advanced Settings' Space Drag at the same time, because both move SteamVR's playspace.
  - **Gravity** (off by default; strength slider in m/s², Earth = 9.8): after you drag yourself up, you fall back to the floor, never below it.
  - **Floor height offset** (−2 to +2 m): use **−** and **+** to lower or raise the floor by 0.01 m per click on desktop or in VR.
  - **Fix floor**: click, wait for the 2-second arming countdown, put the controller with the calibration binding on the floor, then click its trigger once. **Playspace calibration: trigger click** defaults to the right trigger and can be remapped in SteamVR Controller Bindings.
  - **Use both controllers for the floor** (off by default): start **Fix floor** or **Calibrate height**, then place both controllers flat on the real floor. OSC Stats waits for both to track steadily at similar heights for one second and uses their average height. Two-controller tracking may be slightly inaccurate.
  - **Calibrate height**: capture the floor using the selected method, then stand upright during the 3-second countdown. The floor and measured height are updated together. A small SteamVR popup says **Stand up straight**, then confirms successful floor or height calibration with a fading text popup.
  - **Floor height mode** defaults to **Manual**, which applies the floor offset slider in 0.01 m steps. **Auto** uses the captured floor without the manual offset. **Fix Floor** measures the floor in both modes. Use **Calibrate Height** to measure standing height.
  - Select an adjustment’s displayed number to type an exact value. The calibrated standing height slider is editable in either mode after a capture finishes.
  - Saved height adjustment, bed height and measured calibrated height values are restored after app boot and each SteamVR reconnect.
  - **Bed Height** (off by default): sets the game floor to your bed height by lowering the playspace by the mattress height. **Measure bed** uses a controller placed flat on the bed.
  - **Hide the boundary** (off by default): turns SteamVR's boundary walls off. Turning it back off restores your previous setting.
  - **Mark the center of the playspace**: a ring on the floor at the real middle of your room, even after you've dragged.
  - **Safety**: the moved space is undone when OSC Stats or SteamVR closes. If SteamVR closes while you're moved, a backup puts your real space back next time.
  - The VR panel has a **PLAYSPACE** tab with all of these.
- **Chat**:
  - **Type a message** to send it to VRChat. In the SteamVR dashboard, select the field to open the OSC Stats keyboard, then choose **Send to VRChat**.
  - **Transcript** shows typed messages from this session.
  - **Chatbox status**: your own status messages, one per line, taking turns every N seconds (default 10). Fresh installs start with **Welcome to OSC Stats!**. They show as the **Status message** card on the Stats tab. **Next message** skips ahead.
  - Fresh configurations enable **Status message** as the only chatbox card. Choose more cards from **Stats**.
- **VRChat**:
  - **Crash relaunch** (on by default): when VRChat closes without its normal quit (its log has no "HandleApplicationQuit"), OSC Stats starts it again through VRChat's own launcher, straight into the instance you were in. It prioritizes VR when SteamVR is running and otherwise uses the previous mode. **Wait before relaunching** (0–60 s, default 5). Closing VRChat yourself never relaunches it, and it stops after 3 relaunches in 10 minutes. **Rejoin last instance** starts VRChat into your last instance by hand. If VRChat is already open, it sends you an **invite** back to the instance you were in before the current one instead (for example after being sent home); accept it in VRChat's notifications. That needs your VRChat login.
  - **Avatar height**: your avatar's eye height in meters, received over VRChat OSCQuery. The **Avatar height** card on the Stats tab (`{avatarHeight}`) shows it in the chatbox or overlay.
  - **VRCFaceTracking**: open VRCFaceTracking from the VRChat tab and configure the module for your hardware there. Enable OSC in VRChat and use a compatible avatar. OSC Stats and VRCFaceTracking use separate receive ports through OSCQuery. VRChat's native eye and face tracking status is shown when the game reports it. Turn **Use OSCQuery** off only to use the legacy port 9001 receiver.
    - Changing the target eye height enables enforcement through VRChat's native `/avatar/eyeheight` OSC endpoint. Both sliders run from 0.03 to 10.00 m in 0.01 m steps. VRChat and the current world still control the allowed range.
  - **Sleep and exit avatar** asks **Are you sleeping?** after 10 seconds to 60 minutes of inactivity. Sleep Mode starts after 15 seconds without an answer and wakes after a configurable period of movement. **Sleep mode now** starts or ends sleep manually while VRChat is running. Sleep Mode can use a custom VRChat status message, mute the default Windows communications microphone, or temporarily change SteamVR resolution to a saved percentage. The previous status and resolution return when you wake. Sign in to use automatic presence and exit avatar changes.
  - **VRChat accounts**: save up to three sessions and switch from the VRChat tab. Each account has its own auto-invite and auto-accept list. Windows encrypts the sessions for the current Windows user. Login uses the password and 2FA only to authenticate with VRChat.
  - **Instance players**: scroll through the current lobby, then select a player to view their bio and available avatar information. The profile has auto-accept, friend, mute, block, and avatar visibility controls. The SteamVR action is **VRChat: open the instance player list**.
  - **Auto invite**:
    - **Ask about other invite requests** shows the requester’s name and icon and lets you accept or deny the request while Auto Invite is on.
    - **Auto invite the whitelist**: when someone on your whitelist sends you an invite request, they get an invite to your instance right away. **Choose people ▾** opens a dropdown of your VRChat friends with a search box; tick everyone who should be on the list. Their names are listed under the button.
    - **Reply to everyone else** (optional): other people's invite requests get your own **reply message**. Click **Save message to VRChat** after changing it; it's stored in one of your 12 VRChat "request invite" reply slots, and VRChat allows a change once an hour.
    - **Show incoming invite prompts** shows the sender’s name, icon, and world, with **Join** and **Decline**. VRChat opens the invite only when you select **Join**.
    - Notifications arrive instantly through VRChat's pipeline, or are checked every 20 s if that can't connect.
  - The VR panel has a **VRCHAT** tab with crash relaunch, **REJOIN LAST INSTANCE**, a target eye height slider, your account, the invite switches, and a scrollable **Edit invite list**.
- **Discord**: real mute / deafen / push-to-talk control through Discord Client Local RPC, VR popups (**Popups from**: None, Vencord / Vesktop or the Discord app; popup position and test popup), custom emotes and Rich Presence.
- **Input**: choose the **100% Full size**, **80% Tenkeyless**, or **65% Compact** OSC Stats keyboard layout and set its display scale. Choose a key color from the spectrum. The keyboard automatically picks a contrasting label color.
- **Options**: OSC address and port, chatbox update rate, FPS settings, LibreHardwareMonitor sensors, tray behavior, **Updates**, logs, and separate **Reinstall**, **Repair**, and **Uninstall** buttons under **App maintenance**.
- In desktop **Options → App maintenance**, **Choose setup file** installs the version from a local OSC Stats Setup executable into the current app folder. OSC Stats restarts with the existing settings and SteamVR bindings.
  - **Colors**: your own **accent**, **background**, **panel** and **text** colors, set with the full color picker and VR accent wheel, plus **Reset colors**. All other shades are mixed from these four. The SteamVR panel changes right away; this window after **Restart OSC Stats**.
- **Right panel**: a live chatbox preview with the x/144 character count, an overlay preview, the overlay on/off switch, and status for VRChat, SteamVR, LibreHardwareMonitor and desktop FPS.

Desktop and SteamVR settings save to `config.json` next to the executable. This includes overlay visibility and attachment, the chatbox send switch, and the keyboard's position and pin. OSC Stats keeps the previous settings in `config.json.bak` and uses it if the main file is missing or unreadable. Close OSC Stats before editing the file by hand.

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

The **Discord** tab can mute, deafen and push-to-talk through Discord Client Local RPC. **Connect to Discord voice** is off by default and can be changed from the desktop or SteamVR Discord tab.

1. **One-time authorization:** have the application owner invite the Discord account to the OSC Stats Discord application as an **App Tester**, and accept the invite. Open Discord desktop, turn on **Connect to Discord voice**, and approve OSC Stats when Discord asks.
2. **Controls:** use the **Mute / unmute**, **Deafen / undeafen** and **Hold to talk** buttons on the tab, or the SteamVR buttons and dashboard switch. The **Push-to-talk** switch directly changes Discord RPC between Push-to-Talk and Voice Activity mode.
3. **Auto push-to-talk in VR** (on by default):
   - Once VRChat is running in VR (steady for 4 seconds), the push-to-talk action becomes active without changing your current Discord mute state. Holding it temporarily unmutes you, then restores that state.
   - When VRChat closes or leaves VR, the current Discord mute state is left alone.
   - Discord stays on Voice Activity; the hold action temporarily unmutes a muted mic.
- **Discord PTT follows SteamVR** is optional and off by default. When enabled, SteamVR connecting changes Discord's own input mode to Push to Talk; SteamVR disconnecting changes it back to Voice Activity through Local RPC.
- **Staying in sync:** OSC Stats polls Discord's actual `mute` and `deaf` settings through RPC. **Reconnect / authorize** restarts the local authorization if the connection is lost.
- **Cancelling authorization:** if the Discord prompt is declined or cancelled, use **Reconnect / authorize** or turn the connection off and back on to try again.
- **OAuth redirect:** In the Discord Developer Portal, add `http://127.0.0.1/callback` under **OAuth2 → Redirects**. OSC Stats sends that exact desktop redirect URI when exchanging the RPC authorization code.
- **Logs:** Choose **Open logs folder** in desktop or SteamVR **Options** to open File Explorer at `%APPDATA%\OSCStats\logs`. The first lines in `log.txt` identify the build and executable. Look for entries beginning with `SteamVR`, `Calibration driver`, `Calibration`, `Discord RPC`, or `LibreHardwareMonitor` when troubleshooting. OSC Stats keeps the current and previous run.

### Discord popups in VR

Your Discord notifications (messages, calls) pop up in SteamVR just below eye level. Pick where they come from with **Popups from** on the Discord tab:

- **None** (default): no Discord popups.
- **Vencord / Vesktop:** from Vesktop's XSOverlay add-on (details below). No XSOverlay needed.
- **Discord app:** from the normal Discord desktop app, through Discord Local RPC. Discord sends OSC Stats each notification it would show you, so muted channels, Do Not Disturb and the chat you're looking at work the same as Discord's own notifications.
  - The first time, Discord asks you to approve OSC Stats. The approval is saved (encrypted, only for your Windows account) and renews itself. **Reconnect RPC** asks again if you declined.
  - Your Discord account must be an **App Tester** of the OSC Stats Discord application (the same as for voice controls). Otherwise the Discord tab says Discord didn't allow notifications.
  - Vesktop's own RPC (arRPC) doesn't send notifications, so use **Vencord / Vesktop** there.

The rest of this section describes the popups themselves (both sources) and the Vesktop add-on.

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

- **Vesktop requirements:** [Vesktop](https://vesktop.dev) with its **XSOverlay** add-on turned on (Vesktop → Settings → Plugins → XSOverlay). The XSOverlay app itself is **not** needed. The Discord tab shows a warning until the add-on is set up.
- **Port:** OSC Stats listens on the add-on's default port (42070), so nothing in Vesktop needs changing.
- **If XSOverlay is running:** it holds port 42070. OSC Stats takes over automatically once XSOverlay closes.
  - To run both, set another port on the Discord tab and click **Point Vesktop at OSC Stats**, with Vesktop closed. Then turn on **Also send them to XSOverlay**.
- **Test:** click **Send a test popup** to see one in your headset.

### Discord Rich Presence

While VRChat runs, your Discord profile shows what you're doing, for example **"Popcorn Palace · Friends+ · 4/32 · 90 fps"**, plus how long you've been in VRChat.

1. **Turn it on:** switch on **Show VRChat on my Discord profile**, or use the **Discord Rich Presence on / off** SteamVR button. OSC Stats uses its built-in Discord application ID; no setup is needed.
2. **Customize:** set Line 1 and Line 2 with any `{placeholder}`.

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

## Stream

In the **Stream** tab, select **Sign in to Twitch** and complete the device-code authorization in your browser. Leave the channel field blank to read your own chat, or enter another channel's Twitch username.

Turn on the chat overlay and attach it to your headset, left hand, or right hand. The desktop app and SteamVR dashboard both have sliders for position, rotation, window scale, and font size. Choose the font family in the desktop tab. Each attachment keeps its own position, rotation, and window scale.

**Prioritize desktop rendering** is off by default. It gives desktop capture higher CPU priority and uses finer frame timing while the desktop is visible. The VR desktop's frame rate is set on the VR menu's **Desktop** tab or under **Overlay Rendering → Desktop environment**, and **Options → Resource usage** presets can cap it further.

Search recent messages in **Twitch chat**. In SteamVR, select a message to open actions for its author or delete that message. **Moderation** also lists recent chatters and supports timeout, ban, and untimeout/unban. The timeout starts at **600 seconds** and can be edited. Deleted messages disappear from the chat views. Twitch requires you to own or moderate the channel.

Select **Mod users** beside **Moderation** to add a Twitch moderator by username in your own channel. Use **Authorize Twitch** if prompted to grant access to manage moderators.

Twitch chat shows badge icons, viewer name colors, white message text, and inline emotes. It highlights broadcaster mentions, Channel Points redemptions, follows, subscriptions and gifts, Bits, and Hype Train updates. Use **Authorize Twitch** to grant the additional permissions. In **Alert Popups**, choose which Twitch activity generates headset notifications.

Under **Stream → Tests**, try each chat highlight locally and preview each supported headset alert. Test popups appear in SteamVR even if the corresponding automatic alert is off.

Under **Stream → Chat Overlay**, adjust the width, height, and background opacity of the **Chat** panel. The default opacity is 55%.

Under **Overlay Rendering**, set resolution and antialiasing separately for the keyboard, notification popups, Now Playing, calibration prompts, and Twitch chat. Each overlay can also save a DLSS or FSR version preference. SteamVR overlays render natively because DLSS, FSR, and Frame Gen require game frame data. Keyboard latency reduction increases input polling while the keyboard is open.

In the SteamVR dashboard, select a text field to open the floating OSC Stats keyboard. It faces you when it opens and holds that angle as you move your head. It follows the dashboard’s lower edge until you select **Pin**. The keyboard catches pointer clicks across its front, including blank areas between keys. Grip it and push or pull to change its depth, lift or lower to change its height, move left or right to resize, or turn the controller to tilt and roll it. **Input → Keyboard rotation** adjusts pitch and yaw up to 60° and roll up to 180° in either direction. Grip rotation updates those sliders when you release. While dragging the panel, vertical scrolling adjusts depth and horizontal scrolling adjusts width. You can also use the trigger to drag the top handle or the **↔** resize handle. Either controller can type, and holding a letter or Backspace repeats it. Select another control, switch tabs, or press **Done** to dismiss the keyboard. Change the layout, display scale, or key color under **Input**. On the VR desktop, the keyboard types into Windows: it opens when you click into a text field and closes when you click elsewhere, and the **Win** keys press the Windows key so you can type into Start.

## LibreHardwareMonitor (CPU temp and any other sensor)

OSC Stats reads LibreHardwareMonitor's sensors through its **Remote Web Server** (port 8085, at `http://127.0.0.1:8085/data.json`).

- OSC Stats starts an installed LibreHardwareMonitor in the tray when local sensors are enabled and the monitor is stopped. Closing its window returns it to the tray. Enable **Run On Windows Startup** in LibreHardwareMonitor to let OSC Stats reuse its Windows startup task for silent elevated launches.
- To install or start LibreHardwareMonitor manually, use Options → Hardware → **Install / start**.
- To add a sensor, go to Options → Hardware → Sensors and add one line per sensor: `placeholder = auto` or `placeholder = SensorId`. **Open sensor list** shows every sensor. For example:
  ```
  ramStickTemp = /memory/dimm/1/temperature/0
  nvmeTemp = /nvme/2/temperature/0
  ```
  You can then use `{ramStickTemp}` and `{nvmeTemp}` in any line.

## Keybinds

Keybinds are **SteamVR controller buttons**, set in SteamVR's keybinds.

- **Open the keybinds:** use the **⌨ Keybinds** button in the window's right-hand panel (it jumps to Options → Keybinds), or **KEYBINDS** on the SteamVR dashboard panel (it opens SteamVR's bindings screen in VR).
- Launching, updating, reinstalling, and repairing OSC Stats preserve existing SteamVR action and binding files. Fresh installs write embedded defaults on first launch.
- **Stat cards:** in a card's Customize panel, pick **SteamVR button → Custom toggle 1–6**, then bind that toggle in SteamVR. Several cards can share one toggle.
- **Actions you can bind:**
  - show / hide overlay
  - chatbox stats on / off
  - move overlay
  - pause for chatting
  - Custom toggle 1–6
  - Discord mute, deafen, push to talk (hold) and Rich Presence on / off
  - show / hide the battery overlay
  - Playspace: drag the space (left or right hand) and reset the space
  - Playspace calibration: trigger click

**Default controller bindings:**
- **Left thumbstick click:** turns chatbox stats on/off.
- **Right thumbstick click:** shows or hides the stats overlay.
- **Right trigger click:** capture the floor for a single-controller floor or height calibration after starting it with the relevant button.
- This works on Quest, Index, Windows Mixed Reality and HP Reverb. The Vive wand uses its trackpad click instead.
- With Virtual Desktop hand tracking, double-pinch the left hand to show or hide the overlay and pinch the right hand for calibration.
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
   - **Playspace: drag the space (left / right hand)** and **Playspace: reset the space**
   - **VRChat: open / close the instance player list** opens the roster in game. Press it again to close it.
   - **Open / close the OSC Stats menu** opens the full OSC Stats menu in game, with a **Close** tab above its top-right corner. Press it again to close it.
   - Both menus work while the SteamVR dashboard is open. Without the dashboard, point with OSC Stats' laser and pull the trigger on either hand to switch hands.

## Updates

A few seconds after it starts, OSC Stats checks this repo's [Releases](https://github.com/LittleMaiden/OSC-Stats/releases) for a newer version when **Automatic updates** is enabled (the default). If one is found, the same prompt appears in the desktop UI and the SteamVR dashboard:

- **Update now**: downloads the release zip, closes, copies the new files in and starts again. Your `config.json` is never touched.
- **Decline**: dismisses that version. A newer version will still be offered.

Accepting or declining in either UI closes the prompt in both. Nothing is downloaded unless you choose **Update now**. Turn automatic checks off, or check manually, on the **Options** tab under **Updates**.

## License

MIT, see [LICENSE](LICENSE). OSC Stats includes Valve's OpenVR SDK (BSD 3-clause). Its notice and other credits are in [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt).
