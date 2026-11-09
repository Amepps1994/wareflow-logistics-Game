# Licensing findings (for human sign-off)

What ships in the Steam build and on what terms, checked against the upstream sources on 2026-10-15. This
is research to support a decision, **not legal advice or clearance**. The full row-by-row list is
[asset-license-inventory.csv](asset-license-inventory.csv).

## Summary

| Area | Finding | Status |
| --- | --- | --- |
| Code packages bundled in the page (React, Three.js, zustand, Lucide subset) | MIT / ISC; their notices are written to `dist/THIRD-PARTY-NOTICES.md`, which ships | VERIFIED |
| Fonts (Barlow, Barlow Semi Condensed) | SIL OFL 1.1: may be bundled with commercial software; full text in the notices | VERIFIED |
| Electron/Chromium runtime | MIT + Chromium's third-party licences; `LICENSE.electron.txt` and `LICENSES.chromium.html` ship in the depot root | VERIFIED |
| electron-updater and 15 packages in app.asar | MIT, ISC, BlueOak-1.0.0 (sax), Python-2.0 (argparse); licence files ship inside app.asar but aren't in the notices file | VERIFIED; minor gap |
| 7 of 10 sounds | CC0 originals (Kenney; Freesound AlaskaRobotics, Zott820; Adafruit), CC0 all the way | VERIFIED |
| **3 sounds through AltSFX** (engine-idle, forklift-motor, half of yard-ambience) | originals are CC0, but AltSFX's `license.txt` puts the set "as a whole" under **CC BY 3.0**; CREDITS.md labels them CC0 | **REQUIRES HUMAN CHECK** |
| **2 sounds through CC-Sounds** (reverse-beep, half of yard-ambience) | originals are CC0 (Freesound #459993 and #128940; the pack's own credits.md says CC0), but the repository's `LICENSE.txt` is **CC BY-SA 4.0**; CREDITS.md labels the WareFlow files CC BY-SA 4.0 | **REQUIRES HUMAN CHECK** |
| ffmpeg.dll | LGPL 2.1, dynamically linked; Electron's build also decodes AAC and H.264 (probe), whose patent licensing for a commercial product is a publisher question; the game itself only plays MP3 | **REQUIRES HUMAN CHECK** |
| AI-assisted content | code, procedural 3D art and textures, all UI text and names, the app icon were made with an AI coding assistant (84 of 97 commits co-authored by Claude) | **REQUIRES HUMAN DECISION** (content survey) |
| 3D models, textures | generated from code at start-up; no third-party art files ship (the validator finds no images in dist/) | VERIFIED IN CODE |
| Names (clients, carriers, staff, products) | invented, generic | low risk; optional trademark search |

## The Unity game (2.x), checked 2026-11-09

What the Unity player ships, row by row, is in the inventory: the rows from "Barlow and Barlow Semi Condensed (Unity
player)" down. Against the findings above:

| Area | In 2.x | Status |
| --- | --- | --- |
| The 15 sounds | the same files, byte for byte (SHA-256 compared 2026-11-06); credits in `SOUND-CREDITS.md` beside the exe and Settings → Sound → Sound credits | **REQUIRES HUMAN CHECK**: the AltSFX and CC-Sounds questions stand for 5 of them (reverse-beep, engine-idle, forklift-motor, yard-ambience, breakdown); options A to C below are unchanged |
| Fonts | Barlow and Barlow Semi Condensed, `OFL.txt` beside the exe | VERIFIED |
| Newtonsoft.Json, Unity's packages, the render pipeline's third-party code | MIT (Newtonsoft.Json), the Unity Companion License (the packages), and MIT, zlib and a BSD-style licence (the render pipeline's third-party code); all in `THIRD-PARTY-NOTICES.txt` beside the exe, which `ShippedNoticesTests` keeps in step with the lock file | VERIFIED IN CODE |
| Unity's runtime and its Mono | Unity's terms; the Unity install has no licence file for Mono | **REQUIRES HUMAN CHECK** |
| DirectX 12 Agility SDK and DirectStorage | Microsoft's redistribution terms, not in the Unity install | **REQUIRES HUMAN CHECK** |
| ffmpeg and its codecs, Electron and Chromium, electron-updater | not in the Unity player | no longer apply |
| 3D models and textures | built from code at start-up; no model, texture or animation files under `Assets` | VERIFIED IN CODE |
| Unity's hardware statistics | on in Player Settings (`submitAnalytics: 1`); what the engine sends is not checked, and it decides the store's privacy line | **REQUIRES HUMAN CHECK** |
| AI-assisted content | as for 1.x: the code, the procedural world, all text and names, the icon | the draft survey answer below still fits; check its wording against the Unity game on the day |

## Recheck after 1.11.0 (2026-10-19)

The five sounds added in 1.8.0 (dock-door, fork-lift, scan, rack-clunk, breakdown) were not in the inventory; they
are now. Four come from the same Adafruit and Kenney repositories, at the same commits, as rows verified on
2026-10-15 (CC0; the file-level check was not repeated). **breakdown.mp3 came through AltSFX** (15.wav, original
Freesound #112212, CC0), so it is a fourth AltSFX-derived file with the same open question as engine-idle and
forklift-motor (the set "as a whole" under CC BY 3.0; CREDITS.md labels it CC0). Option A below would rebuild it from
the CC0 original too; option B would relabel it. Nothing was replaced or relabelled. ffmpeg, the AI-content
disclosure and the sign-off table below are unchanged and still need the owner.

## The sounds, in detail

The CC BY-SA question is narrower than it first looks. Both CC-Sounds files started as **CC0** recordings
on Freesound, and the pack's own per-file credits list them as CC0. What CC-Sounds added is a cut of each
recording; the repository as a whole carries CC BY-SA 4.0. Whether a plain cut is a new copyrightable
contribution (so that BY-SA attaches to it) is a legal question this review can't settle. Two consequences
to weigh, without asserting either:

- If BY-SA 4.0 applies to the adapted MP3s, the ShareAlike duty attaches to **those adapted sound files**
  (they must be offered under BY-SA 4.0 with credit, which WareFlow's CREDITS.md already does). Including a
  separate work in a larger product is generally treated as a collection rather than an adaptation, so it
  does **not** by itself make the game open-source.
- BY-SA 4.0 section 1(a) says a sound recording "synched in timed relation with a moving image" always
  produces Adapted Material. Whether a game playing a reversing beep as a truck backs up is "synching" in
  that sense is the kind of question to put to a lawyer.

The AltSFX case has no ShareAlike: CC BY 3.0 only asks for attribution (author, title, licence and link).
WareFlow already credits ALEXbr and AltSFX by name; what it gets wrong, on the conservative reading, is the
licence label (CC0 instead of CC BY 3.0).

### Options (owner's decision, Phase 2 gate: replacing assets)

| Option | What it takes | Result |
| --- | --- | --- |
| **A. Rebuild from the CC0 originals (recommended)** | A Freesound login (downloads need one) to fetch #459993, #128940, #202517 and #269594, plus BigSoundBank 1145 (free); point `scripts/build-audio.py` at those files instead of the AltSFX and CC-Sounds copies; redo the same cuts; listen; regenerate CREDITS.md and credits.ts | every sound CC0, no attribution or ShareAlike duty left (credits kept as courtesy) |
| B. Keep the files, relabel | Mark engine-idle and forklift-motor CC BY 3.0 (AltSFX) and yard-ambience CC BY-SA 4.0 + CC BY 3.0, with licence links, in build-audio.py's credit data; ship the credits in-game (already in Settings → Sound) and in CREDITS.md | compliant on the conservative reading; the BY-SA "synching" question stays open |
| C. Legal opinion first | A lawyer reads the two repositories' licences and the credits | certainty, at a cost |

Nothing was replaced or relabelled in this branch.

### Smaller fixes to make with either option

- CREDITS.md uses descriptive titles ("Bell (Sonic Pi sample perc_bell)") where Freesound's are different
  ("service bell ring"); using the upstream titles is better attribution practice.
- Add the electron-updater packages to `THIRD-PARTY-NOTICES.md`, or note that their licences are inside
  app.asar.

## ffmpeg and codecs

`ffmpeg.dll` is Electron's FFmpeg build, LGPL 2.1, loaded as a separate DLL (so the LGPL is met by shipping
the notice, which `LICENSES.chromium.html` carries, and leaving the DLL replaceable). In Electron 44 it
reports support for AAC and H.264 as well as MP3. Those codecs are patent-encumbered in some countries;
whether a game that never plays them needs anything is a question for the publisher. Electron publishes a
free-codecs `ffmpeg.dll` for each release; swapping it in during packaging would remove the question, after
a test that MP3 playback still works (Chromium decodes MP3 without the proprietary codecs). Not done here.

## Steam content survey: AI-generated content

Valve's survey asks about AI-generated content that **ships and players consume** (art, sound, narrative,
localisation), "Pre-Generated" during development or "Live-Generated" while the game runs. WareFlow has no
live generation. Pre-generated, with AI assistance: the procedural 3D world and textures (made by code an AI
assistant wrote), all UI and tutorial text, client and staff names, and the app icon. The sounds are human
recordings. Valve's page doesn't directly address AI used only to write code; here the AI also produced
player-facing text and art, so disclosing it as Pre-Generated content, described plainly, is the honest
reading. **The developer decides and fills in the survey.**

### Draft answer for the survey (2026-10-19; for the owner to edit and submit, not submitted)

Rechecked against the 1.11 code: still no live generation (no network service, no model at run time); 215 of the 216
non-merge commits on the branch are co-authored by an AI coding assistant. A plain draft for the "Pre-Generated"
box, to be checked against the survey's wording on the day it is filled in:

> WareFlow was developed with the help of an AI coding assistant (Claude, by Anthropic). The assistant wrote most of
> the game's code, including the code that builds the 3D world, vehicles, people and textures procedurally at start-up,
> and drafted the in-game text, tutorial, client and staff names, and the app icon, all reviewed and directed by the
> developer. The sound effects are recordings by people, used under free licences and credited in the game. Nothing is
> generated by AI while the game runs.

## Sign-off

| Item | Decision | Who | Date |
| --- | --- | --- | --- |
| Sounds: option A, B or C | | | |
| ffmpeg codecs: keep or swap | | | |
| AI content disclosure text | | | |
| Unity runtime, Mono and DirectX redistributable terms read | | | |
| Unity's hardware statistics (`submitAnalytics: 1`): keep or turn off | | | |
| Publisher name: `author` in package.json (1.x) and `Company` in `Game/GameVersion.cs` (2.x: Player Settings' company, which names the log's folder but not the saves folder) | both "WareFlow" now | | |
