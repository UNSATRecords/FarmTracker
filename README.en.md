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
- Supports sales, losses, write-offs, and transfers for several items at once. The last operation can be undone.
- Entries can be removed from **История (History)** one by one, or all entries shown by the current filter at once. A removed run is subtracted from its session's totals; a removed session takes its runs along. Storage stock doesn't change, and Undo can't roll back operations made before the removal.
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

The key rule: **the tracker never lowers your stock on its own.** If items are gone and the other open panel doesn't show where they went, the scan is rejected and nothing changes: scrolling or a tooltip may be hiding them. Record sales, losses, and write-offs yourself in **Хранилища (Storage)**.

## FAQ

The interface is in Russian; button names are given as they appear, with a translation.

### Stashes

<details>
<summary><b>Do I need to create stashes in the app?</b></summary>

No. The "Схрон №1" and "Схрон №2" (Stash #1 and #2) slots are there from the start. Place a stash in game, open it, and press its hotkey: **Ctrl+F8** for the first, **Shift+F8** for the second. The first scan records its contents as the starting balance, not as farm.

Both stashes look the same in game, so always scan the same stash with the same hotkey. To tell them apart, name them: **Хранилища (Storage)** → stash card → the "Схрон" (name) and "Локация" (location) fields → **Создать / изменить (Create / update)**.
</details>

<details>
<summary><b>I only use one stash. Do I have to press Ctrl/Shift?</b></summary>

No. While both slots are active, **F8** with a stash open answers "Открыт схрон без номера" (stash without a number). If you don't need the second one, select it in **Хранилища** and press **Удалить схрон (Remove stash)**. After that **F8** scans your only stash.

Only remove an empty slot: removal erases its records together with its contents. You can create the slot again at any time.
</details>

<details>
<summary><b>It says "Схрон не найден" (stash not found). What's wrong?</b></summary>

The stash window has to be open when you scan. The tracker finds the stash by the "Открыть для отряда" (open for squad) caption, which is always shown, including while the stash is masking. If the window is open and the stash still isn't found, send a frame (see "A scan was rejected" under [Recognition](#recognition)).
</details>

### Moving loot

<details>
<summary><b>How do I carry loot from a stash to the base so everything is counted right?</b></summary>

1. Open the stash and press "Взять все [X]" (take all) in game.
2. **Without closing the window**, press this stash's hotkey. The tracker sees the gifts move from the stash to the inventory and records a transfer. Caviar taken from the stash is written off as "икра вынесена" (caviar carried out): the inventory and the personal storage don't track it.
3. Only then press "Забрать схрон" (pick up stash) and head to the base.
4. At the base, open your personal storage, move the loot, and press **F8** while both the storage and the inventory are visible. A transfer from the inventory to the storage is recorded.

Gifts have to be visible in the inventory when you scan. If they are below the visible area, scroll or move them to the top.
</details>

<details>
<summary><b>I forgot to scan at the stash. How do I fix it?</b></summary>

Before the next scan, record the gift transfer yourself: **Хранилища** → stash card → **Перенос (Transfer)** → pick **Инвентарь** in the list on the right → **Все подарки (All gifts)** → **Перенести (Transfer)**. Leave the caviar alone: it is written off on the next scan of that stash.

Otherwise the tracker can't tell where the loot in your inventory or storage came from. During a session it counts it as new farm, and the loot ends up counted twice: in the stash and in the storage.
</details>

<details>
<summary><b>A scan was rejected with "не видно N шт." (N items not visible). Why?</b></summary>

The tracker doesn't write gifts off on its own (see the key rule above). If they really are gone (sold, lost, died), record that first in **Хранилища**: **Продажа (Sale)**, **Потеря (Loss)**, or **Списание (Write-off)**. Then scan again. If the items are still there but hidden, close the tooltip or scroll back and scan again.
</details>

<details>
<summary><b>How do I record a sale?</b></summary>

**Хранилища** → the storage you sell from → **Продажа (Sale)** → quantities (**Все подарки** fills in every gift, without caviar). Adjust the price if needed: it applies to this sale only. Then **Продать (Sell)**. The sale and its amount go into the history.
</details>

### Caviar

<details>
<summary><b>How is caviar tracked?</b></summary>

Caviar is tracked **in stashes only**. A caviar gain in a stash during a session is farm; it goes into session and run totals apart from gifts. It is not part of the stock value; its default price is 0 ₽.

The inventory and the personal storage don't recognize or count caviar: at the base it turns into tree points on its own and doesn't get in the way of scans. When a stash holds less caviar than before, the tracker writes the difference off as "икра вынесена" (caviar carried out), with nothing to confirm.

So don't cover the caviar in a stash with a tooltip while scanning: hidden caviar is written off too. If that happens, press **Отменить (Undo)** and scan again.
</details>

<details>
<summary><b>An update added a new recognized item. Will my existing stock count as farm?</b></summary>

It will if you scan during a running session. Press **Пауза (Pause)**, scan every storage that holds this item, then resume. While paused, gains are recorded as a balance check, not as farm.
</details>

### Sessions and stats

<details>
<summary><b>What is the difference between a session and a run?</b></summary>

A **session** is the whole farming period: total time without pauses, loot, income, and income per hour. A **run** is part of a session, for example one trip out from the base and back. **Новая ходка (New run)** closes the current run and saves its totals to the history. **Завершить (Finish)** closes the last run and the whole session; the session then appears on the income chart.
</details>

<details>
<summary><b>When should I pause?</b></summary>

Whenever you're not farming: at the base, while trading, or AFK. While paused, the session clock stops and gains are recorded as a balance check, not as farm.
</details>

<details>
<summary><b>What exactly counts as farm?</b></summary>

A gain in a storage that has been scanned before, while a session is running and not paused, when the other open panel doesn't show where the items came from. The first scan of a storage is its starting balance. Items that left one visible panel and arrived in the other are a transfer. Without a session, or while paused, a gain is recorded as a balance check.
</details>

<details>
<summary><b>A mistake got into my stats. How do I remove it?</b></summary>

- **Right away:** **Отменить (Undo)** rolls back the last operation together with the stock.
- **Later:** **История (History)** → hover an entry and click the trash icon. **Очистить (Clear)** removes every entry shown by the current filter and search. A removed run is subtracted from its session's totals; a removed session takes its runs along.

Removing entries doesn't change storage stock: if the scan itself was wrong, fix the stock with an operation in **Хранилища**. Removal can't be undone, and Undo can't roll back operations made before it. A run that is still open isn't in the history yet: press **Новая ходка** first, then remove it.
</details>

<details>
<summary><b>I changed the prices. Does the income of past sessions change?</b></summary>

No. New prices revalue your stock and apply to farm from now on. Income of past sessions and runs stays as it was.
</details>

### Recognition

<details>
<summary><b>A scan was rejected (falling tone). What should I do?</b></summary>

The reason is shown in the status line at the bottom of the window. Common causes:
- a tooltip or the cursor covers an item;
- scrolling hides some of the items;
- the wrong screen is open, or the storage window is closed.

Remove the obstacle and scan again. If the tracker is unsure about a specific cell ("проверьте …", check …), the frame is kept. Open it with **Разобрать автоскан (Review autoscan)** in **CV Debugger**, fix the numbers by hand, and save.

If it keeps happening, save the frame with **CV Debugger → Сохранить PNG (Save PNG)** or take a full-screen screenshot (**Win+PrtSc**), and open an [issue](https://github.com/UNSATRecords/FarmTracker/issues) with it. The frame shows your nickname and inventory: paint over the nickname if you like, but don't crop or resize the frame.
</details>

<details>
<summary><b>Does it count the whole inventory or only what's visible?</b></summary>

Only what's visible. Keep gifts at the top of the inventory. If a storage doesn't fit on screen, scan it in parts in **CV Debugger** and merge the pages by hand.
</details>

<details>
<summary><b>Does it work at other resolutions or with the English interface?</b></summary>

The tracker is calibrated for 2560×1440 with the Russian interface. Other resolutions are scaled automatically but untested. The English interface isn't supported: panels are found by their Russian captions.
</details>

<details>
<summary><b>An item is recognized poorly. Can I replace its reference image?</b></summary>

Yes: **Предметы (Items)** → select the item → **Загрузить эталон (Upload reference)**, and pick a PNG with the cell cropped from your own frame. Your reference is stored in `%LOCALAPPDATA%\UNSAT Records` and used instead of the built-in one.
</details>

<details>
<summary><b>Does the tracker affect game performance?</b></summary>

A frame is captured and recognized only when you press a hotkey. One panel takes about 0.05–0.2 s on the CPU, and nothing runs in the background. The FPS impact hasn't been measured separately. For account risks, see [What it does not do](#what-it-does-not-do).
</details>

### Data

<details>
<summary><b>Where is my data, and how do I back it up?</b></summary>

In `%LOCALAPPDATA%\UNSAT Records`: the `records.sqlite` database (stock, journal, sessions), settings, and your reference images. To back up, close the tracker and copy this folder. Updating the app doesn't touch it.
</details>

## Recognition limits

- Calibrated and tested on real 2560×1440 frames only. Other resolutions are scaled automatically but untested.
- Recognized items: huge, big, medium, small, and modest gifts, and caviar.
- **The caviar template has been verified on six frames only.** If caviar isn't recognized or the scan is rejected, upload your own cell crop in **Предметы → Загрузить эталон**.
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

A synthetic stress test for reading counts draws every number from 1 to 999, plus a sample of four-digit ones, with the game's own digit samples over cell corners taken from the `TestData\` frames, at half-pixel offsets and slight downscales. It fails if any number is read wrong. Rejections are reported by item, number length and cause, with examples saved to `artifacts\synthetic\`. A full run takes several minutes; `SYN_STEP=7` takes every seventh number.

```powershell
dotnet run --project Checks -c Release -- --synthetic TestData
```

To release, bump `<Version>` in `Unsat.csproj`, add `docs/release-notes/vX.Y.Z.md` in Russian and English, commit, and push a `vX.Y.Z` tag. GitHub Actions builds the ZIP and publishes the release.

## Disclaimer

UNSAT Records — Farm Tracker is an unofficial, free, non-commercial fan project. It is not affiliated with, endorsed, sponsored, or approved by EXBO. STALZONE and all related names, images, and interface elements are the property of EXBO.

The repository includes small reference crops from game screenshots, used only for recognition. See [NOTICE.md](NOTICE.md) for the legal basis and third-party licences.

## Credits

- Project direction & field testing — UNSAT Records
- Core implementation & UI modernization — GPT-6.3 Astra
- Final QA & release engineering — Claude Opus

## License

The original source code of UNSAT Records — Farm Tracker is released under the [MIT License](LICENSE). STALZONE game materials and third-party components are excluded and remain under their owners' terms. See [NOTICE.md](NOTICE.md).
