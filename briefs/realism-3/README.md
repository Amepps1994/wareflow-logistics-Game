# Realism round 3: the site's working life (10 November 2026)

Andrew asked for the game to be as real as possible. This thread owns the world side of that (models, people and
vehicle animation, sound and ambience, yard and warehouse detail, how real operations look on screen); rendering,
lighting, gameplay and new game elements are sibling threads. Branch `claude/project-thread-v04u75` off main
`bb5b5c8` (2.3.0). Nothing in the simulation changed: everything here is drawn or heard from the state the simulation
already keeps, so saves, tests and the peaks gates are untouched (the only Sim files touched are the sound file list and
its credits).

## 1. Research: what real sites look and sound like, and what other sims do

**Loading bays (UK).** HSE's loading-bay guidance asks for safeguards against a driver pulling away early (traffic
lights, vehicle or trailer restraints), a safe place for drivers to wait who are not involved in the loading (not in
their cab), and nobody in the loading area who is not needed ([HSE: loading and unloading](https://www.hse.gov.uk/workplacetransport/loading.htm)).
Terminal instructions put it in order: reverse onto the dock, set the parking brake, chock the wheels; the chock goes in
before the dock door opens and comes out after it closes, and many sites interlock the door with it
([PostNord terminal instruction](https://postnord.se/siteassets/pdf/instruktioner/engelska.pdf),
[wheel-chock patent US8869948](https://patents.google.com/patent/US8869948)). Painted driver safety zones by the doors and
signs at the apron are the common way it is shown.

**Warning lights and sounds.** UK sites have moved from tonal "beep-beep" reversing alarms to broadband ("white noise")
alarms, which are heard where the vehicle is rather than across the site, at moderate levels indoors; they are layered
with lights: the blue spot projected ahead of or behind a forklift and the red "zone" lines either side of it
([Brigade: broadband alarms](https://brigade-electronics.com/warning-systems/reversing-and-warning-alarms/high-voltage-white-sound-reversing-alarms/),
[Racklify: backup alarms](https://racklify.com/encyclopedia/when-should-warehouses-use-forklift-backup-alarms-risk-assessment-and-deployment-guidance/),
[WorkSafeNB](https://worksafenb.ca/about-us/news-and-events/campaigns-and-initiatives/broadband-back-up-alarms-new-technology-offers-an-alternative-to-traditional-tonal-alarms),
[TVH on blue spots](https://www.forkliftaction.com/news/newsdisplay.aspx?nwid=16902)). Lorries signal and brake like any
road vehicle in the yard: brake lights as they slow, indicators before every turn and as they pull out, hazards while
backing onto a bay, the hiss of the air brakes as they stop and of the parking brake as they park.

**Parcel hubs.** Unloading onto telescopic conveyors, singulation, a loop sorter, gravity chutes into cages
([Standridge, Transfer hubs](https://eng.libretexts.org/Bookshelves/Industrial_and_Systems_Engineering/Beyond_Lean_-_Simulation_in_Practice_(Standridge)/16%3A_Transfer_Hubs_1/16.01%3A_Section_1-)).
The game's hub already shows all of this (hub-realism and models passes), so this round spends nothing there.

**Other sims.** Transport Fever 2 is praised for vehicles with working parts (doors, flaps, lights) and wildlife
animated about the map, and criticised where the surroundings lag behind the vehicles
([Transport Fever 2](https://www.transportfever2.com/)); Docked is praised for machinery that feels physically present.
The lesson: small, constant signs of life (people doing the real routine, lights that mean something, animals, sound
that matches the picture) sell a scene more than more polygons, and the surroundings must keep up with the vehicles.

## 2. What changed

### Trucks drive like real ones (`Game/WorldVehicleSignals.cs`, `WorldVehicles.cs`)
- **Brake lights** come on as a truck slows, while it stands in traffic or at the barrier, and go out once it parks.
- **Indicators** blink on the side of each turn a few metres before it (read from the truck's own route), and as it
  pulls away from a stand towards its first turn; **hazard lights** blink while it reverses onto a door.
- **The body on its springs**: the shells (cab and box, the trailer) ride on a sprung transform over the wheels, so a
  truck dips its nose under braking, squats as it pulls away, leans out of a turn and settles with a small bounce when
  it stops; the trailer leans a little after the cab. In sim time (a pause holds it); Reduced motion keeps them level.
- The lamps are small self-lit pieces over the lenses the models already have, one renderer each, shown only while lit.

### Drivers on foot and wheel chocks (`Game/WorldDrivers.cs`, `WorldOffice.cs` apron paint)
- Once a truck is on a door, its driver climbs down from the cab (left-hand drive, right-hand traffic, as the game's
  yard runs), walks back along the trailer, takes the door's wheel chock off its stand, chocks the leading rear wheel,
  and waits in the **painted drivers' zone** between the doors. When the last pallet is on its way they walk back, take
  the chock out, hang it on its stand and climb in.
- Every door now has its green DRIVERS zone and a chock stand with the chock hung on it; the yellow guide line starts
  past the zone. Drivers wear a yellow hi-vis vest and no hard hat; they read their delivery note and look about while
  they wait.
- All from the truck's own state (when it docked, pallets left), so a loaded game shows the same scene.

### The site's life (`Game/WorldLife.cs`)
- **Pigeons** sit unevenly along the boundary fence's top rail, drop into the grass outside it to feed (pecking), and
  now and then wheel round over the yard together and settle again; anything moving near them puts them up early.
- **Gulls** soar in wide, slow circles high over the site, gliding with a few beats now and then.
- Birds keep the daylight hours, fly less in rain and hold still while the game is paused.
- **A security officer** stands by the gatehouse, turns to each truck that pulls up at the barrier and checks it in on a
  tablet.

### Forklifts and people (`WorldVehicleSignals.cs`, `WorldPeople.cs`)
- **Red zone lights**: two red lines on the floor either side of every working forklift, beside its blue spot.
- People on the floor **turn their heads** to a forklift driving within six metres in front of or beside them.

### Signs (`Game/WorldYardSigns.cs`)
- A 10 MPH speed-limit roundel inside the gate facing the trucks coming in, a blue "HI-VIS must be worn beyond this
  point" sign by the gatehouse footpath, and at the end of the dock apron the drivers' rules (chock your wheels, keys to
  Goods In, wait in the green zone).

### Sound (`Game/GameAudioLife.cs`, `Game/LifeSynth.cs`, `scripts/build-audio-life.py`)
- **Day and night**: birdsong by day (a dawn chorus early, hushed by rain, muffled inside); at night a quieter bed of
  its own, the day's yard ambience turned down under it.
- **Inside**: the hall's room tone (air handling, far knocks of work) as the view goes in under the roof.
- **Reversing alarms for as long as a vehicle reverses**, from where it is: broadband on forklifts and about six lorries
  in ten, the recorded tonal beeper on the rest; the nearest three at once. They replace the old three beeps.
- **Moments**: air brakes as a truck stops, the parking brake as it parks, the driver's cab door, the chock against the
  tyre, the dock leveller's pump and clank, and a forklift's horn when someone walks into its way.
- Recordings (all CC0 at source, cut by CC-Sounds, CC BY-SA 4.0 as cut, credited in `Resources/Audio/CREDITS.md` and
  the in-game credits): birdsong (Modding, Freesound #574108), a cloudy night (beambot, #259987), a car door slowed to a
  cab door (monotraum, #208695). The alarms, air brakes, horn, leveller, chock and room tone are made by the game
  (`LifeSynth`), nothing of anyone else's in them. `listen/` has each made sound as a WAV.

## 3. Pictures

Each is a pair: the released 2.3.0 on the left, this pass on the right, the same game at the same moment (a new
career's classic building or parcel hub, day 1), the same camera, the HUD left out (HudShot, High preset).

| Picture | What it shows |
| --- | --- |
| `01-drivers-zone.jpg` | A lorry on door 1: its driver waiting in the green DRIVERS zone, the chock at its rear wheel. |
| `02-truck-at-door.jpg` | The same lorry from the yard side, the zones between the doors. |
| `03-gate-signs.jpg` | Inside the gate: the 10 MPH roundel and the hi-vis sign by the gatehouse footpath. |
| `04-apron-sign.jpg` | The drivers' rules at the end of the dock apron. |
| `05-pigeons.jpg` | Pigeons along the boundary fence. |
| `06-chock-stand.jpg` | A free door's zone and its chock hung on the stand. |
| `07-forklift-red-zone.jpg` | A forklift at work with its red zone lines (and the blue spot it already had). |
| `08-hub-north-door.jpg` | The parcel hub's inbound door with its zone and stand. |
| `09-hub-north-apron.jpg` | The hub's north apron from further out. |

Moving things (brake lights, indicators, hazards, the body's pitch and roll, the drivers' walk, birds in flight) and the
sounds are best seen and heard in the game; `listen/` has the made sounds.

## Frame rate

The player bench (`-wareflowBench`, 1920 × 1080, parcel hub, the four bench views, 10 s a preset) on the released
2.3.0 player and this pass's player, run one after the other for each case so both meet the same conditions; other
threads' Unity editors and test hosts were running on the PC, so compare the columns with each other.

| Preset | Intel 15:00 | Intel 22:00 | RTX 15:00 | RTX 22:00 |
| --- | --- | --- | --- | --- |
| Ultra | 49.8 → 49.6 | 43.3 → 43.6 | 293 → 349 | 314 → 319 |
| High | 71.5 → 72.1 | 66.4 → 66.3 | 407 → 422 | 361 → 358 |
| Balanced | 95.6 → 94.6 | 88.3 → 86.9 | 457 → 481 | 473 → 457 |
| Low | 165.8 → 167.2 | 161.2 → 160.3 | 499 → 491 | 494 → 486 |

All within the bench's run-to-run noise (the RTX runs are bound by the processor and swing several per cent either
way). Per frame at Ultra: about 40 more draw calls (1,280 → 1,326 by day), about 4,000 more triangles, and 39 to 46 more
renderers (drivers, chocks, stands, birds, signal lamps, most of them hidden while unlit). A trim after the bench takes
the per-frame strings and lookups out of the birds' and drivers' updates.

## 4. Checks

- Simulation tests: 1,154 passed, 0 failed, 25 skipped of 1,179 (main's 1,153 and a new one: the life loops' lengths
  match their build script and every life file is credited). Nothing in the simulation's ticks changed.
- Acceptance 19/19; the peaks suite's gates pass against `tests/fixtures/peaks/baseline-hub.json`.
- The players built from clean commits; all 8 bench runs exited 0 with no errors logged, at every preset (so the signal
  lamps, drivers, birds, signs and sounds build and run in the player at Ultra to Low).
- HudShot runs (classic building and parcel hub, several hours of day 1) logged no exceptions from the game (the one
  logged is Unity's own search index in a copied Library).

## 5. Left for later

- Drivers in the cabs while trucks drive: the cab glass is drawn opaque, so a driver inside would not show; it needs
  see-through glass (the rendering thread's material).
- The air lines ("suzies") between an artic's cab and trailer, landing legs wound down on parked trailers, and a yard
  tractor that hitches trailers: the last needs a simulation decision.
- Truck engines switched off at the doors: the soundscape still idles a docked truck's engine quietly (refrigeration
  units and idling); switching it off is a one-line change in `Sim/Audio/Soundscape.cs` worth deciding with the
  gameplay thread.
