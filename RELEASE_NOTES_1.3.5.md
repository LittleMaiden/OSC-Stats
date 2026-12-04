# OSC Stats 1.3.5

Changes since 1.3.0.

## Desktop and VRChat

- The SteamVR dashboard shares a desktop view with the in-game overlay. Use the toolbar to switch monitors, return to Settings, pin the display in game, or open the OSC Stats keyboard. The desktop view defaults to 60 FPS, with resolution, antialiasing, and refresh rate controls in **Overlay Rendering**.
- The VRChat tab includes an instance roster, a silent idle prompt, optional sleep status and microphone muting, exit avatar selection, and saved player safety presets. The instance roster also has a SteamVR Input action.
- Up to three encrypted VRChat sessions can be saved. Each has its own auto-invite and auto-accept list.
- The Chat tab has a typed composer on desktop and in VR. New configurations use only the Status message card in the chatbox. SteamVR personal bindings and custom tab order are preserved.

## Playspace and SteamVR

- **Space Drag** uses the bundled OSC Stats SteamVR driver. Install or repair it from **Options → Tracking drivers**, then restart SteamVR. Hold the bound left- or right-hand button to drag and release it to stop. The room boundary stays anchored while you drag.
- **Use both controllers for the floor** captures their average height after both controllers track steadily on the floor for one second. This mode is off by default and needs no trigger press when enabled. Two-controller tracking may be slightly inaccurate.
- **Manual** and **Auto** floor height modes both offer **−** and **+** buttons that move the floor by 0.01 m per click. **Auto** also measures standing height after **Fix Floor**.
- Selecting a text field in the SteamVR dashboard opens the OSC Stats keyboard. **Input**, immediately before **Options**, has key color and display scale settings and three layouts. **100% Full size** is the default, with **80% Tenkeyless** and **65% Compact** also available. The VRChat invite dropdown supports keyboard search.

## Tracking and devices

- The calibration **Reference** and **Target** dropdowns use the names from **Devices** and remember the selected pair. At startup, OSC Stats waits for both saved devices to track, then starts a single 15-second calibration capture.
- **Options → Tracking drivers** installs the OSC Stats fork of the Space Calibrator SteamVR driver for calibration and Tracking Estimation. If a driver is already installed, **Check existing driver** reports its status. OSC Stats reuses compatible protocol 4 drivers.
- **Turn off** powers down supported trackers from **Devices** on desktop and in SteamVR. The far-right switch controls whether a device appears on the battery overlay.

## Stream

- The **Stream** tab on desktop and in SteamVR adds Twitch sign-in, recent chat, and a chat overlay. Select **Sign in to Twitch** and confirm the device code in your browser. Leave the channel blank to read your own channel's chat.
- Attach the chat overlay to your headset or either hand. Both views have position, rotation, window scale, and font size controls. Choose the font family on desktop.
- Search recent messages or open the searchable, scrollable **Moderation** list. Select a chatter to time them out or ban them. The timeout field starts at **600 seconds** and is editable. Moderation requires ownership of the channel or moderator access.
- **Mod users**, next to **Moderation**, adds a moderator by username. Twitch requires the broadcaster to authorize moderator management.
- Twitch chat shows badge icons, viewer name colors, white message text, and highlights for broadcaster mentions and replies. Authorize Channel Points access to show redemptions in your own channel.

## Discord and hardware monitoring

- **Connect to Discord voice** is off by default on desktop and in SteamVR. Before enabling it, accept an **App Tester** invitation for the Discord application. Turning the toggle off closes the voice RPC connection. Discord notifications from the Vesktop add-on appear as native SteamVR popups.
- OSC Stats starts an installed **LibreHardwareMonitor** in the tray when local sensors are enabled. Closing its window sends it back to the tray. Enable **Run On Windows Startup** in LibreHardwareMonitor to make its Windows startup task available for silent elevated launches.

## Appearance and diagnostics

- **Options** is the first desktop tab. The floating SteamVR keyboard has a translucent panel and transparent back. While holding grip, push or pull to move it in depth, slide left or right to resize it, or rotate the controller to turn the panel.
- The keyboard follows the SteamVR dashboard unless pinned. Either controller can type, and held keys repeat where appropriate.
- **VRChat → VRCFaceTracking** opens the companion app and shows tracking status. OSCQuery gives OSC Stats its own receive port so it can share VRChat's OSC output with VRCFaceTracking.
- **Overlay → Now Playing** has an on/off switch, position and rotation controls, and a sample preview. Popups hide internal media IDs and recognize ScoreSaber replays when the replay tab is visible in the browser.
- **Options → App maintenance** offers separate **Reinstall**, **Repair**, and **Uninstall** buttons on desktop and in SteamVR. Reinstall and Repair keep your existing bindings and restore missing defaults. Uninstall removes the app and keeps your settings, logs, and separately installed drivers.
- Light mode is the default on desktop and in the SteamVR dashboard. The floating stats and battery overlays default to white text on black in light mode. Custom overlay colors and opacity are preserved.
- **Open logs folder** in desktop or SteamVR **Options** opens File Explorer at `%APPDATA%\OSCStats\logs`. Startup logs identify the exact build and executable. Logs also report SteamVR connection and device detection, calibration driver discovery and protocol checks, calibration results, Discord authorization, and LibreHardwareMonitor startup.

See the [main README](README.md) for setup and keybinds.
