# Steam store page draft (not published)

Draft copy for review. Everything here describes what the 1.4.0 build does; nothing is promised that isn't
in it. Price, release date, tags and Early Access are the owner's decisions; nothing has been submitted to
Valve. Store pages can't link to other websites.

## Title

**WareFlow: Logistics Command**

## Short description (draft, about 230 characters)

Run a warehouse from above. Dock the trucks, send the forklifts, crew the shifts and keep every shipment on
time, then grow from one distribution center to a network of four sites where every pallet you move is real.

## About this game (draft)

**Every pallet is real.** Trucks arrive at the gate, reverse onto your docks and leave. Forklifts carry each
pallet between trucks, racks and staging lanes. Stock, shipments and money follow from what physically
happens on the floor, so when stock runs out, it's because a pallet didn't make it to the rack.

**Sign clients, then deliver.** Clients offer contracts with their products, truck volumes, deadlines, pay
and the service level they expect. The workload bar shows how much of your forklift and dock capacity
they'd need at rush hour; take on too much and trucks queue on the road and shipments run late. Keep a
client's on-time share up or they walk away.

**Fix the bottleneck.** Every minute a truck or an order waits is booked to a cause: no free dock, busy
forklifts, empty racks, the gate queue, a dock fault. Where Time Went shows which waits cost most and what
would help. Needs Attention lists what's slowing you down, with a button to the fix.

**Crew three shifts.** Forklift operators, dock checkers and gate clerks walk in, take over at shift change
and learn on the job. Each has a trait (lead foot, steady hands, night owl…), works faster as they gain
experience, and costs more as they do.

**Grow the network.** Buy docks, forklifts, rack space, sorting, a yard tractor, a cold room and a training
centre. Reach new levels to unlock Riverside Hub, Eastport Cold Chain and Regional DC, each with its own
building, fleet and customers, all sharing one company's cash and reputation.

**Play at your pace.** A five-step guided first shift; 16 career goals with cash rewards; decisions for rush
orders, breakdowns and damaged pallets; pause, 1× to 8× speed, and an optional pause whenever a decision
appears; a daily report; three save slots with export and import.

## Features (draft list)

- A warehouse simulation where stock, money and on-time performance come from the pallets you actually move
- Contracts with real constraints: workload at rush hour, deadlines, service levels, renewals and walk-outs
- Four sites with their own buildings, fleets, crews and customer mixes, run side by side
- Staff in three shifts with traits, experience and training
- Upgrades that change the simulation, not just a number
- Causes for every delay, and a daily report that names the one worth fixing tomorrow
- A guided first shift, 16 goals, and events that ask for a decision
- Day and night lighting, four graphics settings, three UI sizes, fullscreen or windowed
- Plays offline; saves on your PC (three slots, export and import)

## Proposed tags (the owner picks; each checked against the game)

| Tag | Fits? |
| --- | --- |
| Simulation, Management, Singleplayer | yes |
| Strategy | yes, in the planning sense (capacity, contracts, staffing) |
| Logistics | yes: it is the game |
| Tycoon | partly: a business with money and growth, though no free building or theming |
| Isometric, 3D | yes (orthographic 3D view) |
| Casual, Relaxing | arguable; true with the pause and speed controls, not under pressure |
| Automation, Base Building, City Builder | **no**: players direct work, they don't build production lines or lay out buildings |
| Multiplayer, Controller, Early Access | **no** (Early Access only if the owner chooses it) |

## Screenshots

At least five, 1920×1080 or larger, 16:9, gameplay only (Valve's rule: no concept art, rendered stills,
awards or marketing text). See the shot list in
[marketing-assets-checklist.md](marketing-assets-checklist.md). Mark at least four as suitable for all ages.

## System requirements (PROVISIONAL)

Measured on one PC only (see [performance-matrix.md](performance-matrix.md)); confirm on real low-end
machines before publishing.

| | Minimum (provisional) | Recommended (provisional) |
| --- | --- | --- |
| OS | Windows 10 64-bit | Windows 11 64-bit |
| Processor | a 4-core x64 CPU from the last 8 years | a 6-core x64 CPU |
| Memory | 8 GB RAM | 16 GB RAM |
| Graphics | integrated graphics with DirectX 11 (Intel UHD/Iris Xe or AMD Radeon Graphics), on Graphics: Low or Balanced | a dedicated GPU with DirectX 11 (GTX 1050-class or better) for High and Ultra |
| Storage | 500 MB available | 500 MB available |
| Notes | 1280×720 or larger; mouse and keyboard | 1920×1080 or larger |

The Low/Balanced claims rest on Intel Xe-LPG graphics on this PC (a recent integrated GPU, faster than
older UHD 620-class chips). The game's processes use about 0.75–0.8 GB with a dedicated GPU; on Intel
integrated graphics the GPU process climbs to about 4.4 GB before the driver hands it back (performance
matrix), hence 8 GB minimum. The processor line is an estimate; check both on an older 4-core laptop.

## Controls

Mouse and keyboard (click to select, right-click to give orders, drag to pan, wheel to zoom, Q/E to rotate,
Space to pause, 1–4 for speed). Touch works on touch screens. **No gamepad support**: don't tick controller
support.

## FAQ (draft)

- **Where are my saves?** On your PC, in `%APPDATA%\WareFlow`. Uninstalling or verifying the game doesn't
  touch them. Export a save from the title screen to back it up or move it to another PC.
- **Steam Cloud?** Not at launch. (Only say otherwise once it is configured and tested on two PCs.)
- **Offline?** Yes, it needs no connection. (Keep only if the Steam offline-mode check passes.)
- **Languages?** English only.
- **Graphics settings?** Low, Balanced, High, Ultra; a frame rate cap; day and night on or off; UI size
  Compact, Standard or Large; Ctrl +/− for the whole interface.
- **Achievements, overlay, controller, Mac or Linux?** Not in this version.

## Support, privacy, credits (placeholders for the developer)

- Support contact: `<SUPPORT_EMAIL_OR_URL>` (in Steamworks, not on the store page body)
- Privacy: the game collects nothing and sends nothing; the developer confirms and links a privacy notice
  if Steam asks for one: `<PRIVACY_URL>`
- Developer / publisher name: `<DEVELOPER_NAME>` / `<PUBLISHER_NAME>` (also package.json `author`)
- Credits: in-game (Settings → Sound) and `THIRD-PARTY-NOTICES.md` inside the game files

## Pricing (not a decision)

$7.99–9.99 USD is an untested hypothesis. A way to test it:

1. List 8–12 comparable Steam games (single-player logistics, warehouse or transport management, small
   teams) with their price, review count and median playtime from their store pages.
2. Ask playtesters question 14 of the survey (value range) after they have played, not before.
3. Compare the playtest's typical session length with the comparable games' playtimes.
4. Decide with Steamworks' regional pricing recommendations; set the price only in Steamworks, as the owner.

## Early Access (only if the owner chooses it)

Not assumed. If chosen, Valve's Early Access questions need honest answers: why Early Access, how long,
what the full version adds, the current state, whether the price will change, how players' feedback is
used. A Steam Playtest is the free alternative for testing before a full release.
