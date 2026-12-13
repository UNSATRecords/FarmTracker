# UNSAT Records — Farm Tracker

> Louder music, higher notes! Turn up the heat for these boys and girls, if you would be so kind!
> 
> The road to the Forge is long...
> 
> Oh-oh-oh… you won't have to be bored on the road!
> 
> — Castor

**Your loot. Your time. Your profit.**

A lightweight desktop farming analytics and inventory management tool for STALZONE, developed by UNSAT Records.

Built with computer vision, designed for stalkers.

No game memory access. No injection. No automated gameplay. No AI inference at runtime. Just computer vision and numbers.

[![Release](https://img.shields.io/github/v/release/UNSATRecords/FarmTracker?label=version&color=47e0a1)](https://github.com/UNSATRecords/FarmTracker/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078d4)](#requirements)
[![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)](https://dotnet.microsoft.com/)
[![Build](https://github.com/UNSATRecords/FarmTracker/actions/workflows/build.yml/badge.svg)](https://github.com/UNSATRecords/FarmTracker/actions/workflows/build.yml)

**[Русская версия](README.md)**

![Dashboard](docs/screenshots/01-Dashboard.png)

## What it does

- Press a hotkey in game. The tracker captures one frame, finds your inventory, personal storage, or stash, and counts gift stacks with OpenCV.
- Keeps separate balances for the character inventory, personal storage, and up to two stashes in a local SQLite database.
- Counts only new loot as farm. Moving items between storages does not inflate your numbers.
- Tracks sessions and runs. Shows income per hour, active time without pauses, stock value, and the gift distribution.
- Supports sales, losses, write-offs, and transfers for several items at once. Any operation can be undone.
- Includes a compact always-on-top view for a second monitor, configurable global hotkeys, and audio feedback for each scan result.

| Storages | Compact view |
|---|---|
| ![Storages](docs/screenshots/02-Storage.png) | ![Compact view](docs/screenshots/07-Compact.png) |

## What it does not do

The tracker works only with what is already on your screen:

- it does **not** read or write game memory and does **not** inject code into the game process;
- it does **not** modify game files, intercept network traffic, or connect to game servers;
- it does **not** press keys, move the mouse, or automate gameplay in any way;
- it uses classic template matching only. No neural networks, no cloud services, nothing leaves your PC.

A frame is captured only when you press the scan hotkey, using the standard Windows Graphics Capture API.

EXBO has not reviewed or approved this tool. Its End-User Licence Agreement contains broadly worded rules about third-party software, and there is no guarantee that using the tracker complies with the game rules or is free from account penalties. Using it is your own decision and your own risk.

## Requirements

- Windows 10 version 2004 or later, or Windows 11, x64.
- STALZONE with the **Russian interface language**, full screen, **2560×1440**.
- The tracker interface is currently in Russian.

## Install

1. Download `UNSAT-Records-vX.Y.Z-win-x64.zip` from [Releases](https://github.com/UNSATRecords/FarmTracker/releases/latest).
2. Extract it to any folder, for example `Documents\UNSAT Records`.
3. Run `Unsat.exe`. No .NET installation is required.

The app is not code-signed. If SmartScreen shows "Windows protected your PC", click **More info → Run anyway**. You can verify the archive with the published `.sha256` file.

## Quick start

1. **Предметы (Items)**: set the price of each gift.
2. **Настройки (Settings)**: choose the monitor the game runs on. Change the hotkeys if needed.
3. In game, open your inventory and press **F8**. The first scan of each storage records its starting balance and is never counted as farm. Scan your personal storage and stashes the same way.
4. On the **Dashboard**, press **Начать сессию (Start session)** and go farm. Later scans count new items as loot.

| Default hotkey | Action |
|---|---|
| F8 | Scan the visible panels: inventory plus personal storage or stash |
| Ctrl+F8 / Shift+F8 | Scan stash #1 / #2 when both stashes are active |
| Ctrl+Alt+F9 | Start session |
| Ctrl+Alt+F10 | Pause / resume |
| Ctrl+Alt+F11 | New run |

Sounds: rising for new farm, a double low tone for a transfer, a short tone for no changes, a long tone for a balance check, and falling when the scan was not saved.

**Tips**

- Scan while both panels are open after moving items into storage. The tracker sees what left the inventory and what arrived, and records a transfer, not farm.
- If a tooltip or scrolling hides items, the scan is rejected and nothing changes. Close the tooltip and scan again, or review the frame in **CV Debugger**.
- Changing prices revalues your stock but never rewrites the income of past sessions.

## Recognition limits

- Calibrated and tested on real 2560×1440 frames only. Other resolutions are scaled automatically but untested.
- Recognized items: huge, big, medium, small, and modest gifts.
- **Caviar has no reference template yet.** Upload your own cell crop in **Предметы → Загрузить эталон**. Until then caviar can only be counted manually.
- Stack counters are read from the 1440p game font. An unreadable counter is marked `?` and never saved silently.
- Only the visible part of a storage is counted. Long lists need several scans with manual page merging in **CV Debugger**.
- The two stashes look identical in game, so use separate hotkeys for them.
- Tested on a limited set of frames. The FPS impact has not been measured, but capture and recognition run only on demand, on the CPU.

## Updating

Close the tracker and extract the new archive over the old folder. Your database, prices, hotkeys, and custom templates are stored separately in `%LOCALAPPDATA%\UNSAT Records` and are kept.

To uninstall, delete the program folder and `%LOCALAPPDATA%\UNSAT Records`.

## Build from source

Requires the .NET 10 SDK.

```powershell
.\UNSAT.cmd              # build on first run, then launch bin\UNSAT\Unsat.exe
.\UNSAT.cmd update       # rebuild after changes and launch
dotnet run --project Checks -c Release   # regression checks
.\scripts\Release.ps1    # self-contained ZIP in artifacts\
```

Recognition checks on real frames read them from the git-ignored `TestData\` folder, because game frames show personal data:

```powershell
dotnet run --project Checks -c Release -- --frames TestData --stacks TestData\<frame>.png
```

To release, bump `<Version>` in `Unsat.csproj`, add `docs/release-notes/vX.Y.Z.md`, commit, and push a `vX.Y.Z` tag. GitHub Actions builds the ZIP and publishes the release.

## Disclaimer

UNSAT Records — Farm Tracker is an unofficial, free, non-commercial fan project. It is not affiliated with, endorsed, sponsored, or approved by EXBO. STALZONE and all related names, images, and interface elements are the property of EXBO.

The repository includes small reference crops from game screenshots, used only for recognition. See [NOTICE.md](NOTICE.md) for the legal basis and third-party licences.

## Credits

- Project direction & field testing — UNSAT Records
- Core implementation & UI modernization — GPT-6.3 Astra
- Final QA & release engineering — Claude Opus

## License

The original source code of UNSAT Records — Farm Tracker is released under the [MIT License](LICENSE). STALZONE game materials and third-party components are excluded and remain under their owners' terms. See [NOTICE.md](NOTICE.md).
