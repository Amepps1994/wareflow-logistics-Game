# Steam store page draft (not published)

Draft copy for Andrew to review and approve later; nothing has been submitted to Valve. It describes the Unity game
(2.x) as it is on this branch and promises nothing it doesn't do. Price, release date, tags and Early Access are
Andrew's decisions. Store pages can't link to other websites.

> Electron-era: the 1.4.0 draft that stood here is in Git: `git show 80ca2c3:docs/steam/store-page-draft.md`.

## Title

**WareFlow: Logistics Command**

## Short description (draft, 217 characters; Steam allows 300)

Run a logistics business from above. Dock the trucks, send the forklifts, crew the shifts and keep every shipment on
time, then grow a small parcel hub into a network of four sites where every pallet you move is real.

## About this game (draft)

**Every pallet is real.** Trucks arrive at the gate, wait in the yard, reverse onto your doors and leave. Forklifts
carry each pallet between trucks, racks, sort lanes and staging bays. Stock, shipments and money follow from what
happens on the floor, so when stock runs out, it's because a pallet didn't make it to the rack.

**Start small.** A new career opens a parcel hub for vans at Southfield, with its sorters and a conveyor. Grow it into
a warehouse for lorries, then a distribution centre for articulated lorries, and open Riverside Hub,
Eastport Cold Chain and the Regional Distribution Center, each with its own building, fleet and customers, all
sharing one company's cash and reputation.

**Sign clients, then deliver.** Clients offer contracts with their products, truck volumes, deadlines, pay and the
service level they expect. Before you sign, the Contracts tab forecasts the rush-hour workload, the likely bottleneck
and how long trucks would wait for a door. Take on too much and trucks queue on the road and shipments run late; let
a client's on-time share slip and they walk away.

**Fix the bottleneck.** Every minute a truck or an order waits is booked to a cause: no free door, busy forklifts,
empty racks, the gate queue, a fault. Where time went shows which waits cost most and what would help, and Needs
attention lists what is holding you up, with a button to the fix. The Operations view lifts the roof over the docks,
racks and sorting; the traffic heat map shows where the forklifts crowd.

**Crew three shifts.** Forklift operators, checkers, sorters and gate clerks take over at shift change and learn on
the job. Each has a trait (lead foot, steady hands, night owl …), works faster with experience and costs more as they
do. A staff car park and a breakroom look after them.

**Weather and seasons.** Rain, fog, snow and heatwaves change the work in the yard, and each year builds to a peak
season before Christmas, with its own report. Book arrivals in the Dock schedule, ask clients for off-peak
deliveries, and service the forklifts before they break down.

**Play at your pace.** A ten-step guided first shift; ten network levels with a perk to pick at each and hall of fame stars past them; the board's targets every month; 26 career goals with cash rewards and 53 achievements to earn
in the game; decisions for rush orders, breakdowns and damaged pallets; pause and 1× to 8× speed, with optional pauses
for decisions and while you read; a day report at midnight; three save slots with export and import.

## Features (draft list)

- A warehouse simulation where stock, money and on-time performance come from the pallets you actually move
- A career from a parcel hub for vans to a network of four sites, each with its own building, fleet, crew and customers
- Contracts with real constraints: a rush-hour forecast, door waits, deadlines, service levels, renewals and walk-outs
- Sorting, conveyors, a cold room, a yard tractor, chargers and forklift servicing
- Staff in three shifts with traits, experience and training
- Weather, day and night, and a peak season every year
- A cause for every delay, the Operations view, a traffic heat map and a day report that names the one worth fixing
- A guided first shift, 26 goals, 53 in-game achievements and events that ask for a decision
- Four graphics presets, AMD FSR 1 upscaling, a frame-rate limit, interface sizes from 90 % to 150 %, fullscreen or windowed
- High contrast, reduced motion, camera speed, pause while reading, and every single-key shortcut movable
- Plays offline; saves on your PC (three slots, export and import)

## Proposed tags (Andrew picks; each checked against the game)

| Tag | Fits? |
| --- | --- |
| Simulation, Management, Singleplayer | yes |
| Strategy | yes, in the planning sense (capacity, contracts, staffing) |
| Logistics | yes: it is the game |
| Tycoon | partly: a business with money and growth, though no free building or theming |
| 3D | yes |
| Isometric | arguable: the view looks down at an angle, in perspective, and turns in 90° steps |
| Casual, Relaxing | arguable; true with the pause and speed controls, not under pressure |
| Automation, Base Building, City Builder | **no**: players direct work, and buildings grow through upgrades, not free placement |
| Multiplayer, Controller, Early Access | **no** (Early Access only if Andrew chooses it) |

## Screenshots

At least five, 1920 × 1080 or larger, 16:9, gameplay only (Valve's rule: no concept art, rendered stills, awards or
marketing text). The shot list and how to take them are in [marketing-assets-checklist.md](marketing-assets-checklist.md).
Mark at least four as suitable for all ages.

## System requirements (TBD)

Not stated until a busy site has been benched in the player (backlog BENCH-PC: the bench with someone at the PC, on
both GPUs) and run on a low-end laptop ([human-test-kit.md](human-test-kit.md), section 0). The 1.x figures were for
the Electron game and don't carry over.

| | Minimum | Recommended |
| --- | --- | --- |
| OS | Windows 10 or 11, 64-bit (TBD: the oldest Windows 10 release Unity 6.6's player supports) | Windows 11, 64-bit |
| Processor | TBD | TBD |
| Memory | TBD | TBD |
| Graphics | TBD | TBD |
| Storage | 300 MB available (the game is about 167 MB) | 300 MB available |
| Notes | mouse and keyboard; 1280 × 720 or larger | 1920 × 1080 or larger |

So far, and not enough to state anything: the first player bench (6 November 2026, a 1920 × 1080 window, the parcel
hub at 15:00 on day 1 with one truck and two forklifts) ran at 100 fps on Balanced and 179 on Low on the PC's Intel
integrated graphics ([test-and-performance-plan.md](../unity/test-and-performance-plan.md), section 4).

## Controls

Mouse and keyboard: click to select, right-click for orders, drag to pan, middle-drag or Q and E to turn, the wheel to
zoom, Space to pause, 1 to 4 for speed, a key for each tab; every single-key shortcut can be moved in Settings →
Controls. On a touchscreen, drag to pan, pinch to zoom and twist to turn. **No gamepad support**: don't tick
controller support.

## FAQ (draft)

- **Where are my saves?** On your PC, in `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves`. Uninstalling or
  verifying the game doesn't touch them. Export a career from the title screen to back it up or move it to another PC.
- **Steam Cloud?** Not at launch. (Say otherwise only once it is set up and tested on two PCs.)
- **Offline?** Yes, it needs no connection. (Keep only if the Steam client's offline check passes.)
- **Languages?** English only.
- **Graphics settings?** Ultra, High, Balanced and Low; AMD FSR 1 upscaling with a render scale and sharpening; a
  frame-rate limit of 60 or 30; day and night, and the weather, on or off; interface size from 90 % to 150 %.
- **Achievements?** 53, kept in the game on the Goals page. They are not Steam achievements. (Change this only once
  they are.)
- **Controller, Steam overlay, Mac or Linux?** Not in this version.
- **Something went wrong?** Settings → Advanced → Problem report saves a zip of the game's log, version and settings
  (and the saved game only if you switch that on) where you choose, to send with your report. Nothing is sent by
  the game.

## Support, privacy, credits (placeholders for Andrew)

- Support contact: `<SUPPORT_EMAIL_OR_URL>` (in Steamworks, not in the store page's text)
- Privacy: the Steam build sends nothing of its own (the GitHub copy only checks for a newer release). Unity's
  hardware statistics are on in Player Settings; find out what they send before writing a privacy line, and link a
  privacy notice if Steam asks for one: `<PRIVACY_URL>`
- Developer / publisher: `<DEVELOPER_NAME>` / `<PUBLISHER_NAME>`. The company in `Game/GameVersion.cs` (the exe's
  properties, the log's folder) stays "WareFlow" until Andrew names one; changing it doesn't move the saves.
- Credits: in the game (Settings → Sound → Sound credits) and in `SOUND-CREDITS.md`, `OFL.txt` and
  `THIRD-PARTY-NOTICES.txt` beside `WareFlow.exe`

## Pricing (not a decision)

$7.99–9.99 USD was an untested guess for 1.x and is still untested. A way to test it:

1. List 8–12 comparable Steam games (single-player logistics, warehouse or transport management, small
   teams) with their price, review count and median playtime from their store pages.
2. Ask playtesters question 14 of the survey (value range) after they have played, not before.
3. Compare the playtest's typical session length with the comparable games' playtimes.
4. Decide with Steamworks' regional pricing recommendations; set the price only in Steamworks, as the owner.

## Early Access (only if Andrew chooses it)

Not assumed. If chosen, Valve's Early Access questions need honest answers: why Early Access, how long,
what the full version adds, the current state, whether the price will change, how players' feedback is
used. A Steam Playtest is the free alternative for testing before a full release.
