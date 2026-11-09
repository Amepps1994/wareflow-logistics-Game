# Saves, data integrity and Steam Cloud

> Electron-era: the 1.x version of this page is in Git: `git show 80ca2c3:docs/steam/save-integrity-and-cloud-options.md`.

## Where a player's data lives (VERIFIED IN CODE)

In one folder, `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves` (`GameRunner.SaveDir`), the same for the
GitHub copy and the Steam build. The folder is pinned to that path whatever the company or product name in Player
Settings becomes (`Game/DataFolder.cs`), and a test keeps it there (`DataFolderTests`), so naming a publisher later
moves no one's careers.

| File | What it holds | Written |
| --- | --- | --- |
| `slot1.json` to `slot3.json` | a career each, in the original game's JSON format (save version 11) | every 30 seconds of play, on Main menu, on quitting and when the window is minimised |
| `slotN.json.bak` | the save before the last one | with each save |
| `slotN.json.deleted` | a deleted career | on Delete |
| `slotN.json.unreadable` | a file that could not be read, moved aside when its backup was put back | on Restore the backup |
| `settings.json` | Settings, the key bindings among them | when a setting changes |
| `profile.json`, `profile.skipped` | the name, job title and badge colour, never inside a save or an export; or that the player chose not to give them | when it changes |
| `window-state.json` | the window's size and place | on quitting and minimising |
| `running.json` | that a run is under way: left behind only by a run that did not close normally, so the next one can offer a problem report | at start; removed on quitting |

Unity's logs, `Player.log` and `Player-prev.log`, are one folder up; that folder does follow the company and product
names. The install folder holds no player data, so Steam's verify, update and uninstall never touch a career.
`-wareflowSaveDir <folder>` points a launch at another folder: the checks and the bench use it so they never touch
the player's own.

**Back up.** Export on a saved game (title screen) writes a `.json` file where the player chooses; Import a save
reads it back, an export from 1.x too. Or, with the game closed, copy the `saves` folder.

**From 1.x.** 1.x careers stay where 1.x kept them (`%APPDATA%\WareFlow`, inside Chromium's storage). 2.x opens them
only from a file exported in 1.x; the installer says so when it finds 1.x.

## What protects saves (VERIFIED IN CODE, PASSED AUTOMATED TEST)

| Case | Behaviour | Evidence |
| --- | --- | --- |
| Quit, Main menu, the window closed or minimised | the career on screen is saved on the way | `Game/GameRunner.cs` |
| Hard stop (Task Manager, Steam's Stop, a crash, a power cut) | each write goes to `<file>.tmp`, is flushed to the disk, then takes the old file's place in one step: the slot holds the old save or the new one, never half of each; at most the last 30 seconds of play are lost | `Game/SafeFile.cs`, `SafeFileTests` |
| A write refused (a read-only file, a file another program holds open, a folder that can't be written) | the save there before stays as it was, with its backup | `SafeFileTests`, `SlotStoreTests` |
| A slot that can't be read | kept as it is and shown as unreadable; it can still be exported; Restore the backup when its `.bak` loads | `SlotStoreTests` |
| A save from a newer version | shown as written by a newer WareFlow, never Continue's career, left as it is | `SlotStoreTests` |
| An import of a damaged file or a newer version's save | refused, saying which; the slot is left as it was | `SlotStoreTests` |
| Older saves (1.4.0 to 2.x) | migrated step by step on load | `SaveTests` |
| The real player | a career saved to a slot, loaded back and compared at five points of a day's play, in the built player | the save check (`-wareflowSaveCheck`, [steam-build-and-qa.md](steam-build-and-qa.md)); the same points without Unity in `SaveCompareTests` |

## Steam Cloud: options

Auto-Cloud (Valve's docs, read 2026-10-15) syncs files matching a root, a subfolder and a pattern before the game
starts and after it quits, needs no SDK, and keeps per-user byte and file quotas; Valve advises against syncing large,
often-changing or machine-specific files. The 1.x obstacle (saves inside Chromium's database) is gone: each 2.x slot
is one small file written in one step, which is what Auto-Cloud syncs.

| Option | What | Risk | Recommendation |
| --- | --- | --- | --- |
| 1. Defer | No Steam Cloud; local saves and Export/Import; the store page says nothing about cloud saves | none | **for the first private-branch test and the playtest** |
| 2. Auto-Cloud on the slot files | Steamworks → Steam Cloud, no game code: root `WinAppDataLocalLow`, subfolder `WareFlow/WareFlow/saves`, pattern `slot?.json`, and `profile.json` if the profile should follow the player | two PCs that both played offline (Steam asks which to keep); a newer version's save reaching an older copy (it is refused and kept); quotas; must pass on two PCs before the store page mentions it | **the natural next step** once the client checks pass; Andrew decides |
| 3. ISteamRemoteStorage | Steamworks SDK code in the game | an SDK in the game, and a Steam-only path to test | not justified for a single-player game with small files |

Never sync `window-state.json` (one PC's screen), `settings.json` (one PC's graphics; the key bindings would be the
only gain), `running.json` (one PC's run), `profile.skipped`, `*.tmp` and `*.old` (writes in progress), or the `.bak`,
`.deleted` and `.unreadable` copies (local recovery: syncing them doubles the quota and can bring back a deleted
career). Check on the day that Valve's list of roots still has `WinAppDataLocalLow`.

**DECISION FOR ANDREW** (needs the App ID): option 1 for the first tests, then option 2. Nothing in the save format
changes either way.
