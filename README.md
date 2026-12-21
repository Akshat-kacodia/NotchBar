<img src="assets/logo.png" width="112" alt="NotchBar logo">

# NotchBar

A notch for Windows: music, lyrics, files, clipboard and search, one hover away. It stays out of the way until your mouse touches the top edge of the screen.

It is one small app of under 500 KB. There is nothing to install, no account and no telemetry.

## What it does

- **Home:** what is playing, weather, notes, today's plan, battery and quick actions
- **Music:** full controls and lyrics that follow the song, for Spotify and other music apps
- **Files:** park files and drag them out later, or send them to your phone by scanning a QR code
- **Clipboard:** searchable history of text and images, click to paste, pin what you reuse
- **Search:** apps, files, code projects and quick sums from one box
- **Calendar:** a month view with plans; a plan with a time reminds you before it starts
- **Controls:** volume, brightness, dark mode, stay awake, and screen recording with sound
- **Focus:** timed sessions with breaks, background sound, a daily goal, and optional blocking of apps and sites
- **Copy text from the screen:** drag over a video, image or error message to copy its words
- **On the desktop:** a movable clock, weather and next plan, plus an optional dock

## Run it

You need 64-bit Windows 10 or 11.

1. Download this repository.
2. Double-click `build.bat` to build `NotchBar.exe`. It uses the C# compiler that is already part of Windows, then starts the app.
3. Move the mouse to the top centre of the screen.

To open it like any other app, double-click `install.bat`. It adds NotchBar to the Start menu and the desktop. Keep the folder where it is afterwards, since the shortcuts point to it.

Windows may warn about an unknown publisher, because the app is not signed. To quit, use the tray icon or Settings (the gear in the bar).

| Shortcut | What it does |
|---|---|
| Ctrl+Alt+Space | Search (Ctrl+Alt+Home or Ctrl+Alt+B if that is taken) |
| Ctrl+Alt+R | Start or stop recording |

## Privacy

Everything you save stays in the `data` folder next to the app. Clipboard history is kept in memory only, except items you pin, which are saved unencrypted. Copies that password managers mark as private are skipped.

The app goes online for these only:

- **Weather:** Open-Meteo receives the coordinates of the city you choose, and its name when you change it.
- **Lyrics:** LRCLIB receives a song's title, artist, album and length, only while the Music tab is open. You can turn lyrics off.
- **Send to phone:** a link on your own network, not encrypted, that works only while you are sharing.

## Known limits

- The frosted glass is a picture taken when the bar opens, so it does not follow a video playing behind it.
- The dock is new and lightly tested.
- Blocking a site minimises the browser. It cannot close a single tab.

## The code

Plain C# and WPF with no packages. It is written in C# 5 syntax so that the compiler inside Windows can build it.

| File | What is in it |
|---|---|
| `src/Bar.cs` | Opening, closing, the pill, tabs, drag and drop |
| `src/Panels.cs` | Home, Calendar, Files, Controls, Settings |
| `src/Looks.cs` | The pill, pop-ups, sound bars, frosted glass, album glow |
| `src/Dock.cs` | The dock, and matching open windows to apps |
| `src/Send.cs`, `src/PhoneShare.cs`, `src/Qr.cs` | Send to phone: the page, the local link, the QR code |
| `src/Focus.cs`, `src/Noise.cs` | Focus sessions, breaks, blocking, history, background sound |
| `src/ScreenText.cs` | Copy text from the screen |
| `src/Music.cs`, `src/MusicPage.cs` | The music card on Home, and the Music tab |
| `src/Lyrics.cs` | Finding lyrics on lrclib.net |
| `src/Recorder.cs` | Screen recording |
| `src/Widgets.cs` | Desktop clock, weather and next plan |
| `src/Search.cs`, `src/Finder.cs` | Pinned apps and search: apps, projects, files, sums |
| `src/Clips.cs` | Clipboard history, pins, click to paste |
| `src/Reminders.cs` | Alerts for plans with a time |
| `src/Logic.cs` | Reading times and sums from text |
| `src/Services.cs` | Media, volume, brightness, weather, installed apps |
| `src/Ui.cs` | Colours, icons, styles, shared controls |
| `src/Native.cs` | Windows API calls and the log |


