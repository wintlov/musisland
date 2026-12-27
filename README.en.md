# ORBIT

An island at the top of the screen for Windows 11. It shows the music playing in any player and keeps a file shelf, clipboard history, widgets and iPhone file sharing close at hand.

*Українською: [README.md](README.md). The app's interface is in Ukrainian.*

## Features

- **Music from any player** (YouTube Music or SoundCloud in a browser, Spotify, and anything else that shows up in Windows media controls):
  - cover, seek bar, playback buttons, shuffle and repeat (when the player supports them);
  - an equalizer driven by the player's sound;
  - synced lyrics ([lrclib.net](https://lrclib.net)), including full screen;
  - swipes, wheel volume, hotkeys and listening stats.
- **File shelf:** drop files on the island and drag them out into any app. Only links are kept: originals are never copied or moved.
- **Quick actions:**
  - ZIP, photo resize, JPG/PNG conversion;
  - metadata removal, text recognition (OCR);
  - rename, sort received files.

  The original file is never changed.
- **Clipboard history:** a tab in the island and a separate **Win+Alt+V** window that never takes focus and can be dragged. Optionally **Win+V** opens it instead of the Windows clipboard. The history is encrypted, and passwords from password managers are not recorded. Click the icons of several entries to paste them all at once. Off by default.
- **Screenshots:** **Print Screen** freezes the screen so you can select an area, draw on it, hide private details (blur, pixels, black or white), read text from the picture offline (Ukrainian, English, Russian), then copy, save or shelve it. Off by default.
- **Pick your features:** each one, even the island itself, can be turned off separately.
- **Quick search:** **Alt+Space** opens a bar that finds apps, files and ORBIT actions and does sums. The list of file names stays on your PC and is deleted when you turn search off; file contents are never read. Off by default.
- **Widgets:** timer and reminders (they survive a reboot), PC status and the status of your server.
- **AirBridge, file sharing with iPhone,** through the free LocalSend app on your Wi-Fi network. Nothing is received without your consent. Off by default.
- **Window theme:** follow the system, dark or light. The island itself is always dark.
- **Multiple monitors:** the island sits exactly centred on the chosen monitor and stays sharp at any scale.
- **Every feature can be turned off** in the settings. Hotkeys of disabled features are released for other apps.

## Install

Download `ORBIT-setup-X.Y.Z.exe` from [Releases](../../releases) and run it. You need neither admin rights nor a separate .NET install. Updates arrive on their own, after you confirm them. Updating from musisland 1.x keeps all your settings.

> The installer is not code-signed, so Windows SmartScreen may warn you: "More info" → "Run anyway".

## Usage

| Action | How |
|---|---|
| Show / hide | `Alt+Shift+M` or click the tray icon |
| Expand the island | hover over it |
| Change track | drag the cover sideways or swipe with two fingers on the touchpad |
| Player volume | mouse wheel over the island |
| Put files on the shelf | drag them to the island |
| Island ↔ thin strip while music plays | `Alt+Shift+N`; in Automatic mode it switches by itself while the player window is visible |
| Quick search | `Alt+Space` (enable it in settings first) |
| Screenshot | `Print Screen` (enable it in settings first) |
| Clipboard window | `Win+Alt+V` (or `Win+V` if enabled in settings) |
| Paste next queued item | `Alt+Shift+V` |
| Full-screen lyrics | double-click the island |
| Settings, stats, player choice | right-click the tray icon |

**AirBridge:**
1. Install **LocalSend** on the iPhone and connect both devices to the same Wi-Fi network.
2. Turn AirBridge on in the "Пристрої" (Devices) tab.
3. When Windows asks for firewall permission, allow **private** networks only.

Received files are saved to `Downloads\ORBIT` and appear on the shelf.

## Privacy

- All data stays in `%APPDATA%\musisland` on your PC.
- The clipboard history and the AirBridge key are encrypted with DPAPI, so only your Windows account can read them.
- lrclib.net receives only the track title, artist and duration.
- Weather (if enabled) comes from [Open-Meteo.com](https://open-meteo.com) (CC BY 4.0). It receives only the city you typed and its coordinates, and only while the Widgets tab is open.
- The Glass style takes a tiny blurred snapshot of the screen area under the island once a second. It stays in memory only.
- The equalizer analyses sound on the fly and records nothing.
- AirBridge works on the local network only. Port 53317 is open only while AirBridge is on.
- The update check calls the GitHub API (`wintlov/musisland`).

## Uninstall

1. Windows Settings → Apps → Installed apps → **ORBIT** → Uninstall.
2. The uninstaller asks whether to delete your data too: settings, stats, shelf, clipboard history and the AirBridge key. "No" keeps them for a future install.
3. The autostart entry is always removed.

Files received from the iPhone (`Downloads\ORBIT`) and the firewall rule Windows created with your permission are not removed automatically. To remove the rule:

```powershell
Get-NetFirewallApplicationFilter -Program "$env:LOCALAPPDATA\Programs\musisland\musisland.exe" | Get-NetFirewallRule | Remove-NetFirewallRule
```

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download), plus [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer.

```powershell
dotnet run                                  # run from source
.\build.ps1                                 # publish\musisland.exe + dist\ORBIT-setup-<version>.exe
dotnet run --project tests/ShelfCheck       # automated checks
```

## License

[MIT](LICENSE). Third-party components: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
