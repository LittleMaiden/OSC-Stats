# Privacy Policy

_Last updated: December 12, 2026_

OSC Stats ("the app") is a Windows app that runs on your own PC. **The developer runs no servers and does not collect, receive, store, sell or share any of your data.** There are no analytics or tracking.

## Discord

When you connect Discord, the app talks only to the Discord client running on your PC and to Discord's own API, to:

- read and control your voice state (mute, deafen, push to talk)
- show your Discord notifications as popups in VR, if you turn that on
- read your basic account info (the `identify` permission), to confirm which account is connected

The Discord access token is stored only on your PC, encrypted with Windows (DPAPI) so only your Windows account can read it. Nothing from Discord is sent to the developer or to anyone else. To remove access, disconnect in the app, delete the token files in `%LOCALAPPDATA%\OSC Stats\`, or remove the app under **User Settings → Authorized Apps** in Discord.

## Other data on your PC

Your settings, logs and any other sign-ins you choose to use (VRChat, Twitch) are saved only on your PC, in `%LOCALAPPDATA%\OSC Stats\` and `%APPDATA%\OSCStats\`. You can delete them at any time.

## Other services

Features you turn on connect straight from your PC to the service they use, such as Discord, VRChat, Twitch, emote sites and GitHub (for update checks). Each one's own privacy policy covers that connection.

## Changes

This policy may change when the app is updated. The latest version is always in this file in the [OSC Stats repository](https://github.com/LittleMaiden/OSC-Stats).

## Contact

Open an issue on the [GitHub repository](https://github.com/LittleMaiden/OSC-Stats/issues).
