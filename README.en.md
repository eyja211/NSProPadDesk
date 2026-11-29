# NS Pro Pad Desk · Astral Console

[简体中文](README.md) | **English** | [日本語](README.ja.md)

A lightweight Windows 11 x64 desktop remote and anime astral-tech HUD companion for the Bluetooth **Nintendo Switch Pro Controller** (`057E:2009`). Built as a portable, zero-driver utility, it lets you switch out of fullscreen games, move the mouse, manage windows, control your PC or dictate text by voice, launch favorite games from a built-in library, and safely shut down—all from the couch, TV, AR glasses, or desktop.

## Key Features

- **Seamless Game ↔ Desktop Switching**: Starts in pass-through Game Mode with zero interference. Hold the square **Capture** button for 1 second to drop to the desktop and take over mouse/keyboard control; hold again to verify and restore your previous game window (if the target window is gone, stays in Desktop Mode and opens Windows Task View). An alternate 1-second `−` + `＋` chord is available in Settings.
- **Anime Astral-Tech Glass HUD**: OLED-friendly dark translucent layered overlay (`WS_EX_LAYERED` + `UpdateLayeredWindow`) with sakura-pink and starlight-cyan accents, custom vector icons, console keycap hints, live CoreAudio system volume gauge, and a radial + bar shutdown confirmation ring—strictly `SWP_NOACTIVATE` so it never steals window focus.
- **Dual-Mode Voice Control & Dictation**:
  - Press `Y` in Desktop Mode (remappable to `L`, `R`, or menu-only; supports 15s auto-sleep Toggle or Push-to-Talk) to summon the floating bottom voice waveform dock.
  - **Offline Voice Commands**: Powered by Windows' built-in `System.Speech` engine with 30+ natural Chinese command groups (window switching, `Alt+Tab`, show desktop, close/maximize/minimize, volume & mute, media playback, browser tabs/navigation, copy/paste/undo, screenshot, return to game, open game library, plus dynamic voice launch for your saved games and custom aliases).
  - **Voice Dictation**: Cleanly releases the local mic and hands off to **Windows 11 Voice Typing (`Win+H`)** by default for high-accuracy neural dictation, with an optional built-in offline dictation mode that injects text directly via `KEYEVENTF_UNICODE` without touching your clipboard.
  - While the voice dock is listening, the left stick and `ZR`/`ZL` still move and click so you can focus any input box; press `X` to switch between Commands and Dictation; saying shutdown only opens the 1.5s hold-`A` confirmation page.
- **Favorite Game Library**:
  - Manage games in the Astral Console (`★ 游戏库` tab): add local `.exe` / `.lnk` / `.url` files, or one-click scan installed **Steam** libraries and desktop shortcuts, with custom voice aliases and ordering.
  - Press `＋` → **Game Library** → `A` (or speak the game name/alias) to launch immediately, **automatically enter true fullscreen** (detects RPG Maker NW.js / Chromium / RGSS / generic engines, triggers native fullscreen `F4` / `Alt+Enter` / `F11` first with strict client-area verification and falls back to true `WS_POPUP` borderless fullscreen for hotkey-less games—never a fake maximized titlebar window—while leaving already-fullscreen games untouched), and automatically return to Game Mode.
- **Anti-Misoperation & Safety**: Automatically releases virtual keys and stops the microphone on disconnect, lock screen, sleep, or returning to a game. Requires all buttons released and sticks centered in the deadzone for 120ms before re-arming. Shutdown requires releasing `A` and then holding `A` continuously for 1.5 seconds.

## Default Controls

Open [按键图.html](按键图.html) in any browser for the full illustrated button map.

| Input | Desktop Mode Action |
| --- | --- |
| Hold Capture (1s) | Toggle Game Mode ↔ Desktop Control (optional `−` + `＋` chord) |
| Left Stick / Right Stick ↕ | Move cursor (acceleration curve) / Scroll vertically |
| `ZR` / `ZL` / `X` | Left click (hold to drag) / Right click / Double-click |
| `＋` | Toggle the 7-item Quick Menu (Task View, Library, Desktop, Voice, OSK, Volume, Power) |
| `Y` | Toggle Voice Input (`X` switches mode while listening, `B` stops) |
| D-Pad / `A` / `B` | Navigate menu or arrows / Confirm (`Enter`) / Cancel (`Esc`) |

## Build & Test from Source

Requirements: **Windows 11 x64** (uses the built-in .NET Framework 4.8.1 C# compiler; no Visual Studio or external SDK needed). Run in PowerShell from the repository root:

```powershell
.\build.ps1 -Test
```

This verifies the SHA-256 checksum of `vendor/SDL3.dll`, compiles `便携版\手柄桌面.exe` with `/warn:4 /warnaserror+`, and runs all 5 automated test suites (state machine routing, disconnect/rearm, shutdown safety, voice parser & game library persistence, and native SDL3 virtual gamepad input).

To run the live Windows desktop integration test (briefly moves the cursor, displays a fullscreen test window, verifies focus preservation, and opens Task View before restoring your previous window):

```powershell
.\build-tests\Tests.exe --windows
```

## Storage & Troubleshooting

- **Settings & Data**: Preferences are stored under `HKCU\Software\NSProPadDesk`. Saved games are stored in `%AppData%\NSProPadDesk\games.tsv` so replacing the portable folder never loses your library. Auto-start registers `NSProPadDesk` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` and can be toggled in Settings.
- **Steam Desktop Layout Conflict**: If a single click fires twice, remove duplicate mouse bindings in Steam under **Settings → Controller → Desktop Layout**. If Capture conflicts with Steam screenshots, switch to the `−` + `＋` chord in Settings.
- **Privilege Level**: Runs as a standard user (`asInvoker`) and only emits input in Desktop Mode; Windows UAC secure desktops remain controlled by Windows.

## Third-Party Libraries & Licensing

Bundles the official [SDL 3.4.20 Windows x64 DLL](https://github.com/libsdl-org/SDL/releases/tag/release-3.4.20) under the zlib license ([vendor/LICENSE.txt](vendor/LICENSE.txt)), verified by SHA-256 at build time.
