# World round 5: people with life in them, a working hall, cars that come and go, the site's sounds (10 November 2026)

Andrew asked for the game to be as real as possible, after 2.5.0, by all means. Round 5 has four threads; this one owns
the world itself: models, people, vehicles, animation and sound. Graphics and rendering, operations and business, and
new features are the other three. Branch `claude/project-thread-14kqku` off main `6a746dc` (2.5.0). Nothing in the
simulation changed: everything here is drawn or heard from the state the simulation already keeps (the only Sim files
touched are the sound file list, its credits and one test), so saves, the acceptance run and the peaks gates are
untouched.

## 1. Research: what still looked, moved or sounded unreal in 2.5.0

Pictures of 2.5.0 in the editor (the classic building and the parcel hub, day 1, inside and out) and a read of the
world code showed:

- **People stood like statues.** Anyone standing (a checker between pallets, a driver in the drivers' zone, someone at
  a bus stop, the gate officer) held one pose for minutes; a walker snapped from mid-stride to standing; people at the
  break table and at desks never moved.
- **Operators teleported.** A forklift operator appeared in the seat from beside the forklift, and one climbing off
  stood *inside* the forklift's body for the 1.6 s the simulation gives it (the simulation puts them at the forklift's
  centre while they alight). A reversing operator kept looking straight ahead.
- **The classic hall was bare.** Its walls carried only their kick wall and lamps: no controls at the dock doors, no
  fire points, no fire exits (a 48 by 32 m hall with one staff door), no signs, nothing on the floor by the walls.
- **The car park was toy-like.** Every staff car was the same two-box hatchback, popping into its bay the moment its
  owner arrived and out the moment they left, beside the round 4 traffic's proper cars on the road.
- **Sounds a site makes were missing:** a checker's scanner, a forklift's wheels over the dock leveller's lip, a lorry
  pulling away, the chargers' hum, the wind (the flags showed it, nothing was heard), the gulls drawn overhead, the
  pigeons' wings, the barrier's motor, people talking on their break.

What a real distribution centre has that the game was missing came from the same sources as the round 3 and 4 briefs
(HSE's workplace transport and loading bay guidance; the Regulatory Reform (Fire Safety) Order's fire points, call
points and exits; the Health and Safety (First-Aid) Regulations; UK warehouse fit-out practice: dock door and
leveller controls with an inside traffic light interlocked with the trailer, cable trays, gas warm-air heaters,
convex mirrors at aisle ends, rack load notices, hand pallet trucks, waste cages) and the round 3 lesson still holds:
small, constant signs of life sell a scene more than more polygons.

## 2. What changed

### People with life in them (`Game/WorldPeopleLife.cs`, `WorldPeople.cs`)
- **Everyone breathes**, and someone standing moves their **weight from leg to leg** now and then (the hips drop to the
  free leg's side, its knee softens, the shoulders level out).
- **Habits**, a few seconds each, each person their own rhythm: arms folded, hands on hips, hands behind the back, a
  look at the watch, a look at the phone, a scratch of the head; townsfolk hands in pockets; drivers in their zone
  fold their arms or check their phone; the gate officer waits hands behind back between lorries. Someone at a post
  with work in hand only breathes and shifts their weight. People at a bus stop look along the road for the bus.
- **At the break table** they drink their tea (a mug in hand, raised now and then), look at their phones, sit back,
  and talk to the person beside them (turned to them, a hand going as they speak). **At a desk** they type, take a
  call, sit back and think.
- **Walkers ease** into and out of their stride instead of snapping.
- **Forklift operators** look over their shoulder while reversing (turned in the seat, the hand on that side on the
  guard's rear post), into a turn as they take it, up at the forks on a high lift and down at them going into a pallet.
- **Climbing aboard and off** follows the simulation's 1.6 s: a step to the forklift's side, a hand on the guard's
  front post, a foot up on the step, round into the seat facing forward; climbing off is the same backwards and ends
  where the simulation puts them.
- Two new bones on the rig carry the phone and the mug. All on the simulation's clock; Reduced motion keeps everyone
  still as before.

### The hall fitted out (`Game/WorldHallKit.cs`)
- **Every dock door from inside:** steel jambs and lintel, the door's and the leveller's control panels (up, down, the
  stop mushroom; the leveller's raise button) with their conduit to the cable tray, and the **bay's traffic light**:
  red until a lorry is on the door, green while it is docked (safe to drive into the trailer). A forklift warning
  triangle on the other side.
- **Fire points** along the walls (the red board, the manual call point, and where the floor in front is free a stand
  with a water and a CO2 extinguisher); at the hub, whose columns carry extinguishers already, the board and the call
  point.
- **Fire exits** (the west wall, and the north wall at an aisle's end): a steel door with its push bar and the green
  running-man sign over it, KEEP CLEAR hatched on the floor in front, and outside a galvanised landing and stair down to
  the yard with handrails (the hall floor stands at dock height). The kick wall and the hub's columns leave room.
- **The welfare point** by the break area: first aid box, eye-wash station, defibrillator cabinet, notice board, and a
  wall clock whose hands keep the site's time.
- **Services and signs:** cable trays along the dock wall and to the chargers with a drop to each and the charging
  bay's distribution board; NO SMOKING and battery-charging signs over the chargers; gas warm-air heaters high on the
  far wall with their flues; blue PPE signs inside the staff door; the 5 mph roundel at the cross aisle.
- **At the racks:** a convex mirror at each aisle's mouth and a load notice on every run's end.
- **On the floor** (never in a lane or a walkway): two hand pallet trucks parked by the dock wall, a cardboard cage
  and a wrap bin.

### The staff's cars (`Game/WorldCarPark.cs`; `WorldOffice.SyncCars` hands over to it)
- Each person drives **a car of their own** from the road traffic's models (hatchbacks, saloons and estates, SUVs, the
  odd van; the UK's commonest colours) in place of one boxy hatchback in every bay.
- **Arriving:** in the minute before a crew is called, their cars come along the road one after another, turn in at
  the gate (the **entry barrier lifts for each**) and **reverse into their bays** (rows B and C from the aisle between
  them, row A from the aisle in front of the office). The bays are foreseen as the simulation will give them; each
  person steps out by their car when the simulation brings them on site.
- **Leaving:** when someone goes home and reaches their car, it pulls out a few seconds later, out of the gate and
  away along the road. Cars parked on the road's kerb pull in and away along it.
- Lamps after dark (and in fog, heavy rain or snow), brake lamps as they slow. The east end bays and the north car
  park's rows have no room to turn in; their cars still appear and go.

### Sound (`Game/GameAudioWorld5.cs`, `Game/WorldSynth5.cs`, `scripts/build-audio-world5.py`)
- **Moments:** a checker's **scanner beep** at each pallet at the door; a forklift's wheels **over the leveller's
  lip** going into and out of a trailer; a lorry **pulling away** after standing (the parking brake's release, then the
  diesel working up); the **pigeons' wings** as the flock goes up; the **gate barrier's motor**.
- **Beds:** **gulls** calling now and then over the site by day (more at Riverside and Eastport, by the water); the
  **break area's talk** while two or more sit there (near it, mostly inside); the **chargers' hum** and fans while
  forklifts charge; the **wind** as hard as the flags show it blowing (more in rain and snow, less inside).
- The synth sounds are made by the game; `listen/` has each as an MP3. The gulls and the talk are CC0 recordings by
  Joseph Sardin (and Axeline T.) on BigSoundBank (#2573 Gulls on the Harbor, #3542 Small Restaurant Conversations),
  fetched by URL with pinned SHA-256s, cut and band-limited by the build script (the talk to 160 Hz to 2.2 kHz, so no
  word is made out), credited in `Resources/Audio/CREDITS.md` and the game's credits.

### Tools
- HudShot gains `speed:N` (let the game run for the pictures that follow) and `wait:N` (hold a step N real seconds),
  and the sound's debug state counts the world's life events, so a run can show the moments firing. The showroom
  (`showroom:x:z`) gains a row of the life poses.

## 3. Pictures

Pairs: the released 2.5.0 on the left (main `6a746dc`), this pass on the right; the same new career at the same moment
of day 1 (15:00), the same camera, the HUD left out (HudShot, the editor's High preset).

| Picture | What it shows |
| --- | --- |
| `01-dock-wall-inside.jpg` | The dock wall from inside: control panels and the bays' traffic lights (red at an empty door, green where a lorry is docked), fire point boards between the doors, the cable tray, warning triangles. |
| `02-west-wall.jpg` | The west wall: the fire exit door with its sign and hatching, the 5 mph roundel, the fire point with its extinguisher stand, the signs over the chargers. |
| `03-north-wall-fire-exit.jpg` | Looking down aisle 2 to the north wall: the fire exit at the aisle's end, KEEP CLEAR hatched in front. |
| `04-pallet-trucks.jpg` | Two hand pallet trucks parked in the corner by the dock wall, beside a fire point's extinguishers. |
| `05-fire-exit-outside.jpg` | The west fire exit from the yard: the door, its landing and stair down, the handrails. |
| `06-car-park.jpg` | The car park at 15:00: the staff's own cars in place of identical boxes. |
| `07-hub-dock-wall.jpg` | The parcel hub's dock wall: door controls and lights, fire points, the pallet trucks, the cardboard cage and wrap bin. |
| `08-hub-north-wall.jpg` | The hub's inbound doors from inside, their controls and lights, fire point boards. |

This pass only:

| Picture | What it shows |
| --- | --- |
| `09-life-poses.jpg` | The life layer's poses (the showroom row): standing habits, the break table's and the desk's, an operator looking back while reversing, someone climbing aboard (a foot on the step; swinging into the seat). |
| `10-cars-arriving.jpg` | 13:33 to 13:50 on day 1: the evening crew's cars come through the gate (the barrier lifting), reverse into row C, and the crew walk in. |
| `11-cars-leaving.jpg` | 14:01 to 14:24: the day crew's cars pull out of row A one by one and leave through the gate. |
| `12-hub-welfare-point.jpg` | The hub's welfare point by the break area: notice board, first aid, eye wash, defibrillator. |
| `13-west-wall-close.jpg` | The classic west wall closer: exit sign and push bar, speed roundel, no-smoking and battery signs over the chargers. |
| `14-aisle-mirrors.jpg` | The rack ends from the dock side: the convex mirrors at the aisles' mouths and the load notices. |

Moving things (breathing, weight shifts, habits, the operators' looks and climbs, the cars' drives, the barrier, the
clock) and the sounds are best seen and heard in the game; `listen/` has the made sounds.

## Frame rate

The player bench (`-wareflowBench`, 1920 × 1080 fullscreen, parcel hub, the four bench views, 10 s a preset) on the
released 2.5.0 player and this branch's (`7dccdb8`), run in turn for each case (before, after, after, before), with
three other threads' test hosts running on the PC (CPU about 84 % before the bench), so compare the columns with each
other. Frames per second, the mean of two runs each:

| Preset | Intel 15:00 | Intel 22:00 | RTX 15:00 |
| --- | --- | --- | --- |
| Ultra | 43.6 → 42.8 (−1.9 %) | 38.4 → 38.4 (−0.1 %) | 326 → 363 |
| High | 80.2 → 78.4 (−2.2 %) | 74.4 → 73.6 (−1.0 %) | 459 → 517 |
| Balanced | 96.0 → 93.1 (−3.0 %) | 89.9 → 88.8 (−1.3 %) | 458 → 534 |
| Low | 141.2 → 138.2 (−2.1 %) | 135.0 → 133.6 (−1.1 %) | 495 → 527 |

The Intel GPU's own time per frame moved by 0.0 to 0.2 ms (Ultra 15:00 23.04 → 23.26 ms; High 12.48 → 12.55;
Balanced 10.48 → 10.55; Low 7.02 → 7.03); most of the 15:00 difference is the second 2.5.0 run coming in faster than
the first as the PC's load fell (Balanced 93.3 then 98.7, this pass 92.6 and 93.6). The main thread takes about 0.05 to
0.07 ms more a frame (the life layer's bones, the cars, the sound's moments). Per frame at Ultra by day: about 10 more
draw calls (1,350 → 1,359), 30,000 more triangles (1.15 M → 1.18 M: the hall's kit, the phone and mug on every person,
the staff's cars), and the same number of renderers within a few. The RTX runs are bound by the processor and swing by
10 % or more between runs under this load. Frame-time bench: NOT RUN.

## 4. Checks

- Simulation tests: 1,277 passed, 0 failed, 25 skipped of 1,302 (main's 1,276 and a new one: the world pass 5 loops'
  lengths match their build script and both files are listed and credited). Nothing in the simulation's ticks changed.
- Acceptance 19/19; the peaks suite's gates pass against `tests/fixtures/peaks/baseline-hub.json`.
- The player (183 MB, as 2.5.0) built from the commits with 0 errors and 0 warnings; the smoke check wrote its picture
  with 0 errors logged; the save check loaded back all 5 of its points (Southfield, Riverside and past midnight) as
  saved; the Steam self-test passed 111 of 111.
- HudShot runs with the game playing (`speed:1`, `wait:N`): over two and a half minutes of a busy morning the world
  marked 8 scanner beeps, 16 leveller crossings, a lorry pulling away, the pigeons' wings twice and the barrier twice,
  and the beds followed (the break area's talk near it with people sitting, the wind, the gulls). The shift change
  runs (13:30 to 14:25 on day 1) show the evening crew's cars arriving and parking and the day crew's leaving.
- No exceptions from the game in any run (the one logged is Unity's own search index in a copied Library, as on main).

## 5. Left for later

- Drivers in the cabs while they drive (the cab glass is opaque; it needs see-through glass and a cab interior, a
  material and models job worth its own pass).
- The north car park's rows and the east end bays have no aisle a car could turn in: their cars appear and go.
- The wall clock and the bays' traffic lights are on the dock wall's details, so they hide with the wall when the
  cutaway drops it, as the rest of the wall's kit does.
