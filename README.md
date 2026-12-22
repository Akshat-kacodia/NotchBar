<img src="assets/logo.png" width="112" alt="NotchBar logo">

# NotchBar

A notch for Windows and Mac: music, lyrics, files and clipboard, one hover away. It stays out of the way until your mouse touches the top edge of the screen.



https://github.com/user-attachments/assets/2c9a1f47-2c4d-403d-b3a1-7b14b963b294



It is one small app for each system, with no account and no telemetry. The two are written separately, so each feels at home where it runs.

**Download it from [the NotchBar website](https://akshat-kacodia.github.io/NotchBar/)**, or from the [Releases page](https://github.com/Akshat-kacodia/NotchBar/releases).

- [NotchBar for Windows](#windows)
- [NotchBar for Mac](#mac)

# Windows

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
- **Claude Code approvals:** when an agent asks for permission, the bar drops down so you can allow or deny it
- **On the desktop:** a movable clock, weather and next plan, plus an optional dock: drag icons to arrange or remove them, right-click for windows and options, and a red dot when an app wants attention

## Run it

You need 64-bit Windows 10 or 11.

1. Download `NotchBar-Setup.exe` from [the website](https://akshat-kacodia.github.io/NotchBar/) or the [Releases page](https://github.com/Akshat-kacodia/NotchBar/releases) and open it.
2. If Windows says it protected your PC, press **More info**, then **Run anyway**. It asks because the app is not signed.
3. Press **Install**. NotchBar starts, and it is in the Start menu from then on. Move the mouse to the top centre of the screen.

The setup needs no administrator rights: it installs into your own user folder. To update, run a newer setup; your notes and settings stay. To remove it, use Settings > Apps. The Releases page also has `NotchBar-windows.zip` if you'd rather not install anything.

To build it yourself instead, download this repository and double-click `build.bat`. It uses the C# compiler that is already part of Windows, then starts the app.

If you built it yourself, double-click `install.bat` to add it to the Start menu and the desktop. Keep the folder where it is afterwards, since the shortcuts point to it.

Windows may warn about an unknown publisher, because the app is not signed. To quit, use the tray icon or Settings (the gear in the bar).

| Shortcut | What it does |
|---|---|
| Ctrl+Alt+Space | Search (Ctrl+Alt+Home or Ctrl+Alt+B if that is taken) |
| Ctrl+Alt+R | Start or stop recording |

## Approve Claude Code from the bar

Open Settings, press **Claude Code**, then **Connect Claude Code**. NotchBar adds a hook to your Claude Code settings (`.claude\settings.json` in your user folder) and keeps a copy of the old file next to it. New Claude Code sessions then send their permission requests to the bar.

Each request shows the command, file or page, with **Allow**, **Deny** and **Answer in terminal**. If NotchBar is closed, or nobody answers within 3 minutes, Claude Code asks in the terminal as usual. There is no "always allow" button, on purpose. Press **Disconnect** to remove the hook.

## Privacy

Everything you save stays in the `data` folder next to the app, locked to your Windows account with Windows' own encryption, so other accounts on the PC cannot read it. Clipboard history is kept in memory only, except items you pin. Copies that password managers mark as private are skipped.

The app goes online for these only:

- **Weather:** Open-Meteo receives the coordinates of the city you choose, and its name when you change it.
- **Lyrics:** LRCLIB receives a song's title, artist, album and length, only while the Music tab is open. You can turn lyrics off.
- **Send to phone:** a link on your own network that works only while you are sharing. Files are encrypted from the laptop to the phone. The key is inside the QR code and never travels over the network, so others on the same Wi-Fi see only scrambled data.

Claude Code requests never leave your computer: they travel over a local connection that needs a secret kept in the `data` folder.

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
| `src/Agents.cs`, `src/hook/Hook.cs` | Claude Code approvals, and the helper Claude Code runs |
| `src/Logic.cs` | Reading times and sums from text |
| `src/Services.cs` | Media, volume, brightness, weather, installed apps |
| `src/Ui.cs` | Colours, icons, styles, shared controls |
| `src/Native.cs` | Windows API calls and the log |
| `installer/NotchBar.iss` | The setup file, built with Inno Setup |

# Mac

Needs macOS 14 (Sonoma) or newer, on Apple silicon or Intel. On a MacBook with a notch it grows out of the notch. On any other Mac it is a small pill at the top.

## What the Mac version does

- **Screenshots go to the clipboard:** take one as usual and paste it straight away. The file is still saved.
- **Clipboard history:** the last 50 things you copied, with search and pins. A click copies one again, then press ⌘V.
- **Music:** Spotify and Apple Music, with controls and lyrics that follow the song
- **Files:** park files on the notch, drag them out, AirDrop them, or send one to any phone with a QR code
- **Copy text:** capture part of the screen and get its words
- **Show desktop:** hides every window, and brings them back
- **Claude Code approvals:** permission requests drop down from the notch with Allow and Deny. Turn it on in Settings.
- **Calendar** with reminders, a **focus timer**, weather, notes, volume and keep awake

There are no desktop widgets, dock or app search, because the Mac has its own.

## Install it on a Mac

1. Download `NotchBar-mac.dmg` from [the website](https://akshat-kacodia.github.io/NotchBar/) or the [Releases page](https://github.com/Akshat-kacodia/NotchBar/releases) and open it.
2. In the window that opens, drag NotchBar onto the Applications folder.
3. Open NotchBar from Applications. The Mac says it could not check the app. Press Done.
4. Open **System Settings > Privacy & Security**, scroll down, and press **Open Anyway** next to NotchBar.

Step 4 is needed once for each version, because the app is not notarized. That takes a paid Apple developer account.

| Shortcut | What it does |
|---|---|
| Control+Option+N | Open NotchBar |
| Control+Option+V | Open the clipboard |

## What it asks for

| Permission | Why | If you say no |
|---|---|---|
| Desktop folder | To notice new screenshots | Screenshots are not copied |
| Control Spotify or Music | To show and control the song | No music in the notch |
| Clipboard, on Macs that ask | To keep the history | No history |

It never asks for Accessibility, Screen Recording or Full Disk Access. After an update the Mac may ask again, because the app is not signed with an Apple account.

Notes, plans, pins and settings stay in your Mac account's private Library folder, which other accounts cannot open. Weather, lyrics and Send to phone go online as described for Windows, except that lyrics are looked up for every song that starts.

## Build it yourself

With Xcode 16.3 or newer, run `bash mac/build.sh`. The app appears in `mac/build`. Then `bash mac/dmg.sh` makes the disk image (install `create-dmg` with Homebrew for the drag-to-Applications window). Without a Mac, GitHub builds it on every push: see the Actions tab. Pushing a tag such as `v1.0` puts both the Mac and Windows apps on the Releases page.

| File in `mac/Sources` | What is in it |
|---|---|
| `NotchBar/NotchWindow.swift` | Finding the notch, opening and closing |
| `NotchBar/NotchView.swift`, `NotchBar/Pages.swift` | Everything you see |
| `NotchBar/Player.swift` | Spotify and Apple Music |
| `NotchBar/Shots.swift` | Copying screenshots, and text from the screen |
| `NotchBar/Clips.swift` | Clipboard history |
| `NotchBar/Phone.swift` | File shelf and Send to phone |
| `NotchBar/Agents.swift` | Claude Code approvals, and the script Claude Code runs |
| `NotchBar/Planner.swift`, `NotchBar/Machine.swift` | Plans, focus, battery, volume, weather |
| `NotchBarCore` | Lyrics matching and other logic, with tests in `mac/Tests` |
