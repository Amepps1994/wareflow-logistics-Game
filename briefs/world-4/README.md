# World round 4: the site and its surroundings come alive (10 November 2026)

Andrew asked for the game to be as real as possible. Round 4 has four threads; this one owns the world: models,
animation, people, vehicles, the site and its surroundings, and sound. Rendering, operations and the economy are the
other three. Branch `claude/project-thread-bpji8u` off main `2a6b520` (2.4.0). Nothing in the simulation changed:
everything here is drawn or heard from the state the simulation already keeps (the only Sim files touched are the
sound file list, its credits and one test), so saves, the acceptance run and the peaks gates are untouched.

## 1. Research: what a real site has that the game did not

The "before" pictures showed two gaps. The yard was bare outside the warehouse (a few containers and pallets on a
large grey apron), and nothing at all moved outside the fence: the public road was empty at every hour, the
Regional site's interstate traffic was frozen in place, and no one walked by.

**The kit round a UK distribution centre.** Site and permit plans for warehouses and transfer stations show the
same things again and again: a sprinkler system's water tank and pump house (often tens of metres across on big
sheds, bolted steel panels, a caged ladder), a waste area with a static compactor fed through the building's wall, an
open skip and bins, baled cardboard, a designated smoking shelter away from the doors beside the fire assembly point,
cycle parking, CCTV and number-plate cameras at the gate, flagpoles by the entrance
([Environment Agency site plans](https://consult.environment-agency.gov.uk/psc/st3-1pe-dp-skip-hire-limited/supporting_documents/Site%20Layout%20and%20Drainage%20Plan%20%20Updated.pdf),
[Kildare DC planning file](https://eplanning.ie/KildareCC/AppFileRefDetails/211248/0)). Empty pallets wait in
stacks for collection: the pool companies' blue and red ones and plain softwood.

**Traffic on the road outside.** DfT's 2024 road traffic estimates put cars at 76 % of motor traffic, vans 17 %,
lorries 5 %, buses and coaches 1 %
([DfT road traffic estimates 2024](https://www.gov.uk/government/statistics/road-traffic-estimates-in-great-britain-2024/road-traffic-estimates-in-great-britain-2024-traffic-in-great-britain-by-vehicle-type)).
An industrial estate's road carries more lorries and vans than that average, and its traffic follows the weekday
curve: quiet in the small hours, peaks at the morning and evening rush. When a lorry waits at a gate's barrier with
its trailer still in the road, the traffic behind it goes round it when the other lane is clear; drivers let a lorry
out of a gate.

**Other sims.** Round 3's lesson still holds: constant small signs of life (people going about, traffic, lights that
mean something, sound that matches the picture) sell a scene more than more polygons, and the surroundings must keep
up with the vehicles.

## 2. What changed

### The yard's kit (`Game/WorldSiteKit.cs`)
- **Sprinkler tank and pump house** in the north-east corner: a bolted green steel tank on a concrete base, its
  courses and joints, a conical roof with its rail, a caged ladder, the red suction pipe to a clad pump house with its
  louvres, door, diesel exhaust and SPRINKLER PUMPS plate.
- **Waste area** by the building's east wall: a static compactor fed through the wall (its ram housing and hydraulic
  pack), an open roll-on skip full of broken pallets and offcuts, four 1,100-litre bins (general waste and recycling),
  and baled cardboard strapped and stacked.
- **Empty pallet stacks**: eight stacks of pooled blue and red pallets and softwood ones, each pallet's decks drawn.
- **Smoking shelter** beside the staff footpath (frosted panels, a bench, a cigarette bin, its sign) where someone
  from the floor, in their vest, takes a break now and then.
- **Cycle shelter** along the office's north wall: Sheffield stands and the bikes of the staff who cycle in.
- **Three flagpoles** inside the fence by the site sign, their flags streaming and rippling in the wind, harder in
  rain and snow, hanging in a lull (still in Reduced motion).
- **CCTV** on poles at the fence's four corners, a number-plate camera on the gate's island, the green **fire
  assembly point** sign, a **grit bin** by the footpath.
- On the parcel hub the tank stands east of the longer building and the waste area and pallets go behind the north lane.

### Outside the fence
- **Road traffic** (`Game/WorldTraffic.cs`, `Game/TrafficModels.cs`): cars (hatchbacks, saloons and estates, SUVs),
  panel vans, Luton vans, rigid lorries, artics and buses each way on the public road, as many as the hour brings (a
  weekday's curve, busiest at the rush hours); on the Regional site three lanes each way on the interstate at motorway
  speed, lorries in the slow lanes. Each keeps its lane and follows the one ahead smoothly; they follow the game's own
  trucks, wait while one turns across them into the gate, hold back from the gate's mouth while one pulls out, and go
  round one waiting at the barrier with its trailer in the road when the other lane is clear. Head and tail lamps and
  headlight beams after dark (and in heavy rain, fog or snow), brake lamps as they slow and in a queue; a bus's saloon
  is lit at night. The lorries are the game's own truck models in the carriers' colours.
- **Bus stops** each way: a shelter, the stop's flag, the yellow box and BUS STOP on the road. A bus pulls in to the
  kerb for a quarter of a minute (traffic passes it), people waiting get on, one or two get off.
- **Townsfolk** (`Game/WorldTownsfolk.cs`): people in their own clothes walking the pavements (more at the rush hours,
  few at night), waiting at the stops, waiting at the gate's mouth while a truck crosses the pavement, and with their
  umbrellas up in the rain.
- **Street lights** along the public road: 8 m columns with LED lanterns over the carriageway and their pools of
  light after dark (the road outside was unlit).

### Sound (`Game/GameAudioTraffic.cs`, `scripts/build-audio-traffic.py`)
- **Vehicles going by**: as a car, van, lorry or bus on the public road comes past the view, a recording of one going
  past a microphone at 30 mph plays, started so that its loudest moment falls as it passes, panned with it (its own
  Doppler and tyre noise); the nearest few at once; not for a crawling queue or at more than double speed.
- **The roads beyond**: a distant hum that follows the hour's traffic, louder near the road, muffled inside, a roar
  beside the Regional site's interstate.
- **Buses** sigh their air brakes as they stop and hiss as they set off (the life layer's sounds).
- Recordings: Joseph Sardin's, BigSoundBank, CC0 1.0 (car passing 50 km/h #3 and #12, truck passage 50 km/h #1,
  highway), credited in `Resources/Audio/CREDITS.md` and the game's credits; the build script downloads them by
  URL and checks their SHA-256.

## 3. Pictures

Each is a pair: the released 2.4.0 on the left (main `2a6b520`), this pass on the right; the same new career at the
same moment of day 1, the same camera, the HUD left out (HudShot, High preset). The traffic and people are drawn from
the game's own clock and seed, so a moment looks the same each time it is taken.

| Picture | What it shows |
| --- | --- |
| `01-site-overview.jpg` | The classic site at 15:00: the tank and pump house in the north-east corner, the waste area by the east wall, the pallet stacks, the smoking shelter, traffic and a bus stop on the road. |
| `02-sprinkler-tank.jpg` | The sprinkler tank (bolted panels, caged ladder, roof rail) and its pump house. |
| `03-waste-area.jpg` | The compactor fed through the east wall, the skip of broken pallets, the bins, the baled cardboard. |
| `04-pallets-smoking.jpg` | Stacks of pooled blue and red pallets and softwood ones; the smoking shelter by the footpath. |
| `05-cycle-shelter.jpg` | The cycle shelter along the office's north wall. |
| `06-flags-gate.jpg` | The three flagpoles by the site sign and the number-plate camera on the gate's island. |
| `07-road-rush-hour.jpg` | The public road at 08:25: vans and cars on their way, a bus pulled in at its stop. |
| `08-bus-stop-north.jpg` | The bus stop on the site's side: shelter, flag, the yellow box and BUS STOP. |
| `09-bus-stop-south.jpg` | The far side's stop. |
| `10-road-night.jpg` | The road at 22:00 in the rain: the new street lights and their pools (it was unlit). |
| `11-hub-overview.jpg` | The parcel hub at 15:00: the tank east of the longer building, the waste area behind the north lane. |
| `12-hub-north-strip.jpg` | The hub's compactor, skip, bins, bales and pallets along the north fence. |
| `13-hub-tank.jpg` | The hub's tank and pump house. |
| `14-rain.jpg` | A wet morning: a passer-by with their umbrella up. |

Moving things (the traffic following, waiting and overtaking, buses pulling in, people getting on, flags in the
wind, the smoker's break) and the sounds are best seen and heard in the game.

## Frame rate

The player bench (`-wareflowBench`, 1920 × 1080 window, parcel hub, the four bench views, 10 s a preset) on the
released 2.4.0 player and this branch's (`4739d52`), run in turn for each case (before/after, then after/before),
with three other threads' test suites running on the PC. Intel integrated graphics, frames per second, the mean of the
clean runs (the Intel daytime case three each; one run that rebuilt the D3D12 shader cache is left out):

| Preset | Intel 15:00 | Intel 22:00 |
| --- | --- | --- |
| Ultra | 51.8 → 51.2 (−1.2 %) | 45.7 → 45.0 (−1.5 %) |
| High | 98.9 → 95.3 (−3.6 %) | 94.1 → 92.5 (−1.7 %) |
| Balanced | 122.4 → 121.0 (−1.1 %) | 115.9 → 114.7 (−1.0 %) |
| Low | 168.9 → 167.1 (−1.1 %) | 164.9 → 163.5 (−0.8 %) |

Single runs of the same build swing by up to 5 % here (High after: 93.2 and 97.7), so these sit at the edge of the
noise; the Intel GPU time per frame rises by about 0.1 to 0.3 ms. The RTX 5070 Ti runs are bound by the processor at
240 to 590 fps and swung by 10 % or more between rounds in both directions under the load; its main thread took about
0.05 to 0.09 ms more a frame (the traffic, the people in the street and the flags). Per frame at Ultra by day: about
15 more draw calls (1,325 → 1,342), 80,000 more triangles (1.07 M → 1.15 M), 59 more renderers (593 → 652), and about
40 MB more memory in use (628 → 668 MB: the traffic's meshes, one per kind, colour and lamp state, made as they first
appear, and the passers-by's clothes).

## 4. Checks

- Simulation tests: 1,234 passed, 0 failed, 25 skipped of 1,259 (main's 1,233 and a new one: the traffic sounds'
  pass peaks and loop length match their build script, and every traffic file is listed and credited).
- Acceptance 19/19; the peaks suite's gates pass against `tests/fixtures/peaks/baseline-hub.json`. Nothing in the
  simulation's ticks changed.
- The player (183 MB, as 2.4.0) built from the commits: the smoke check wrote its picture with 0 errors logged; the
  save check loaded back all 5 of its points (Southfield, Riverside and past midnight) as saved; all 20 bench runs
  exited 0 with 0 errors logged at every preset on both GPUs.
- HudShot runs of the classic site and the hub at 08:20, 10:00 (rain), 15:00 and 22:00 logged no exceptions from the
  game (the one logged is Unity's own search index in a copied Library, on main too).

## 5. Left for later

- Drivers in the cabs while they drive (the cab glass is opaque: the rendering thread's material).
- Staff cars driving in and out of the car park at shift changes (today they appear in their bays).
- Wheels on the passing traffic do not turn (one mesh a vehicle, for the frame rate).
- The artics' air lines ("suzies"): built and taken out again, because the game's cab side extenders close the gap
  to the trailer to a few centimetres, so the coils could not be seen from any angle. They need a wider cab-to-trailer
  gap in the models (the trailer's front further back on its kingpin).
