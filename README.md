# WareFlow: Logistics Command

An isometric warehouse logistics management game for the browser and for
Windows (see Windows desktop app). You start in a small van unit at
**Southfield**, seen from above, and grow it into a warehouse for lorries and a
distribution centre for artics: trucks arrive at the gate,
reverse onto loading docks and leave; forklifts carry every pallet between the
trucks, the racks and the dock staging lanes; staff walk the floor and work in
shifts; stock, shipments, money and performance all follow from what physically
happens in the world. Click anything like an RTS unit, give orders with a
right-click, sign clients and keep them happy, buy upgrades, roster your crews,
and open more sites as the network grows.

![WareFlow in play](docs/screenshot-overview.png)

## Run it

Requirements: Node.js 24.11 or newer, the Node 24 LTS line (see `.nvmrc`; Electron 45 runs Node 24 too).

```bash
npm ci             # installs the exact versions pinned in package-lock.json
npm run dev        # opens http://localhost:5173
```

Other scripts:

| Script | What it does |
| --- | --- |
| `npm run build` | Type-check, then build a production bundle into `dist/` |
| `npm run preview` | Serve the production build locally |
| `npm run typecheck` | Strict TypeScript check only |
| `npm run lint` | ESLint with type-aware rules (`typescript-eslint`, React hooks) |
| `npm test` | Unit tests for every simulation system (Node's test runner via `tsx`); `npm test -- staff` runs one file |
| `npm run sim:test` | Headless run of the acceptance scenario (A–O checks, see below) |
| `npm run check` | Type-check, lint, unit tests and the acceptance scenario together |
| `npm run sim:soak -- 120 buyForklift,extraDock` | Long headless run (sim minutes, then optional upgrades, seed, storage strategy and network level) that reports throughput, money and anything stuck |
| `npm run sim:career -- 72 20481 0.85` | A headless career (game hours, seed, rush-hour workload limit, then optionally the report interval, `unit` or `classic`, and `decide`): a simple player accepts the offers that fit, buys a forklift or a dock to make room, takes every decision's default (with `decide`, its first option when the cash allows), and the run reports levels, profit, on-time share, workload, why shipments ran late and what moved reputation — for balancing |
| `npm run audio` | Rebuild the sound samples in `public/audio` from the original recordings (git, Python 3 with NumPy and SciPy, ffmpeg; see Sound) |
| `npm run desktop` | Build the game and open it in the desktop app from source (any OS) |
| `npm run desktop:win` | Type-check, build and package the Windows installer and portable .exe into `release/` (run it on Windows) |
| `npm run desktop:steam` | The same game packaged as a plain folder for a Steam depot, `release-steam/win-unpacked/`, which leaves updates to Steam (run it on Windows) |
| `npm run desktop:smoke` | Launch the desktop app on the current `dist/` build in self-check mode (see Windows desktop app); pass a packaged `.exe` to check that instead |
| `npm run steam:validate` | Check `release-steam/win-unpacked/` file by file before it becomes a Steam depot, and write its manifest (see Steam build) |
| `npm run steam:scripts -- --app <id> --depot <id>` | Write the SteamPipe build scripts for that App ID and depot (a preview build unless `--upload`); prints the steamcmd command, uploads nothing itself |
| `npm run desktop:bench -- high,low 15` | Play a busy saved game in the desktop app on the current `dist/` build at each Graphics setting and report frames per second and frame times (vsync off; `--vsync`, `--shots=<folder>`, `--settings={"upscaler":"fsr","renderScale":67}` for an upscaler, and Chromium switches after `--`, see the script) |
| `node scripts/desktop-session.mjs 10 high 4` | Play the busy save for 10 minutes at 8× and report the frame rate and memory every 30 s (`--size=1920x1080`, Chromium switches after `--`) |
| `node scripts/ui-qa.mjs` | Screenshots and a readability audit (contrast, clipping, small text and controls) at five resolutions, three UI sizes and 125/150 % scaling, into `.cache/ui-qa` |
| `node scripts/world-shots.mjs <folder> --save=<save.json>` | Photograph one saved game from fixed cameras at fixed hours and weather with the HUD hidden (the busy bench save unless `--save` names one that exists), so two runs on different code compare the art alone; `--only=<names>` picks shots, `--quality=`, `--hud` |

### Windows desktop app

WareFlow also runs as a desktop game on 64-bit Windows 10 and 11, with no
browser or Node.js needed. Every build comes in two forms:

- `WareFlow-Setup-<version>.exe` installs the game for your Windows user (you
  can pick the folder) with Start menu and desktop shortcuts; remove it from
  Settings → Apps.
- `WareFlow-<version>-portable.exe` is a single file that runs without
  installing.

**Getting it.** Players download both from the
[releases page](https://github.com/Amepps1994/wareflow-releases/releases) of
the public `wareflow-releases` repository, which holds nothing but the
downloads, so this repository's code stays private. A release goes there for
each version you publish (see Updates below), and installed copies update from
it. The **Windows app** workflow also builds both when you choose **Run
workflow** in the Actions tab (with Publish left unticked) and on a pull request
that changes the desktop shell or the dependencies: open the run and download
the `wareflow-windows` artifact (a zip with both files, kept for a day). Pushes
to `main` and version tags no longer start it, since 2.0.0's game is the Unity
one in `unity/`, built and published from the PC. To build them
yourself, run `npm ci` and `npm run desktop:win` on a Windows PC; they land in
`release/`. The builds are not code-signed, so the first launch shows
"Windows protected your PC": choose **More info → Run anyway**.

**Playing.** The game opens maximized the first time, and after that where you
left it: size, position, maximized or fullscreen (fitted to the screen it
opens on, if that one is smaller). F11 or Alt+Enter toggles
fullscreen (also under Settings → Display). Ctrl + and Ctrl − change the
interface size from 80% to 125% (Ctrl 0 resets it), which helps on a laptop
whose Windows display scaling leaves the panels covering the warehouse; it is
remembered too. The game pauses while its window is in the background and
carries on when you come back (Settings → Display → Pause in background; with
it off the game keeps running while its window can be seen, but a minimized
window always stops). Quit from the title screen or with **Save and quit** in
the account menu. On laptops with two graphics chips it asks Windows for the
faster one, and where the graphics driver can't be used (missing, blocked by
Chromium, or a virtual machine) it draws in software instead, slowly; Graphics:
Low helps there. One copy runs at a time (starting it again brings the open
window forward). The title screen shows the version. If the game's page ever
stops or freezes, a message offers to reload it (progress autosaves every 30
seconds) or quit. Progress is saved under `%APPDATA%\WareFlow`, shared by the
installed and the portable copy, separate from any browser's save, and kept
when the game is updated or uninstalled. Fonts and sounds ship inside the game,
so it plays offline; links such as the sound credits open in your default
browser. **Export** on a saved game writes it to a `.json` file (the Save
dialog starts in Documents, and the title screen then says where it went) and
**Import save** reads one back, so a career can move between computers or from
the browser version to the app.

**Updates.** Once per launch the game asks GitHub whether a newer release is
out. The installed game then downloads it in the background and installs it
when you quit, so the next launch is the new version; the title screen and
Settings → Advanced show how far it has got, with **Restart now** to install it
straight away (the game in progress is saved first). Saves carry over, since
the installer replaces only the game's own files. Two switches under Settings →
Advanced control this: **Automatic updates** off makes the title screen ask
first (**Update** downloads it), and **Check for updates** off stops the game
asking GitHub at all. Switched off while a new version is already
downloading, Automatic updates keeps it from installing when you quit (only
**Restart now** installs it then), unless you pressed **Update** for it; Check
for updates off keeps it out either way. If a download fails, **Try again**
starts it over, and a launch that found no network asks GitHub again the next
time you open Settings or the title screen. The portable .exe can't replace
itself, so it only says when a newer version is out and links to its release
page. Nothing reaches
players until you publish a release. Once, before the first one:

1. Create a public repository named `wareflow-releases` with **Add a README
   file** ticked (a release needs a commit to attach its tag to). It holds only
   releases; the game's code never goes there.
2. Create a fine-grained personal access token (GitHub → Settings → Developer
   settings → Personal access tokens → Fine-grained tokens) with access to only
   `wareflow-releases` and the **Contents: Read and write** permission.
3. In this repository, add it under Settings → Secrets and variables → Actions
   as a secret named `RELEASES_TOKEN`. When the token expires, make a new one
   and replace the secret; until then publishing stops at its first step.

Then, for each release:

1. Set the new `version` in `package.json` (for example `1.3.0`), commit it and
   merge it to `main`.
2. In the Actions tab open **Windows app**, choose **Run workflow** on `main`
   and tick **Publish**. A version that is already published is refused, and so
   is one older than the latest release there (2.x is, so a 1.x version can no
   longer be published over it). Pushing a tag no longer publishes.
3. The **Windows app** workflow builds and tests the release and publishes it
   on `wareflow-releases` with both `.exe` files, `latest.yml` and the
   installer's `.blockmap`. Installed copies pick it up the next time they
   start.

An installed copy only ever installs what the latest release on
`wareflow-releases` lists in `latest.yml`, fetched over HTTPS, and checks the
download against the SHA-512 there before running it; a draft or pre-release
is ignored, and deleting the release (or publishing a newer one) stops it
spreading. Whoever holds the token can publish there, so it lives only in that
secret. A copy
downloads only what changed when it can (the `.blockmap` files), otherwise the
whole installer. What the updater did on the last launch is in `update.log`
next to the save.

**Steam build.** `npm run desktop:steam` (on Windows) packages the same game
as a plain folder, `release-steam/win-unpacked/`, to make a Steam depot from;
`electron-builder.steam.yml` changes only that on top of
`electron-builder.yml`. Steam installs and updates that copy, so it has no
installer and no `app-update.yml`, its packaged `package.json` names the
`steam` channel, and the game never runs its own updater there (which would
otherwise install a second, non-Steam copy whenever GitHub is ahead):
Settings shows no update switches. A copy the Steam client starts
(`SteamAppId` set to a Steam game's id) leaves updates to Steam as well.
`npm run steam:validate` checks the folder file by file (WareFlow.exe at the
root, Electron's files, the game inside `app.asar` at this version and channel,
no updater settings, nothing that must never ship such as keys, Steam login
files, saves or screenshots) and writes `release-steam/steam-manifest.json`
with every file's size and SHA-256; `npm run desktop:smoke -- --channel steam
release-steam/win-unpacked/WareFlow.exe` launches it. Getting it onto Steam
(SteamPipe scripts, Steamworks settings, the checks to make in the Steam client,
store page drafts and the release gates) is in [docs/steam/](docs/steam/release-readiness.md).

**How it works.** `desktop/main.mjs` is a small [Electron](https://www.electronjs.org/)
shell around the same `dist/` build the browser gets, and `electron-builder.yml`
packages it. The game is served from `wareflow://game/` rather than from files,
which gives it a fixed origin (so `localStorage` saves persist) and lets it
fetch its sounds; the window has no menu bar, runs the page sandboxed with a
content security policy, and never navigates away from the game.
`desktop/preload.cjs` hands the page a small bridge (`window.wareflowDesktop`,
wrapped by `src/game/desktop.ts`) for fullscreen, the interface size,
quitting, updates and how an exported save went. `desktop/updates.mjs` runs
updates with [electron-updater](https://www.electron.build/auto-update), which
reads the `app-update.yml` that `electron-builder.yml`'s `publish` section puts
in the app; electron-updater is the app's only runtime dependency, since Vite
bundles everything the page uses. Run from source, `WAREFLOW_UPDATE_FEED=<folder URL>`
stands in for GitHub: a folder with a `latest.yml` (`latest-linux.yml` on
Linux) and the installer it names, to try the notice and the download. The
window's place and size live in `window-state.json` next to the
save. Each save, import and delete asks the desktop app to write it to disk at
once, so a game ended the hard way (Task Manager, a forced shutdown) keeps it.
`npm run desktop:smoke` launches the app four times with `WAREFLOW_SMOKE_TEST` set:
each launch waits for the title screen and checks WebGL, the bundled fonts, a
sound sample, the bridge (including the update check, which a self-check never
sends, and which the Steam build leaves out), the Quit button and, packaged,
`app-update.yml` (which the Steam build must not have), that nothing was asked
of the network, and that each launch sees what the ones before it saved; the
third is killed the moment it has saved. `--channel steam|github` checks the
channel, and `--steam-env` starts the game as the Steam client would. The workflow runs it against the
packaged `WareFlow.exe` and the Steam build's (which it packages but never
uploads), then runs `scripts/desktop-update-test.mjs`, which
installs the setup `.exe`, packages the same game as the next patch version,
serves that to the installed game in place of GitHub and checks that the game
downloads it, installs it as it quits, and starts as the new version with its
save intact.

### Continuous integration

`.github/workflows/ci.yml` runs on every push and pull request: it installs
the locked dependencies with `npm ci` (cached between runs), then runs the
type-check, the linter, the unit tests, the acceptance scenario and a production build, and
uploads `dist/` as a build artifact for a day. `.github/workflows/windows.yml` builds
and checks the Windows app on Run workflow and on pull requests that touch the
desktop shell or the dependencies (see above). `package-lock.json` pins every package,
including the platform builds of esbuild and Rollup for Linux, macOS and
Windows, so a fresh clone installs the same versions everywhere.

To pick up newer versions, run the **Refresh lockfile** workflow from the
Actions tab: it runs `npm update` within the ranges in `package.json`, proves
the result installs cleanly with `npm ci` and passes every check and the build,
and opens a pull request with the new lockfile. The new packages run with a
read-only token and none left on disk; a second job, which runs no npm, pushes
the branch and opens the pull request. A pull request a workflow opens starts
no runs by itself, so that job also starts CI and the **Windows app** workflow
on the branch: check both passed before merging. Locally, `npm update` followed
by `npm run check` does the same.

## How to play

The first time the game starts, the title screen asks for your **profile**: the
name, job title and badge colour you play under, shown at the top of the screen
in every game. It stays on the computer (there is no online account), apart from
the save slots, so exported saves don't carry it. **Skip for now** plays without
one and is remembered, so the form does not come back at the next launch; the
badge in the title screen's corner, or **Edit profile** in the account menu,
makes or changes it later.

Start a **New game** for the guided first-shift mission, or **Quick start** to
skip it (the yard autopilot is then on). The mission walks through the whole
game in ten steps, each on a card in the left column with a **Show me** or a
button to the tab it is about (the tab pulses along the top until it is open):
a delivery arrives and is given a dock, unloaded and put away; the **Stock**
tab; an order loaded and sent out; the **Staff** tab; a first upgrade; the
**Contracts** tab; and how the business grows. Finishing it pays $2,000 and
150 XP and pulls the camera back to show the whole site; skipping it pays
nothing. Progress autosaves every 30 seconds.
There are three save slots, so you can keep three careers side by side: a new
game goes into the first empty slot and never replaces a career without asking
which one (**Start over** after a bankruptcy takes a free slot too, and otherwise
asks before replacing the bankrupt career's own slot, so its last save stays
loadable). **Continue** resumes the most recent career, **Saved games** on the
title screen loads, exports (to a `.json` file) or deletes any of them,
**Import save** adds an exported one (into an empty slot, or one you choose to
replace), and the account menu has **Save now** and **Main menu**. **Replay the
guided shift** in the account menu saves the career and makes the next **New
game** a practice run: it takes no slot and is never saved, Continue still
resumes the career, and the top bar says so for as long as it runs, with **Back
to my career** (also in the account menu) to return to it, paused or running as
you left it.

At midnight a **day report** sums up the day that just closed: revenue, costs,
penalties and the net result against the day before, shipments and how many
were late, the XP earned and how far that leaves the next level, a line per
site once you run several, and the delay most worth
fixing tomorrow with a button to the upgrade or staff change that helps. It
does not pause the game; turn it off under Settings → View. The Performance tab
keeps a chart of each day's net result for the last two weeks (profit above the
line, a loss below it; point at a bar for that day's figures), with the last
seven days in a table under it.

The screen stays clear for the warehouse: under the top bar there are only
the tabs, the camera controls and the cards that need you now (a decision,
the guided shift, a new level, the day report). The tabs open each part of the
business in the panel on the right, one at a time: **Overview**, **Contracts**,
**Stock** (stock levels against their reorder points, expedited reorders and
the storage strategy), **Staff**, **Upgrades**, **Performance** and **Goals**,
with a count where something waits for you. Click the tab again, use the panel's
close button or press `Esc` to close it. **Overview** is the dashboard: the
site's headline numbers, what needs attention, today's target, the docks,
forklifts and trucks (one list at a time), shipment tracking and your next
goals. Clicking something in the yard opens its details in the same panel. On the
right of the strip are the network level and the XP to the next one, the
company's reputation and the building's size.

The **bell** in the top bar counts only what needs you: late, short or
damaged deliveries, low stock, trucks on the road, client news, decisions and
goals, which also pop up as toasts. Routine news (a delivery on time and in
full, a repair finished, the confirmation of something you just did) goes into
it already read, under **Earlier**, while a delivery's +$ floats up over the
truck.

The job: keep goods moving and shipments on time, for clients who pay for it.

- **Clients** send the trucks. Each site opens with a few clients under
  contract; new ones offer contracts every few hours (see Clients and
  contracts). Sign them to grow, but only as far as the site can cope.
- **Inbound trucks** bring what the clients ordered: sacks of mail and parcels
  in roll cages, or pallets of goods. Give them a dock. At a **conveyor dock**
  (inbound only) the dock crew lifts each cage or pallet onto a conveyor that
  carries it up over the aisle to the sorting area, where a sorter scans it
  before a forklift puts it away; at any other door forklifts unload each
  pallet and carry it in. Stock on hand only rises when a pallet lands in
  storage.
- **Outbound orders** are picked from the racks to an outbound dock's staging
  lane by forklift. Dock the truck there and forklifts load it. When it leaves, the order is in
  transit and pays on delivery. Its deadline is at the customer, so the truck
  and shipment panels count down to when it must **leave by**: the drive there
  and six minutes to get out of the yard come off the deadline. Past that
  time the order shows Delayed, and the yard autopilot sends a truck still
  waiting for stock off with what it has.
- **Money**: revenue on delivery (bonuses for express and rush work, pro-rated
  for part-loads), wages for everyone on site, equipment and building costs,
  detention fees for trucks kept waiting, penalties for late orders and claims
  for damaged goods. The bank allows $15,000 of credit: fall below −$15,000
  and the run ends. The cash chip shows the credit left once you are overdrawn,
  and anything that would cross the line (a paid decision, a dock repair, an
  expedited reorder, a contract's cancellation fee) is refused instead.
- **Reputation** (the star on the right of the tabs) follows your service. A
  shipment on time adds to it, but less the higher it already is, while a late
  one costs 3, so it settles a little above your on-time share (about 92 at
  90% on time, 96 at 95%) instead of filling up. Short loads, trucks queued on
  the public road, damaged goods shipped, declined rush orders, clients lost
  and trucks turned away cost it too; the Performance tab shows what moved it
  today. Better reputation brings bigger, better-paid offers sooner, and
  growing a building and opening a site each need some.
- **Bottlenecks** are real: when every dock is busy trucks queue in staging and
  then on the public road; when forklifts are busy jobs wait; when the racks are
  full unloading stops; when stock runs out orders ship short; batteries run
  down and forklifts must charge; a forklift with nobody aboard stays parked.
  The **Needs attention** list explains what is slowing you down and links to a
  fix (press `N` to jump from one item to the next), and **Where time went** (Performance tab) shows which waits cost the
  most and what made shipments late.
- **Upgrades** (right panel) change the simulation: extra docks and rack faces
  are built into the warehouse, more forklifts join the fleet, the sorting
  area puts deliveries through sort lanes and sorters before the racks, with a
  conveyor from the inbound dock (see The sorting area and the conveyors),
  automated sorting speeds every pallet move, the yard
  upgrade speeds trucks, chargers charge faster, the
  operations software makes the autopilot smarter, the cold room stores frozen
  goods, the yard tractor helps trucks onto the docks, the training centre
  makes your staff learn faster (see Skills and traits), and the **Site**
  section rents the office block for the office roles (see The site office),
  builds the breakroom (see The breakroom and staff welfare) and adds bays to
  the staff car park (see The staff car park).
- **Events** (rush orders, breakdowns, dock faults, traffic, stock mismatches,
  early arrivals, surges, damaged pallets) ask for a decision; if you ignore
  one, its default happens when the timer runs out (a decision at a site you
  are not looking at waits until you get there). A damaged pallet or a stock
  mismatch left as it was can still be repacked or recounted later, from the
  pallet's panel or its right-click menu (a repack even aboard its truck,
  until the truck pulls away). The notification bell keeps a link to it, and
  with the roof cut away a damaged pallet has a red pin and a miscounted one
  an amber pin. Turn on Settings →
  View → **Pause for decisions** and the clock stops when one appears at
  the site on screen, then carries on at the same speed once you decide
  (unpausing by hand while it waits is respected).
- **Progression**: shipments earn XP, 12 per pallet on time and only 3 when
  late (the +$ that floats up from a finished shipment says how much). The
  network levels take 3,000, 10,800 and 31,100 XP in all, each step 2.6 times
  the one before, so the later ones take longest (`XP_CURVE` in
  `config/levels.ts`; a career saved under the shorter levels of 1.5.2 keeps
  its level and its place on the bar). Each network level brings bigger
  contract offers (more trucks, bigger loads, tighter windows, better pay), new
  kinds of goods and the next site, and a card in the left column lists what
  it unlocked. A level never adds traffic by itself: the work comes from the
  contracts you sign.
- **Warehouse size**: a new career starts in a **small unit** with two van
  doors, three rack lines and two forklifts, and only vans come in; the rest
  of the building stands empty and grey. **Upgrades → Warehouse
  size** grows it into a **warehouse** (network level 2, 65 reputation,
  $24,000: a third dock, two more rack lines and lorries) and then a
  **distribution centre** (level 3, 75 reputation, $48,000: a fourth dock,
  another rack line and artics). The bigger contracts need the bigger
  building (small at a unit, up to medium at a warehouse, all sizes at a
  distribution centre), a bigger building costs more to run, and docks or
  racks bought before growing carry over. A career saved before warehouse
  sizes keeps its building as it was and takes every truck.
- **Daily target**: each day sets a different challenge across the company,
  in turn: a **shipments day** (nine in ten of the shipments your clients book
  in a day, 90% of them on time), a **punctual day** (fewer shipments, but 97%
  on time) and a **profit day** (a net result for the day, revenue less wages,
  costs and penalties, of 45% of what your clients pay in a day, so repairs,
  penalties and idle crews can sink it). Each is set from the clients you have
  (the first day's from the hours left) and the midnight notice says what the
  new day asks for. The card in the left column shows how far you are; a
  target met pays a reward and 50 XP at midnight (a punctual or profit day a
  quarter more), and days met in a row build a streak that raises the reward
  by a quarter a day, up to double. A missed day starts the streak again. A
  target saved before the kinds stays a shipments day.

### Weather and the calendar

The site has weather, planned a day ahead so you can work around it. The chip
beside the clock shows what the sky is doing, the temperature and the month,
and when the current spell passes or the next one is due; point at it for the
forecast of the day ahead. The career opens in October and every game week is
a month, so the seasons turn: autumn fog and rain, snow on a cold winter day,
heatwaves in summer. Weather only ever slows things, and never indoors:

| Weather | What it does |
| --- | --- |
| Rain | Trucks run about 12% slower on the public road and reverse onto the docks more carefully; deliveries due during it arrive about 5 minutes late; people walk a little slower across the yard |
| Fog | Trucks crawl on the road (28% slower) and take their time onto the docks; deliveries arrive about 11 minutes late |
| Snow | Trucks are slow on the road (38%) and the icy apron; deliveries arrive about a quarter of an hour late; everyone walks with care; forklift batteries drain a little faster |
| Heatwave | Forklift batteries run down 15% faster with the fans on and the crews walk slower in the heat |

A lighter spell does less (every effect scales with its intensity). A delivery
held up on the road books the time to **Weather on the road** in Where time
went, so a late shipment names it. The weather is drawn from the career's
seed, so the same career always has the same weather, and it never changes
the game's other random events. Rain, snow, fog and grey skies show in the
world, the yard shines wet after a shower and whitens under snow, and rain is
heard on the roof; Settings → View → **Weather** turns the picture off and
keeps the forecast and its effects.

### Peak season

On the same calendar, the last days of November bring the parcel hub's
busiest weeks: nine days of **peak season**, from Black Friday to the week
before Christmas, every year of the career. The post and parcel carriers book
60% more trucks and every other client 20% more, and every pallet pays 15%
more. The company is told three days ahead, and from then the Overview page
shows a **Peak season** block: what is coming, then the day it is on and the
company's shipments, on-time share and revenue so far. There you can take on
**agency crews** for the site, up to two: each adds a sorter to every shift
where the site has a sorting area, and the first puts a second clerk on the
gate (the fast lane); they are rookies at a 25% premium on the wage, marked
**Agency** in the Staff tab, and they are released when the peak is over, with
a report of what the company moved. Let them go sooner from the same block.

### Goals

The **Goals** card in the left column shows the next three career goals, how
close each one is and what it pays. There are 18 in three chapters: **Find
your feet** (a new client, ten shipments for new clients, a first upgrade, a
day in profit, storing by demand, level 2), **Grow the business** (growing
into a warehouse, five clients, 90 reputation, an Expert on the team, a
second site, growing into a distribution centre, a day 95% on time at one
site) and **Run the network** (level 4, all four sites, a $30,000
day, ten Experts, 2,000 shipments). The goals your opening clients would reach
on their own (ten shipments, a day in profit, level 2, 90 reputation, the
on-time day) count once you have signed a client of your own, and the two day
goals count from the day you sign (the next day if you sign after 16:00). Each
pays $500 to $12,000 into the company's cash the moment it is met, at any
site, with a toast saying what to aim for next. Press `G` (or **All goals** on
the card, or **Goals** in the account menu) for the full list; the arrow on
the card folds it down to one line. A career started before goals existed
keeps the ones it has already met, without paying for them, and one started
before warehouse sizes counts the two growth goals as met the same way.

### Achievements

Under the goals (press `G`) are 30 **achievements** in three groups: the
career (a first client, the levels, the sites, a hundred and a thousand
shipments), mastery (a perfect day, a golden week of nine in ten on time, a
$30,000 day, a peak season seen through, a safe site) and oddities (the night
shift, shipments on time in rain, fog, snow and a heatwave, a hundred-shipment
day, every dock and forklift busy at once, two of them hidden until earned). Each is earned once,
for the company, with a notice; a career that has used the developer tools
earns none, and a career from before achievements gets the ones it has already
earned quietly when it first loads. The desktop app is handed each one as it is
earned, so a Steam copy can unlock the same list there.

### Clients and contracts

The **Contracts** tab (handshake icon) is where the work comes from:

![The Contracts tab with an offer](docs/screenshot-contracts.png)

- **Workload**: the share of the site's forklift and dock capacity your
  clients need in the rush hours (9–11:30 and 14–16:30, about 40% busier than
  the day's average). Past the mark (85%) trucks start to queue and shipments
  run late. More forklifts and docks lower it.
- **Offers** arrive every few hours (sooner with a good reputation), up to
  three at a time, and expire after a few hours. Each states the client's
  products, deliveries and orders a day, pallets per truck and truck types,
  how long you have to unload a delivery or get an order out (four minutes
  more for each pallet over four, so big loads get the door time they need),
  the pay per pallet and the XP a day it brings if every shipment is on time,
  the service level it expects (80% on time: 8 of its last 10 shipments), the
  term (2–4 days) and what accepting it would do to your workload. Offers are sized to the network level and pay more the better
  your reputation. Frozen food needs a cold room first.
- **Clients** each show their recent on-time share against what they agreed.
  Fall below it and the client warns you; if it does not recover within eight
  more shipments, they walk away (reputation −6). A site's opening clients
  give it twelve hours to settle in: nothing shipped for them before then is
  judged. In their first term they warn but do not walk away: poor service
  costs their renewal instead. A client in good standing offers to renew near
  the end of the term, for a little more work at a little more pay. You can
  cancel a contract early for half a day's revenue (at least $1,000) and some
  reputation.
- **A client who leaves** (term over, walked away or cancelled) still sends
  the trucks already booked. Two hours on, once those are in, it collects the
  stock no remaining client orders, a truckload at a time, and pays $20 a
  pallet for the handling (damaged pallets bring claims, as on any order). A
  collection has no deadline, so its picks wait behind your orders and its
  truck bills no detention; it earns no XP and does not count as a shipment.
  Until then the Inventory list marks that stock **No client** (awaiting
  collection), and the storage alert says when it fills much of the racks.
  Sign a client who stocks the same products and the stock stays: a
  collection not yet loading is called off, even one whose truck is on its
  way to the door.

Deliveries keep about eight hours of each client's orders in stock (a client
skips a delivery while it holds twice that, after you take on extra loads, say),
so the racks neither empty nor overflow as clients come and go. Unhappy clients and
waiting offers appear under Needs attention, and contract notifications open
the tab.

### Why shipments are late

Every minute a truck or an order waits is booked to a cause: waiting for a
dock (none free) or for a dock assignment (one stands free), for forklifts, for
picks, for stock, racks full, the gate queue, yard traffic, dock faults or
traffic on the public road. **Where time went**
(Performance tab) shows today's split, how many late shipments each cause
made, and the upgrade or staff change that would help most; a truck's panel
lists the time it lost (and, once the truck has left, how its trip ended:
where the load went, what it carried, whether it made its deadline and what
it earned), and a late notice says what held it up.

### Sites

Open the site menu (the site name in the top bar, left of the clock) to see the
network:
**Southfield DC** (WH-01), **Riverside Hub** (WH-02, level 2, 65 reputation,
$30,000), **Eastport Cold Chain** (WH-03, level 3, 75 reputation, $45,000) and
**Regional DC** (WH-04, level 4, 82 reputation, $70,000). Each opens bigger
than the last, with its own facilities, fleet, crew, starting stock and
customer mix: Riverside is a warehouse (vans and lorries) for electronics and
machine parts with four docks, Eastport a distribution centre with four docks
and a cold room for frozen goods, and Regional the largest distribution
centre, which takes hazardous goods. Riverside can grow into a distribution
centre like Southfield. Every open
site keeps running while you look at another one; they share the company's
cash, reputation and network level, so a busy site pays for a quiet one. A
serious problem, a new decision or contract news (an offer, a renewal, an
unhappy client) at a site you are not watching pops up as an alert naming the
site, a decision there keeps its full timer until you arrive, and the site menu
shows how each one is doing and what is waiting there. Click a site to switch to
it, or press `[` and `]` to step through the open sites.

### Staff and shifts

The **Staff** tab rosters three shifts (day 06–14, evening 14–22 at +10% pay,
night 22–06 at +30%) and three roles, each with a coloured vest in the world:

- **Forklift operators** (orange) walk in through the personnel door, climb onto
  a forklift and drive it. A forklift without an operator stays parked. By
  default every forklift is crewed on every shift; switch that off to set the
  operator count per shift by hand (fewer people at night saves wages but
  leaves forklifts idle).
Everyone has a face and hair of their own (picked like their name), a white
hard hat and the vest of their role on the floor, or shirt sleeves and a
lanyard at a desk in the office; dock checkers and sorters carry a hand
scanner at their post. The floor is signed as a hub's is: INBOUND painted at
a conveyor door and OUTBOUND at a door that loads orders only, GOODS IN and
GOODS OUT plates beside the dock numbers outside, SORTATION across the
sorting area, and yellow rack-end protectors at every aisle mouth.

- **Dock checkers** (lime) stand at the doors where trucks are docked. Without
  one, the forklift operator checks and signs for every pallet at the door,
  which costs about 50 seconds per pallet; at a conveyor door the checker
  unloads onto the conveyor, about twice as fast as the driver alone.
- **Gate clerks** (blue) check trucks in and out. With none on duty the gate is
  a slow self-service kiosk; two run a fast lane.
- **Sorters** (yellow), once the site has a sorting area, stand at the sort
  benches and scan, check and label every delivery (see The sorting area and
  the conveyors).

At each shift change the next crew walks in and takes over: drivers finish the
job in hand, park, and hand the forklift over before walking home. A forklift
holding position for you is handed over where it stands; with no relief coming,
its driver parks it first. Walkers stop
for forklifts crossing their path. Click anyone to see who they are and what
they are doing.

By default every forklift is crewed and every door has a dock checker on every
shift, with one gate clerk. The roster shows what each shift costs per hour;
wages are paid for everyone on site and appear as their own line under
Performance. Someone cut from a shift stays on the books for a day and comes
back, the most experienced first, if you raise the count again. The **Needs
attention** list flags a forklift with no operator, a dock without a checker
and a gate on self-service, with a link to the Staff tab.

#### Skills and traits

Everyone on the payroll is a person with a **trait** of their own, shown as a
purple tag beside their name, and a **skill level** shown as three pips:

| Trait | Who | What it does |
| --- | --- | --- |
| Lead foot | Operators | Drives 10% faster, but the battery runs down 10% sooner |
| Steady hands | Operators | Lifts, picks up and sets down pallets 20% faster |
| Eco driver | Operators | The battery lasts a third longer |
| Quick counter | Dock checkers | Pallets change hands 20% faster at the door they check |
| Fast typist | Gate clerks | Checks trucks in and out 25% faster |
| Sharp eye | Sorters | Scans, checks and labels pallets 25% faster |
| Night owl | Night shift, any role | Works 8% faster |
| Quick learner | Anyone | Gains experience twice as fast |
| Brisk walker | Anyone | Walks 30% faster, so reaches their post and takes over sooner |
| Veteran | Anyone | Joins already Skilled |
| Organiser | Office staff | Their office work goes 20% further |

Staff start as **Rookies** and learn on the job: every hour at their post
(aboard a forklift, at a dock door, at the gate) counts, and they become
**Skilled** after 16 hours and **Experts** after 48. Skilled staff do the job
7% faster than rookies and experts 14% (operators drive, corner and handle
pallets faster, checkers speed up the pallets at their door, clerks check
trucks in and out sooner), and they are paid $2 and $4 an hour more. A
promotion on the job is announced.

**Skills and training** at the bottom of the Staff tab lists each shift's crew
with their trait, level and hours towards the next level. **Train** moves
someone up a level at once ($600 to Skilled, $1,500 to Expert), and one button
trains a whole shift. A person's panel shows the same, with what their level
and trait do. The **Training centre** upgrade (Staff, level 2) makes everyone
learn 50% faster and training a quarter cheaper; its second level has new hires
arrive already Skilled. When you cut a shift's crew the least skilled go first,
so your experts stay. Traits are picked like names, from the site and the staff
number, so a site always has the same people and hiring never changes how the
rest of the game plays out.

#### Mail, parcels and goods

Every delivery and every order is made of what the client ordered: **sacks of
mail** and **parcels**, which travel in roll cages (a cage to a pallet
position), or **pallets of goods** (water, boxes, gloves, electronics and the
rest). The post (Larkspur Post) and a parcel carrier (Parcelway Couriers) offer
contracts from level 1, and a new career's small unit opens with Larkspur Post
as one of its three clients, its first delivery three cages of parcels and two
of mail. A truck's panel and the delivery notices say what a load is made of;
on the conveyor the cages show as the sacks and parcels in them.

#### The parcel hub

Every career started since the hub came, and every site opened since, runs in a **parcel hub**, laid out the way a
parcel carrier's hub is: the deliveries come in at one side, the vans and lorries load at the opposite side, and the
sorting happens between them. The hub is a longer, deeper shed than the classic building:

- **Inbound doors** in the north wall (Inbound door 1, 2…), every one a conveyor door with its boom and a feeder that
  climbs to an overhead line behind the wall and runs to the sort hall. No forklift works them: the dock crew lifts
  the cages onto the boom. Trucks reach them by a ring road round the west end of the building to a north yard, so
  a delivery's trip from the gate to its door is a few game minutes longer than to a door on the yard. The door never
  stands idle for that trip: the delivery next for a door a truck is unloading at sets off while it unloads, drives
  round and waits on the north dock lane at its reverse start, and backs in the moment the door is handed on, as
  trucks queue at a real hub. (A truck waiting there can be sent away, not held or re-assigned.)
- **Outbound doors** on the yard (Dock 1, 2…), where the forklifts stage orders and load the vans and lorries, with
  the truck park, the gate, the yard tractor and the office where they always were. A hub's doors keep to their wall:
  no door is opened to both directions, no conveyor is fitted to a loading door or taken out of an inbound one.
- **The chute bank** in the middle, as a parcel carrier's hub has it: the overhead line comes down to a loop sorter
  running along the hall (what finds no free chute goes round the loop again and drops into the first chute that frees
  as it comes past; only once the loop itself is full does the line back up to the doors), a slide chute drops from it to a roll cage at the foot
  of each of its sixteen chutes, and the sorters work the cages from the walkway in front of them. No forklift enters
  the bank: a sorter scans and labels each cage, then pushes it to a holding row (or, if it arrived damaged, to the
  **repack bench** on from the last chute, where it is repacked, about 70 game seconds at a rookie's pace, so no
  damage claim follows it to the customer). A cage an open order is short of goes on that order's books at the
  scan. A sorter pushes the cages as a porter pulls them, in a train of up to three a trip. A hub rosters three
  sorters a shift at the unit and four from the warehouse size: they push the cages as well as scan them.
- **The holding rows** at the west end, the hub's storage in place of racks: roll cages on the floor either side of
  each aisle, sixteen positions a row, where the cages wait for their orders. The forklifts' work at a hub is the
  vans: they take the cages from the rows to the loading doors and load them, nothing else (the cold room's goods
  apart). A forklift that has started loading a van keeps loading it until it is done or nothing more is ready for
  it, rather than one cage and away (at every site, not only the hub).
- The west end also keeps the chargers and the hazard cage; the cold room, the forklift parking row, the break area
  and the staff door stand at the east end.

What you see at work: the overhead line stands on legs across the floor (never in a forklift's or a walker's way), and
the loop sorter's tilt trays go round all the time the game runs. Every chute has a roll cage under it, an empty one
until something drops: then its parcels, sacks or cartons slide down the chute into the cage. Over each chute a
put-to-light display shows its number and a lamp: amber while the cage waits to be scanned, green once it is scanned
and waits for the sorter's train, red when it is damaged and bound for the repack bench. The empty cages stand nested in
a bay by the repack bench, the cardboard baler and the bins in the waste corner by the east wall, and the dispatch
office overlooks the loading doors. Forklifts throw a blue warning spot on the floor ahead of them (behind them when
they reverse), and a sorter's cage train follows the walkway round corners.

The sizes keep their meaning: the small unit opens with two loading doors and one inbound door, a warehouse with three
and two, a distribution centre with four and three (and **Expanded storage** adds holding rows); **Additional loading dock** builds another door on the yard,
**Additional inbound door** another conveyor door in the north wall, each up to what the size holds. Because the two
kinds of door are separate, the Contracts tab names the kind that gives when the doors are the limit: an inbound door
when the deliveries' doors are the tighter, a loading dock when the orders' are; and it weighs a hub's doors by the
hub's own measured door times (an order's load under the sort hall's forklift traffic, a delivery's drive round to its
door). Sites saved before the hub keep their classic building exactly as it was.

#### The sorting area and the conveyors

A parcel hub never puts a delivery straight on a shelf: it comes off the truck
at the inbound doors onto conveyors, is scanned, checked and labelled in a
sortation area, and only then is stowed. A new career's small unit and every
newly opened site come with a **sorting area** in the east hall (a career
started before 1.7 buys it as an upgrade, Warehouse, level 1, $14,000, at any
size): eight sort lanes either side of a spur off the cross aisle, the sort
benches along its north edge, and a **sorter** on every shift (Staff tab, up to
three a shift, $20 an hour).

It comes with an **inbound conveyor** at the dock nearest it (Dock 2 at the
small unit; two docks at a site with four doors or more), and the other docks
go over to **outbound** (a dock's panel can open one to both again). At a
conveyor door no forklift works: a boom reaches into the trailer, the dock
crew lifts each cage or pallet onto it (about 30 game seconds each with a dock
checker at the door, twice as long for the driver alone), and the roller line
carries it past a scan arch, up the dock lane to an overhead run above the
walkway, high over the cross aisle and down over the sort lane, where a chute
drops it into the free sort lane it was given. The truck is empty in minutes.
The line keeps a gap between loads, lines from two doors take turns where they
join, and with every sort lane full it backs up to the door and the truck
waits (booked to the **Sorting area full** delay). More conveyors can be fitted
from a dock's panel ($6,000 each, once its door is clear: no new trucks or
orders are sent there meanwhile) and taken out once their part of the line has
run empty; one door always stays for the forklifts.

In the sort lanes the sorter walks to each cage or pallet and scans it (about
40 game seconds for a rookie; skill, a Sharp eye and the automated sorter,
which doubles their pace, make it quicker), its records are corrected on the
spot, and a forklift puts it away between jobs, by demand class whatever the
storage strategy. With nobody at the benches on a shift the lanes are cleared
unscanned, and the Staff tab and Needs attention say so. A delivery a forklift
unloads at a door open to both goes into a sort lane too, or into the racks
when every lane is full. The workload estimate counts one forklift move for a
conveyed pallet (two for one a forklift unloads into a lane), and judges the
outbound doors on their own. The Stock tab counts pallets on the conveyor and
in the lanes as incoming; stock on hand still only rises when a pallet lands
in a rack.

#### Cross-docking and the hub's KPIs

A parcel hub does not stow what is leaving again the same day. When a sorter
has scanned a cage or pallet in the sort lanes and an open order is short of
that product, it is **cross-docked**: allocated to the order that must leave
soonest and picked straight from the sort lane to that order's staging lane,
one forklift trip instead of a put-away and a pick later. The Performance tab
counts the cross-docked loads and shows the KPIs a distribution centre is
run by: **dock-to-stock time** (from a delivery's arrival at the gate until
its last pallet is in the racks or on its way to an order, recent average),
**perfect orders** (today's shipments on time, in full and undamaged, as a
share of those finished) and **pallet moves per labour hour** (forklift
moves, cages conveyed and pallets sorted today, divided by the hours
everyone has worked on site).

#### The logistics steps

Shipment tracking on the Overview page follows each shipment through the steps
of the logistics flow, with the time it passed each one (point at a step for
what it means):

- **Inbound**: ordered (purchasing and sourcing), recorded (the purchase order,
  invoice and receipt), shipped (the supplier's notice; *booked in* when a
  logistics coordinator booked the delivery in from it), arrived at the gate,
  and received (unloaded, checked and on to storage).
- **Outbound**: ordered (the customer's order), processed (checked, given its
  door and its stock allocated), in stock (replenishment: every pallet of it
  on hand, or how many are short), picked, loaded (packed, staged and loaded),
  shipped (*tracked* when a logistics coordinator sent its documents and
  tracking to the customer) and delivered.

#### The breakroom and staff welfare

The crews wait and take their breaks in a corner by the staff door: a table
with benches, lockers and a coffee machine, eight seats. **Upgrades → Site →
Staff breakroom** builds a proper **Staff breakroom** once the site is a
warehouse ($5,000: a glazed room with a kitchen counter, a fridge and a vending
machine, twelve seats) and a **Welfare suite** at a distribution centre
($9,000: a sofa, a television, a water cooler and lockers for every crew,
sixteen seats). What that does is **staff welfare**, a score out of 100 at the
top of the Staff tab: the break area as built is neutral (60), the breakroom
adds 14 and the welfare suite 24, an operations manager in the office 6; a
day the car park ran out takes 3 off for each person who parked on the road
(up to 12), and more people on break than seats takes 10 off. Welfare sets the
pace of everyone's own work, drivers, dock checkers, gate clerks and sorters
alike: neutral at 60, up to 8% faster at 100 and 12% slower at the bottom.
The Staff tab's welfare line says what made the score.

#### Site safety

People on foot and forklifts share the floor and the yard. Walkers stop for a
forklift crossing their path, and one who stops in good time is safe; a
**near miss** is a close call: someone who has to pull up short with a
forklift at speed already upon them, or who is passed within arm's reach
while on the move (in from the car park, between posts, out to the car). A
busy site without barriers sees a few a day, mostly dock checkers crossing
the staging lanes, and more as the forklifts and the crews grow. Each is
counted in the Staff tab's safety line, and about one in twenty ends in an
**accident**: the person is struck, goes home and is off work until the same
time tomorrow (their shift runs one short), the company pays a $1,500 injury
claim and loses 2 reputation, and the notice names the forklift and the
upgrade that would have helped. The site's **safety score** starts at 80 and
loses 3 for each near miss today and 20 for each accident in the last three
days; it is shown in the Staff tab with what made it, and the Needs attention
list raises it from four near misses in a day or after an accident. Two
upgrades under **Upgrades → Site** move it: **Pedestrian barriers** ($4,500)
keep people and forklifts apart, so two in three close calls are nothing, and
**Safety training** ($3,000) makes a near miss less than half as likely to
end in an accident.

#### The staff car park

Everyone drives to work. A car stands in a bay of the staff car park while its
driver is on site (one each, and they go home together), so at a shift change
two crews' cars are there at once. The site starts with ten bays: a row in
front of the office block and a short one beside the gatehouse. Whoever finds
them all taken parks on the public road outside the gate and walks in through
it, a few minutes later to their post, and the Staff tab, the Needs attention
list and the day's welfare note it. **Upgrades → Site → Staff car park** adds
a second row facing the first (16 bays, $6,000) and, once the site is a
warehouse, the north car park between the office block and the dock lane (26
bays, $9,000).

#### The site office

Real parcel and warehouse operators (a Royal Mail mail centre, a DHL hub, an
Amazon fulfilment centre) run the floor from a site office: shift and
operations managers, finance, IT for the warehouse system and scanners, and
the people who look after the clients. In WareFlow the office block beside
the staff car park stands empty and grey until you rent it from
**Upgrades → Site → Site office**, a floor at a time: a corner of the ground
floor with 2 desks at any size ($8,000), the whole ground floor with 4 desks
once the site is a warehouse ($14,000), and both floors with 7 desks at a
distribution centre ($22,000). **Staff → Site office** then fills the desks,
within what each role takes:

| Role | Most | What they do for the business |
| --- | --- | --- |
| Operations manager | 1 | The yard autopilot sends trucks to a free dock in 40% of the time, and the floor staff learn 25% faster under supervision |
| Logistics coordinator | 2 | Books deliveries in from their suppliers' shipping notices (they check in 30% quicker and go to a free door the moment they are in), plans orders before picking (stock nearest their door, picks by deadline, as the operations software does; the pick face replenished twice as often), and sends every order off with tracking the customer pays 3% more for (up to 8%) |
| Accountant | 2 | Disputes 22% of every late penalty, damage claim and detention invoice (up to 45% with two experts) and negotiates the facility, equipment and energy costs down 8% (up to 18%) |
| IT technician | 2 | Inventory mismatches 45% rarer, the forklifts' scan and paperwork steps 25% quicker, and one stock record put right from the system every 10 minutes, with no recount |
| Account manager | 2 | Contract offers come 25% sooner, and an unhappy client allows 2 more shipments after its warning before it leaves |

Office staff work the day shift at their own desks in the office block (they
walk from the car park to its door and are paid $30–$34 an hour while on site,
rookie rates), and their effect holds all day while they are on the roster.
The block's ground floor is laid out like a distribution centre's site
office: a reception by the door with a counter, visitor chairs and a live
dashboard on the wall, a corridor up the middle with open-plan desk pods
either side, the operations manager's glass office in the corner with its
window on the yard, the IT room with its server racks, a meeting room with a
whiteboard and a kitchenette. Each role has its room: the manager takes the
corner office and IT technicians the IT room once the office has grown to
them (both floors), everyone else a pod desk, and people walk in through the
door and along the corridor to their desk and leave the same way at 14:00.
Zoom in, or click someone at a desk, and the block opens up like the
warehouse. Their effect grows with their skill level and
their trait: a skilled office worker's work goes 30% further than a rookie's,
an expert's 60%, and an **Organiser** (an office trait) a fifth more again.
The Staff tab lists each role's people under it with their training. The
Performance tab's **Site office** section shows what they did today: the
penalties disputed, the running costs saved, the records fixed, the deliveries
booked in and what customers paid for tracking. Someone let go from the office
stays on the books for a day like anyone else.

### Yard tractor

The **Yard tractor** upgrade (level 2) adds YT-1, a terminal tractor parked in
a painted bay east of the docks. When a truck heads for a dock, the tractor
drives to the gap beside that door and waits there; while it stands there the
truck reverses onto the dock 60% faster. It gives way to trucks; if it is
holding one up it gets out of the way by the shortest route that clears
everything the truck will sweep (carrying on, or going back the way it came),
and trucks stop short of it, trailer swing included. It waits by the docks
between jobs and returns to its bay when the yard is quiet. Select it to see how many trucks it has guided
in today and the docking time saved; with YT-1 selected, right-click a dock to
send it there.

### Storage strategy (slotting)

The **Storage** section of the Overview tab sets where put-aways go:

- **Nearest**: the nearest free rack slot (the default behaviour of a simple
  warehouse).
- **By demand**: every outbound pick counts towards its product's demand, a
  running average over the last few game hours. Products are ranked into
  classes A (fast movers that make up half of all picks), B and C. Fast movers
  are stored in the slots nearest the docks and lowest in the racks, slow
  movers deeper in. When the floor is quiet, idle forklifts re-slot one
  misplaced pallet at a time (a fast mover stuck at the back is brought
  forward; a slow mover hogging prime space is moved back).
- **Grouped**: next to pallets of the same product.

A map of the racks shows every slot coloured by the class of what is in it,
with the travel per pallet move today underneath.

## Controls

| Mouse | |
| --- | --- |
| Left click | Select a truck, forklift, member of staff, the yard tractor, pallet, dock, rack slot, staging bay, charger, the gate or the warehouse |
| Right click | Orders for the selected unit at the target (or the target's own actions) |
| Drag | Pan |
| Middle drag | Rotate (snaps to 90°) |
| Wheel | Zoom towards the pointer |
| Double click | Focus the camera on an object |

| Touch | |
| --- | --- |
| Tap | Select |
| One-finger drag | Pan |
| Pinch | Zoom around the fingers |
| Two-finger twist | Rotate (snaps to 90° when you let go) |
| Two-finger drag | Pan |
| Long press (½ s) | Orders menu at that point (like a right-click) |

Right-click orders: with a **truck** selected, right-click a dock to assign it,
a staging bay to park, the gate to depart. With a **forklift** selected,
right-click a pallet to pick it up, an empty rack slot to store it, a dock to
deliver it, a charger to charge, or the floor to drive there. A forklift you
send to pick a pallet up waits a few minutes for your next order, then stores
the pallet itself and tells you where. A forklift sent somewhere waits on the
cross aisle at the clear spot nearest it (out of the dock lanes and aisles,
which other forklifts need) and holds position until you choose **Resume
automatic work** (a second forklift sent to the same place waits at the next
clear spot). It gives way to traffic, pulling forward to let it by, but not
far: when it has nowhere to pull forward to within about a lane of where you
sent it, it gives the spot up and goes back to automatic work, and tells you.
Beside the docks and aisles in use, where most traffic passes, that can happen
within minutes. It leaves to charge when its battery runs low, so a forklift
already low on battery is not sent while a charger is free. With the yard
tractor **YT-1** selected, right-click a dock to send it there.

| Keyboard | |
| --- | --- |
| `Space` | Pause / resume |
| `1` `2` `3` `4` | Speed: key 1 is 1×, 2 is 2×, 3 is 4×, 4 is 8× (4× and 8× run at 2× while a decision waits, so there is time to read it) |
| `F` | Focus selected (press twice to follow) |
| `Esc` | Close menu, stop following, deselect, close the open page |
| `V` | Close the open page, or open the last one again |
| `Tab` / `Shift+Tab` | Cycle through trucks and forklifts |
| `N` / `Shift+N` | Go to the next (or previous) thing that needs attention |
| `[` / `]` | Previous / next open site |
| `G` | Goals |
| `W A S D` / arrows | Pan |
| `Q` `E` | Rotate 90° |
| `+` `-` | Zoom |
| `R` | Reset camera |
| `O` | Whole-site view |
| `C` | Roof: auto / open / closed |
| `L` | Labels: smart / all / off |
| `/` | Search |
| `H` | Controls help |
| `` ` `` | Debug tools (dev builds, or Settings → Developer tools in a build started with them; see Debug tools) |

On other keyboard layouts, pan and rotate go by where the keys sit, so on a
French AZERTY keyboard they are `Z Q S D` and `A` `E`; the Controls help and
the camera tooltips show the letters of your layout in the Windows app and
Chromium browsers, and elsewhere say that the US letters stand for key
positions. A layout that puts a lettered shortcut on one of those keys, such
as Dvorak (`O`) or Colemak (`R` and `F`), keeps pan and rotate on the letters
`W A S D` and `Q` `E` instead (in Firefox and Safari, from the first time you
press that shortcut). The top-row keys 1 to 4 set the speed without Shift
whatever they type (`&` `é` `"` `'` on French, `+` on the Czech 1), `[` and
`]` work when typed with AltGr, and the other letter keys follow the character
you type.

In the Windows app, `F11` (or `Alt+Enter`) toggles fullscreen and `Ctrl +` /
`Ctrl −` / `Ctrl 0` set the interface size.

The lettered shortcuts (`F`, `N`, `G`, `V`, `R`, `O`, `C`, `L`, `/`, `H`) can
be moved to other keys under **Settings → Controls**: click a key and press
the one you want (Space, the speed keys, pan and rotate, zoom and the site
keys stay where they are). The Controls help shows the keys as you have them.
**Settings → Display → Vest colours** swaps the hi-vis vests for a set told
apart by brightness as well as hue (orange, white, blue and dark grey) for
colour-blind players, and the Staff tab shows a role icon beside every name
either way.

### Display and performance

Settings → Display sets **Graphics**: High draws the world at the display's
full sharpness (up to 2× on high-DPI screens) with soft shadows and the
concrete and grass texture on the ground, Balanced at up to 1.25× with lighter
shadows and simpler texture filtering, and Low a little under 1× with no
shadows and a plain ground, for integrated graphics, older laptops and PCs that
draw in software. Soft contact shadows where walls, racks, containers and
pallets meet the ground show at every setting, so the world stays grounded on
Low too. The panels and labels are HTML, so they stay sharp at every setting.
**Day and night** (on by default) lights the world by the site clock: a pink
sunrise, bright middays, golden evenings with long shadows, and after dark the
yard lamps, dock floodlights, lit office windows and headlights come on and the
warehouse glows from inside when the roof is cut away. Night is kept light
enough to play; turn the switch off for constant daylight. **Frame rate limit** caps drawing at 60 or 30
frames a second to save power, and **Show FPS** puts a frame counter at the
bottom of the screen. If the game runs below 24 frames a second for a while,
it suggests a lower setting once. A frame cap does not slow the game clock.

**Upscaling** brings in the two graphics-card makers' own spatial upscalers,
AMD FidelityFX Super Resolution 1 and NVIDIA Image Scaling, written as WebGL
shaders (`src/game/render/upscale`, see [docs/gpu-upscaling.md](docs/gpu-upscaling.md)).
With a **Render scale** under 100% the world is drawn at that share of the
display's resolution and scaled up sharply to the display's full size, so an
integrated GPU or an older card gets many more frames a second without the
soft look of a plain lower resolution; at 100% the chosen upscaler only
sharpens. Both work on any graphics card: **Auto** picks NVIDIA's on an NVIDIA
card and AMD's on everything else, and Settings → Display names the card it
found. **Sharpness** sets how hard either one sharpens (50% is where the
vendors tune). The FPS counter names what is in use, such as "NIS 67%". A PC
drawing in software keeps plain drawing. DLSS, Reflex, ray tracing and the
frame-generating FSR 2 and 3 need a native DirectX or Vulkan game and are out
of reach from Electron's WebGL and WebGPU.

## Sound

Every sound comes from published, freely licensed sound files. The click and
the warning tone are Kenney's Interface Sounds; everything else is a recording.
One-shots: a struck bell for good news and successes (re-pitched into a
two-note chime and a three-note rise), a cash register, a pallet set down in
Adafruit's warehouse and a truck's reversing alarm. Three loops follow the view: a diesel truck idling
(BigSoundBank's "Truck engine" by Joseph Sardin), an electric whirr for the
forklifts (factory fans recorded by IanStarGem, raised in pitch), and the yard
in the background (an outdoor recording by Apostolinkyyti over an air
conditioner's rumble by LudwigMueller). Those loops are the bed; the nearest
few trucks and forklifts are heard on their own as well, each panned to where
it is across the screen and pitched by its speed (a low idle at a door, a
rising note as a truck pulls away), and a placed sound such as the reversing
beeper comes from where it happens. Five more recordings play on live events
alone: a dock's roll-up door starting to move, a forklift's hydraulics as its
mast rises, a sorter's scanner and label printer, a pallet landing on a rack's
wire deck, and a forklift's motor failing (Adafruit's warehouse and shipping
recordings, a Kenney blip, and m1a2t3z4's "Car breaks down" via AltSFX, all
CC0). Settings → Sound lists who recorded
what, and `public/audio/CREDITS.md` gives each file's sources, edits and
licence: all are CC0 except the reversing beeper and the yard ambience, which
are CC BY-SA 4.0 because their source files come from the CC-Sounds pack.

`scripts/build-audio.py` (`npm run audio`) makes the samples: it fetches the
original files from their public Git repositories at pinned commits (only the
files it uses, cached in `.cache/audio-sources`), trims and filters them, cuts
the loops where each recording best matches itself and cross-fades the seam,
resamples them by a fraction of a percent to their exact lengths
(`LOOP_SECONDS` in `src/game/audio/samples.ts`), levels everything to fixed
loudness targets and encodes 96 kbit/s mono MP3s. It also writes the credits
(`CREDITS.md` and `src/game/audio/credits.ts`). If a file can't be loaded, a
WebAudio synth stands in for one-shots, so the game never depends on them.
Settings has Sound, Volume and Ambience (the background loops) switches.

## Acceptance scenario

A new game starts in exactly the scenario from the brief: $25,000 cash; Dock 1
occupied by TRK-2206 (FL-02 loading its last pallet), Docks 2 and 3 free, FL-01
idle, and TRK-2481 arriving with 8 pallets. Select TRK-2481, press
**Assign Dock 2** (or right-click Dock 2), and watch it drive and reverse onto
the dock, FL-01 unload and store each pallet (stock rises per pallet), progress
reach 100%, the shipment turn *Delivered*, revenue land, the truck leave and
Dock 2 free up. `npm run sim:test` runs the same sequence headlessly and checks
every step.

## Architecture

```
src/
  types/game.ts            Strongly typed, JSON-serialisable GameState and entities
  data/                    Products, carriers, people, destinations
  game/
    config/                Balance, vehicle specs, levels, upgrades, sites, staff, the site office, career goals
    layout/                Site plan, dock/rack/slot geometry (with handling cost), truck routes
    pathfinding/           Forklift lane graph + A*
    entities/              Factories and id helpers
    simulation/            Simulation loop, site Network, commands (all player actions), helpers
    systems/               Contract, Schedule, Weather, Event, Truck, Yard, Dock, Delay, Slotting, Task,
                           Forklift, Staff, Office, Inventory, Shipment, Economy, Metrics, Progression
    save/                  Versioned localStorage saves in three slots, with migrations, export and import
    desktop.ts             Bridge to the Windows app (fullscreen, interface size, quit, updates)
    version.ts             The build's version (from package.json, via Vite)
    audio/                 Audio service (samples with synth fallback, positional one-shots, loops), credits
    render/                Three.js world: camera rig, layers (incl. people), models, labels, picking
    ui-model/              Pure view-models that turn state into HUD data
  stores/                  Zustand: game store (site network + version) and UI store
  hooks/                   useSim / useNetwork selector hooks, keyboard, autosave, HUD layout, game flow
  components/
    game/                  Mounts the world renderer
    ui/                    Top bar (site menu), settings, primitives, generated icon set
    hud/                   Right panel + its pages and detail panels (Overview with the fleet lists,
                           tracking, target and goals; Staff...), context menu, toasts, tutorial,
                           events, title, debug panel
public/audio/              Sound samples and their CREDITS.md (built from recordings, see Sound)
desktop/                   Electron shell for the Windows app (main process, updates, preload bridge, icons)
scripts/                   Headless acceptance, soak and career runs, test runner, audio build,
                           desktop smoke and update tests
tests/                     Unit tests per system (contracts, docks, dispatch, delays, trucks,
                           forklifts, inventory, shipments, economy, events, pathfinding, staff,
                           staff skills, yard tractor, slotting, network, saves, day report,
                           goals, rendering helpers)
```

- **Simulation** (`game/simulation/Simulation.ts`) runs fixed 1/30 s ticks,
  scaled by the game speed and clamped per frame, so 1× to 8× give the same
  results and pause truly freezes everything. Systems run in a fixed order:
  contracts → schedule + weather + events → trucks + yard tractor → docks → delays →
  slotting, forklift tasks + forklifts → staff → inventory → shipments →
  economy → metrics + progression.
- **Weather** (`systems/weatherSystem.ts`, `config/weather.ts`) plans each
  site's day of spells from the career's seed, the site and the day with a
  generator of its own, so it leaves the main random stream alone. Its
  multipliers reach the systems through the simulation context (`mods`), and
  the renderer eases the sky, fog, rain, snow and the wet ground towards it
  (`render/daylight.ts weatherLight`, `render/layers/weather.ts`).
- **Contracts** (`systems/contractSystem.ts`, `config/contracts.ts`) hold each
  client's terms; the schedule books every client's deliveries and orders at
  its daily rates, busier in the rush hours. The workload estimate behind the
  Contracts tab is calibrated against saturated runs of the simulation.
- **Network** (`game/simulation/Network.ts`) holds one Simulation per open
  site and ticks them all in lockstep. Before each site ticks it gets the shared
  cash and reputation and afterwards they are read back; all sites share one
  progress record. Once a second it checks the career goals
  (`config/goals.ts`) against every site and pays any newly met one into the
  shared cash, announces a new network level and watches the credit line. Only
  the site on screen sends sounds and toasts to the UI; the other sites'
  serious alerts, contract notices and new decisions are forwarded with the
  site's name, and their open decisions keep their timers until they are on
  screen.
- **State** is one plain object per site mutated in place by the systems. React
  never owns it: the game store only bumps a version a few times per second (and
  after every command), and components read derived values through
  `useSim(selector)`, which re-renders only when the selected value changes.
- **Player actions** go through `commands.ts`, which validates them against the
  live state and returns a readable result shown next to the cursor.
- **Trucks** follow waypoint routes (road → gate → staging → dock → exit) with a
  kinematic tractor/trailer chain, reverse into docks along a Bézier path, keep
  their distance in traffic, queue single-file at the gate and break genuine
  deadlocks by letting one vehicle pass. The yard tractor is a two-axle chain
  driven the same way; it yields to trucks (gap acceptance over the area a
  truck will sweep, including trailer off-tracking), and when it holds one up
  it replays the truck's own motion to find the shortest way clear. Trucks
  check their whole body against it, so a swinging trailer stops short.
- **Forklifts** get tasks from a priority queue (nearest suitable forklift,
  battery- and deadline-aware), compile them into drive/turn/lift/pick/drop
  steps over the lane graph and lock narrow zones (dock lanes, rack aisles) so
  they never meet head-on. Work is spread over the dock doors (a lane with
  forklifts already in it ranks lower) and a docked truck's jobs gain
  priority as it waits, so extra forklifts add throughput instead of
  queueing in one lane. Only crewed forklifts take work. A forklift low on
  battery goes to charge before taking new work and stays plugged in until
  it is charged.
- **Staff** walk along fixed walkways between the personnel door, the break
  area, the dock doors and the gate, hand forklifts over at shift changes and
  are paid by the hour while on site. Their trait and skill level set how fast
  the forklift they drive goes and handles pallets, how quickly pallets move
  at the door they check and how long the gate's check-in takes.
- **Inventory** is derived from where pallets physically are, so every number in
  the HUD changes exactly when a pallet moves.
- **Rendering** uses vanilla Three.js with an orthographic isometric camera,
  merged vertex-coloured geometry, instanced pallets and people, interpolated
  vehicle motion, a roof cutaway and DOM labels. Scenery around the site
  (river quay, container harbour, trailer park) changes with the site. Light
  follows the hour (`render/daylight.ts`, keyframes for sun or moon, sky and
  fog); what lights up after dark (`render/nightLights.ts`) costs no real
  lights: lamp pools and headlight beams are additive decals skipped by day,
  windows glow through an emissive material, and the lit materials carry a
  small shader patch that brightens whatever stands inside the warehouse.
  Ground textures are generated at start-up and mapped by world position;
  contact shadows (`render/contactShadows.ts`) are baked into one transparent
  mesh per layer.
- **Models** are built from primitives at start-up (`render/geo.ts`
  `GeoBuilder`), nothing is loaded from disk. Trucks (`render/models/vehicles.ts`)
  are cab-overs with a raked windscreen, marker lights, doors with their
  windows, outlines, handles and steps, mirrors, a grille with slats and the
  carrier's badge, number plates, head, fog and indicator lights, wheels with
  rims and hub caps, mudguards and flaps; the box or trailer has a rub rail
  with amber markers, roof rails, rear doors with hinges and locking bars, and
  underrun bars between the axles; artics add a roof fairing, sun visor and
  side deflectors. The forklift has a mast with its lift cylinder, chains and
  inner rails, a load backrest on the carriage, a dash, side steps, fenders,
  hub caps, a tow pin and a fire extinguisher. People (`render/layers/people.ts`)
  are instanced: legs and arms swing from the hips and shoulders as they walk
  and the body bobs a step at a time, a checker or sorter at work holds the hand
  scanner up, a forklift driver sits with thighs forward and both hands on the
  wheel, and everyone has eyes and a hard hat with a peak. Staff cars are
  hatchbacks with a cabin, raked glass, pillars, door seams, mirrors, bumpers,
  plates and hub caps. The office block's windows have frames, mullions and
  sills, a band runs round it between the floors and the entrance has a canopy
  on posts, a lamp and the company's flag; the warehouse has downpipes, roof
  vents, a roof hatch and a ladder; trees are lobed broadleaves and conifers.
  Cargo (`render/models/cargo.ts`) is a Euro-style pallet (bottom boards,
  blocks, stringers and five deck boards) carrying a load per product style,
  drawn near-white so the instanced pallet layer tints it with the product's
  colour: cartons with tape and barcode labels, ribbed plastic crates with
  handle slots and rims, stretch-wrapped water with bottle caps, corner
  boards and straps, drums with chimes, hoops, bungs and a hazard label,
  insulated frozen-food boxes with lids and snowflakes, cartons of helmets
  with two hard hats on top; mail sacks and parcels in roll cages with tags,
  address labels and fragile tape. The pieces on the conveyors are tied sacks
  and taped, labelled parcels and cartons, and the empty pallet stacks and
  bench cartons around the site come from the same builders.
  Every detail stands off the surface it sits on, because two faces in one
  plane flicker (`tests/coplanar.test.ts` fails on any new overlap).

### Stack notes

React 19 + TypeScript + Vite + Three.js + Zustand, styled with CSS modules and
design tokens. Two deliberate differences from the suggested stack:

- The world is rendered with **vanilla Three.js** behind a small imperative
  renderer instead of React Three Fiber. The scene is driven by the fixed-step
  simulation at 60 fps; keeping it outside React avoids reconciling dozens of
  moving objects every frame and gives direct control over instancing, picking
  and interpolation.
- Icons are a **generated subset of Lucide** (`components/ui/icons.tsx`, ISC
  license) rather than the `lucide-react` package, so only the icons used ship.

The Barlow fonts ship with the build (`@fontsource`, SIL Open Font License)
instead of loading from Google Fonts, and the Windows app wraps the build in
Electron (see Windows desktop app). The build writes the copyright and licence
texts of everything it bundles, the icons and fonts included, to
`dist/THIRD-PARTY-NOTICES.md`, which ships inside the desktop app.

## Debug tools

In development builds press `` ` `` for the debug panel: spawn inbound/outbound
trucks, spawn a shipment, add $10,000, set the game speed, complete the current
task, refill batteries, clear the truck queue, level up and conjure a contract
offer. A shipped build hides it, and Settings → Developer tools with it, unless
asked for: add `?devtools` to the browser build's address (for example
`…/index.html?devtools`) or start the desktop app with `--dev-tools`
(`WareFlow.exe --dev-tools`); then Settings → Advanced → Developer tools turns
the panel on. A career any of its commands changed is marked for good
(`progress.devToolsUsed` in the save), and its saved game on the title screen
says **Developer tools used**, so achievements or leaderboards can leave it
out. In dev builds the console also exposes
`__wf.game.getState()` (the site network, the active site's `commands`,
`switchSite` and `openSite`) for scripted testing.

## Saves

Saves are `{ version, savedAt, state, others, settings, selectedSite }` under
`wareflow.save` (slot 1, where a save from before slots stays) and
`wareflow.save.2` / `.3`: `state` is the site on screen and `others` every other open
site (version 8: the site office, its desks and the day's office figures, the
sorting area's sorters and sorted pallets, and each person's car park bay;
version 7 added each member of
staff's trait and experience; version 6 client contracts and offers, and the
time each shipment lost to each cause).
Older versions are migrated step by step and missing fields are filled from a
fresh state (a save from before contracts gets its site's opening clients, one
from before staffing gets the current shift's crew put on duty, and one from
before skills gives everyone the trait their staff number brings and no
experience yet). A save that can't be read keeps its slot until you delete it, and is
copied to its slot's backup key (`wareflow.save.backup`, `wareflow.save.2.backup`
…) when you try to load it. Loading a save brings back its settings except the
display ones (graphics, day and night, frame cap, FPS, pause in background, update settings,
UI size), which belong to the computer, and the personal ones (sound, volume, ambience,
reduced motion, edge scrolling), which stay with whoever plays here. An exported file is the save exactly as stored;
importing checks that this version can load it (and refuses one from a newer
version) before it takes a slot. If storage is unavailable the game simply runs without saving.
In a browser, the tab that started or loaded a career last owns its slot
(`wareflow.save.owner`, `wareflow.save.2.owner` …): a tab left open on the same
career stops saving, pauses and says so, instead of writing its older game over
the newer one; **Main menu** and Continue there take the career back. A career
being played in another tab reads **Open in another tab** in Saved games (the
playing tab holds a Web Lock on its slot, which the browser lets go of when the
tab closes), and replacing or deleting it there asks once more.
The Windows app keeps its own save in `%APPDATA%\WareFlow` (see Windows
desktop app).
