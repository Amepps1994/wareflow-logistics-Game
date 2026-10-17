# Saves, data integrity and Steam Cloud

## Where a player's data lives (VERIFIED IN CODE, PASSED AUTOMATED TEST)

- The desktop app serves the game from `wareflow://game`, a fixed origin, so its saves are that origin's
  `localStorage` inside the Electron profile. The profile is Electron's `userData`, which for
  productName `WareFlow` is **`%APPDATA%\WareFlow`** (`C:\Users\<name>\AppData\Roaming\WareFlow`). The same
  folder is used by the installed, portable and Steam copies on that PC, so a player moving to Steam keeps
  their careers. The single-instance lock lives there too, so two copies can't run (and write) at once.
- Keys (`src/game/config/balance.ts` `SAVE`): `wareflow.save` (slot 1), `wareflow.save.2`, `.3`; each slot's
  `.backup`; `.owner` claims; `wareflow.settings`; `wareflow.profile`. A save is
  `{ version: 7, savedAt, state, others, settings, selectedSite }` (`src/game/save/saveSystem.ts`).
- Beside them: `window-state.json` (window size and place) and, in the GitHub channel, `update.log`.
- The install folder holds no player data, so Steam's verify, update and uninstall never touch saves.
- **Back up**: Export on each saved game (title screen) writes a `.json` file to Documents; Import save reads
  it back. Or, with the game closed, copy the whole `%APPDATA%\WareFlow` folder.

## What protects saves today

| Case | Behaviour | Evidence |
| --- | --- | --- |
| Normal quit, Save and quit, window closed | saved on the way out (pagehide/beforeunload), written to disk | PASSED AUTOMATED TEST: smoke launches 1→2→4 |
| Hard stop (Task Manager, Steam's Stop if it kills, forced shutdown, crash) | **was**: the last save lost if the stop came within ~4 s of it (Chromium commits localStorage a few seconds late). **Now**: every save, import and delete asks Chromium to write to disk at once; at most the last 30 s autosave interval is lost | measured kill probe: 0–4 s lost, 8 s kept; with the flush kept at 0 ms. Smoke launch 3 is killed after saving and launch 4 finds it; with the flush removed, it doesn't |
| Disk or storage full | the write is refused, the previous save stays, the game says nothing was saved | `tests/saveSafety.test.ts` |
| Quota | about 52 million characters at this origin in Electron 44 (measured); a four-site save is about 0.4 MB, two sites at day 6 0.15 MB, so three slots and backups use under 5 % | measured |
| Corrupt or unreadable save | kept in its slot, copied to the slot's backup, never overwritten without asking | `tests/saves.test.ts` |
| Save from a newer version (e.g. a GitHub copy ahead of Steam) | refused, left exactly as it is, kept out of Continue, shown as "Saved by a newer version" | `tests/saveSafety.test.ts` |
| Older saves | migrated step by step (v1 → v7) | `tests/saves.test.ts`; a real two-site save written by the **v1.4.0 release's own code** loads and plays on: `tests/fixtures/saves/v1.4.0-two-sites.json.gz`, made with `scripts/save-fixture.ts` |
| Delete or replace a career | settings, profile and other slots untouched; asks first | `tests/saveSafety.test.ts`, `tests/startCareer.test.ts` |
| Two browser tabs | the newer tab owns the slot; the older one stops saving | `tests/saves.test.ts` (browser only; the desktop app runs one copy) |

localStorage writes one key at a time and Chromium's storage is crash-safe (its LevelDB journal), so a
save is either the old one or the new one, never half of each. The save format is unchanged by this work.

## Steam Cloud: options

Auto-Cloud (Valve's docs, read 2026-10-15) syncs files matching a root + subfolder + pattern before launch
and after exit, needs no SDK, keeps per-user byte and file quotas, and Valve advises against syncing large,
frequently changing or machine-specific files. Roots on Windows include WinAppDataRoaming, WinMyDocuments
and WinSavedGames. It syncs **files**; WareFlow's saves are rows inside Chromium's LevelDB files.

| Option | What | Risk | Recommendation |
| --- | --- | --- | --- |
| 1. Defer | Ship without Steam Cloud; keep local saves and Export/Import; store page doesn't mention cloud saves | none to existing saves | **Recommended for the playtest and launch** |
| 2. Files for Auto-Cloud | Write each slot also as a file (e.g. `%APPDATA%\WareFlow\saves\slot1.json`, atomic temp-file + rename, with version and checksum), read the newer of file and localStorage at start, and point Auto-Cloud at `WinAppDataRoaming` / `WareFlow/saves` / `*.json` only | changes how saves are stored; needs conflict rules (two PCs, offline sessions), migration that never deletes the localStorage copy, and a test on two PCs | later, with an RFC and owner approval |
| 3. ISteamRemoteStorage | Steamworks SDK through a native module (e.g. steamworks.js) | a native dependency in Electron, more code, Steam-only path | not justified for a single-player game with small saves |

**Never** point Auto-Cloud at `Local Storage`, `IndexedDB`, `Cache`, `GPUCache` or the whole
`%APPDATA%\WareFlow`: those are Chromium's live database and caches, synced mid-write they can corrupt the
very saves they were meant to protect, and they carry device-only data (window place, GPU caches).

**DECISION FOR THE OWNER** (Phase 2 gate): stay with Option 1 for now, or commission Option 2. Nothing in
the persisted format was changed; Option 2 would start with a short RFC (file layout, conflict policy,
migration, rollback) before any code.
