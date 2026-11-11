# Real-world round 7: trailers that match their loads, the seasons in the trees, winter on the site (11 November 2026)

Andrew asked for the game to feel more real. Round 7 has five threads; this one owns the world itself: the site, the
vehicles and models, sound, weather and real warehouse operating detail. Graphics and animation, levels and progression,
gameplay features, and the office and staff are the other four. Branch `claude/project-thread-928q5i` off main `76fd3ce`
(2.6.1). Nothing in the simulation changed: everything here is drawn or heard from the state the simulation already
keeps (no file under `Sim/` is touched), so saves, old careers, the acceptance run and the peaks gates are untouched.

## 1. Research: what still looked unreal in 2.6.1

Pictures of 2.6.1 in the editor (the classic building and the parcel hub, day 1, inside and out, in rain and snow) and a
read of the world code showed:

- **Every lorry was the same box.** Every artic and rigid lorry carried a white box with a roller shutter, whatever it
  carried: frozen peas, solvent drums or pallets of water. Nothing about a truck said what was in it.
- **The trees never changed.** The career opens in October and a game week is a month, so a player sees the year turn in
  under three months of play, yet every tree stayed summer green through winter snow.
- **Winter only whitened the ground.** Snow lay evenly over the whole yard, lanes and all, and nothing came to clear or
  grit anything.
- **Visiting drivers had nowhere to go**, and the staff car park had no charging point.
- **Sounds a site makes were missing:** a reefer's fridge unit droning, a driver swinging the trailer doors open, a
  ship's horn off the water in fog at the port sites, an airliner going over.

What real sites and vehicles have, from public sources:

- **Trailer bodies.** Box vans and curtain-siders are the two commonest goods-vehicle bodies on British roads (SMMT
  registrations by body type, [2024 truck market](https://www.smmt.co.uk/demand-for-new-trucks-grows-for-second-year-running-as-more-businesses-go-green/);
  box vans are the most licensed commercial vehicle body, [Statista from DfT data](https://statista.com/statistics/320305/commercial-vehicles-by-body-type-in-the-united-kingdom)).
  Frozen goods travel in refrigerated trailers with a fridge unit on the front, which runs off its own diesel and is
  noisy; distribution centres cut that with electric standby at the doors
  ([Fleet Equipment](https://www.fleetequipmentmag.com/diesel-electric-hybrid-reefers/),
  [Trucking Info](https://www.truckinginfo.com/158727/witte-bros-plugs-in-to-keep-cold-cargoes-cold)).
- **Rear doors at the dock.** Swing (barn) doors cannot be opened once a trailer is against the dock, so they are opened
  and secured to the trailer's sides before reversing onto the bay, and shut after it has pulled clear
  ([An Post reversing into loading bays](https://road-safety-charter.ec.europa.eu/sites/default/files/good_practice/supporting_files/An%20Post-SE-STP-07.06%20Reversing%20into%20Loading%20Bays%20%284%29.pdf),
  [Joloda loading guide](https://www.joloda.com/news/the-ultimate-guide-to-safe-loading-and-unloading-of-vehicles),
  [P&O Ferrymasters near miss](https://carrierinfo.poferrymasters.com/health-and-safety/alert-bulletins/2011/07/13/reversing-near-miss)).
- **Dangerous goods.** A vehicle carrying packaged dangerous goods shows a plain orange ADR plate, 400 by 300 mm, at the
  front and rear ([HSA ADR quick reference](https://www.hsa.ie/eng/publications_and_forms/publications/chemical_and_hazardous_substances/adr---quick-reference-guide.pdf),
  [HSE consignment procedures](https://www.hse.gov.uk/cdg/manual/consignment.htm)). Long goods vehicles carry
  retroreflective contour marking along their sides and rear marker boards.
- **The year in the trees.** UK autumn colour peaks mid to late October and leaves fall from October into November,
  earlier in recent years ([Woodland Trust Nature's Calendar](https://naturescalendar.woodlandtrust.org.uk/blog/2020/recording-autumn-phenology-an-analysis-of-2019-records),
  [Forestry England](https://www.forestryengland.uk/news/autumn-still-arrive-say-forestry-england-experts)).
- **Snow and ice.** A site plans for snow and ice: grit when frost, ice or snow is forecast, clear loading bays, vehicle
  routes and walkways first ([HSE slips and trips in bad weather](https://hse.gov.uk/logistics/slips-trips-bad-weather.htm),
  [HSE slips FAQ](https://www.hse.gov.uk/slips/faq.htm)); councils grit the roads on freezing evenings.
- **Drivers' welfare.** The Workplace Regulations require toilets and washing facilities for visiting drivers, and the
  DfT and HSE have reminded sites of it ([trans.info on the minister's letter](https://trans.info/en/providing-safe-and-easy-access-to-facilities-is-the-law-the-british-government-warned-businesses-186908),
  [HSE Delivering safely](https://www.hse.gov.uk/workplacetransport/factsheets/delivering.htm)).

## 2. What changed

### Trailers that match their loads (`Game/TrailerBodies.cs`, `Game/WorldTrailers.cs`)
- **Three bodies.** A **curtain-sider** (curtains hanging in shallow folds with their straps pulled tight down to
  buckles every 60 cm or so, the raves along the foot in the carrier's colour, aluminium cant rails, the livery printed
  on the curtain), a **box van** with its roller shutter (as before), and a **reefer** (an insulated box with its fridge
  unit on the front: two condenser fans behind round grilles, louvres, the control box with a display lit while it
  runs, and on an artic the unit's own diesel tank under the trailer; a rigid lorry's unit sits on the box over the cab).
- **Chosen from the load.** A truck carrying frozen goods comes as a reefer; mail and parcels and the company's own
  fleet travel in box vans; otherwise about 60 % of artics and 45 % of rigid lorries are curtain-siders, fixed by the
  truck's id so it keeps its look through saves and loads. Luton vans stay vans.
- **Orange ADR plates** front and rear on a truck carrying dangerous goods (the solvent drums; lithium batteries, class 9).
- **Barn doors on their hinges.** A curtain-sider or a reefer has two rear doors. A curtain-sider's driver swings them
  open and back against the sides in the marshalling bay while waiting to be called (a reefer only once it is called, so
  the load stays cold); they stay pinned back while the lorry reverses on, loads and unloads, and are shut a few seconds
  after it pulls clear. All read from the truck's status and how long it has been in it, so a pause holds the doors
  and a loaded career shows them as they should be.
- With doors covering the back, these bodies carry their tail lamps, brake lamps, indicators and reversing light on a
  light bar under the floor beside the number plate, and their marker lamps high on the header. Every body gains the
  yellow contour tape along its foot; the barn doors carry red contour strips and yellow-and-red rear marker boards.
- **Passing lorries** on the public road are curtain-siders, reefers and box vans in about the same shares (their doors
  shut).
- The showroom (`showroom:x:z`) shows the new bodies on the far side of its line-up.

### The seasons in the trees (`Game/WorldSeasons.cs`; `WorldSite` builds the trees into it)
- Every broadleaf's crown is built lobe by lobe in a mesh of its own, so the calendar can colour it, thin it and fill it
  again. From late September the leaves **turn**: birches and poplars yellow, the others yellow, orange, red or brown, one
  tree earlier than its neighbour. Through November they **brown and fall**, the crowns thinning lobe by lobe onto
  patches of **fallen leaves** on the verges and pavements below, which lie into January. Through the winter the trees
  stand **bare**, showing the branches and twigs inside each crown. Buds break late in March; in early April one
  broadleaf in seven (a cherry) is **in blossom** before it leafs; through April and May the crowns fill in **fresh
  light green**, and they stay in full leaf until September. The conifers and hedges stay green.
- The game's calendar (`Config.Weather.CALENDAR`) opens a career on 1 October and runs a month to a game week, so the
  trees colour through the first game week (October), are at their best early in the second (November) and fall
  through it, and stand bare from about game day 19 (mid-December) until the buds break around day 40 (late March).
- Fallen leaves are hidden while snow lies. Everything is read from the site's calendar and updated only when it moves on
  by a sixtieth of a month.

### Winter on the site (`Game/WorldWinter.cs`, `Game/WinterModels.cs`)
- **Snow heaps.** Once snow lies, the yard is cleared and the snow pushed into heaps where nothing drives: at both ends
  of the marshalling bays, along the hedge on the yard's south edge, beside the classic building's apron. They grow while
  it lies and outlast it, melting away about three times slower than the snow on the ground.
- **The council's gritter** (a yellow lorry with a plough blade, a hopper of brown rock salt, its spinner, chevrons on
  the back and two amber beacons flashing) goes along the public road each way every hour and a half or so on a cold
  day's evening and small hours (a frost forecast: the day's top temperature 3 °C or less, from 17:00 to 07:00) and
  whenever it snows or snow lies. It drives in the road's traffic like any lorry.

### The yard's kit (`Game/WorldSite7.cs`)
- A **drivers' welfare cabin** by the marshalling bays (a green steel welfare unit on its pad with the door, steps and
  handrail, frosted windows, a lamp over the door, its sign: DRIVERS' WELFARE, toilets, washroom, drinking water), with a
  bench and a bin.
- **Two electric car charging points** at the east end of the gatehouse's row of the staff car park, their bays painted
  green with a white lightning flash.

### Sound (`Game/GameAudioReal7.cs`, `Game/WorldSynth7.cs`)
- **Fridge units**: each reefer whose unit is running (waiting or driving with its doors shut) drones near it, panned to
  the nearest.
- **Barn doors** opening (the bar thrown, the hinges' creak, the door slapping back against the side and its catch) and
  shutting (the swing, the slam, the bar driven home), where the truck is.
- **A ship's horn** far out on the water now and then while fog lies over Riverside and Eastport.
- **An airliner** passing high over the site every several minutes by day, its roar crossing the view.
- All made by the game itself (seeded noise and tones, like the earlier passes' made sounds); `listen/` has each as an
  MP3. No recordings were downloaded this round, so nothing new needs crediting.

### Tools
- HudShot steps `real7:season:10.4` (draw the trees at that point of the year), `real7:winter:1` (the heaps and the
  gritter as after a fall), `real7:truck:curtain:door` (run the game on until a curtain-sider, reefer, hazard or box van
  stands at a door, waits in the bays or is on the move, and look at it). The sound's debug state counts the doors, horns
  and airliners.

## 3. Pictures

Pairs: the released 2.6.1 on the left (main `76fd3ce`), this pass on the right; the same new career, the same moment
and camera (HudShot, the editor's High preset, the HUD left out). The rest are this pass only.

| Picture | What it shows |
| --- | --- |
| `01-trailer-bodies.jpg` | The new bodies lined up (the showroom): a Northline and a Redwing curtain-sider, a Pinecrest reefer, a Kestrel rigid reefer, an Atlas rigid curtain-sider and a Meridian box artic with orange ADR plates. |
| `02-barn-doors.jpg` | From behind: a reefer's doors half way round, a curtain-sider's pinned back against its sides (the grey lining and floor inside), a curtain-sider shut (locking bars, red contour strips, rear marker boards, the lamps on the light bar under the floor). |
| `03-reefer-units.jpg` | The fridge units: on the front of a semi-trailer behind the tractor's cab, and on a rigid lorry's box over its cab. |
| `04-curtain-sider-at-door.jpg` | In play: a Pinecrest rigid curtain-sider loading at door 1 on day 1, its doors pinned back along its sides. |
| `05-trees-october.jpg` | The road's trees: green all year in 2.6.1; this pass at the turn of October into November (`real7:season:10.05`, the career's second week), in their autumn colours. |
| `06-seasons.jpg` | The same trees at four points of the year: early November, late November (crowns thinning, leaves falling), mid December (bare branches, fallen leaves on the verge and pavement), early April (cherries in blossom, buds breaking on the rest). |
| `07-winter-yard.jpg` | The yard in snow: 2.6.1 left, this pass right with the snow heaps beside the marshalling bays, the welfare cabin and the bare trees (`real7:winter:1` lays the heaps at once; in play they build up over a minute or so of lying snow). |
| `08-gritter.jpg` | The council's gritter on the public road (`real7:winter:1`, without snow on the ground) and the heaps. |
| `09-welfare-cabin.jpg` | Beside the marshalling bays: empty asphalt in 2.6.1; the drivers' welfare cabin on its pad. |
| `10-welfare-cabin-door.jpg` | The cabin from the bays: its door, steps and rail, sign, frosted windows, bench and bin, the path's slabs. |
| `11-car-charging.jpg` | The gatehouse row of the staff car park: the two green charging bays and their posts. |

Moving and audible things (the doors swinging, the gritter's beacons, the leaves thinning day by day, the sounds) are
best seen and heard in the game; `listen/` has the made sounds.

## Frame rate

The player bench (`-wareflowBench`, 1920 × 1080 fullscreen, parcel hub, the four bench views, 10 s a preset) on the
released 2.6.1 player and this branch's (`c7b6a8c`), run in turn for each case (before, after, after, before, twice
over), 16:13 to 16:41 UTC, with three other threads' simulation test hosts running on the PC and this branch's own peaks
run overlapping the last few runs, so compare the columns with each other. Frames per second, the mean of the four runs
(two on the RTX):

| Preset | Intel 15:00 | Intel 22:00 (rain) | RTX 15:00 |
| --- | --- | --- | --- |
| Ultra | 42.2 → 43.2 | 36.8 → 40.0 | 326 → 321 |
| High | 77.7 → 80.3 | 71.1 → 78.5 | 406 → 437 |
| Balanced | 91.3 → 91.2 | 84.2 → 90.5 | 404 → 500 |
| Low | 132.9 → 134.4 | 127.3 → 133.9 | 410 → 519 |

The first run of each case came in slow as the load settled; taking the steady second to fourth runs of Intel 15:00:
Ultra 43.6 → 44.2 (+1.5 %), High 79.9 → 82.6 (+3.3 %), Balanced 94.9 → 95.1 (+0.2 %), Low 137.5 → 136.9 (−0.5 %). The
22:00 and RTX runs swing by 10 % or more under this load. No slowdown shows; the small gain at High is likely the trees'
crowns, now one welded (indexed) mesh of their own instead of loose triangles among the props.

The bench runs on day 1 (early October), when every tree is in leaf. From mid-October to March the bare branches add
about 30,000 triangles (hub, High: the branches 30,448, the fallen leaves 5,144 while they lie) and once the crowns are
gone their 41,004 are no longer drawn, so a winter day draws about 6,000 fewer triangles than an October one; the late
autumn weeks, with crowns half gone and the branches showing, carry the most (about +35,000 on a scene of roughly 1.2 million).
The welfare cabin and charging points are 1,188 triangles. Frame-time bench: NOT RUN.

## 4. Checks

- Simulation tests: 1,334 passed, 0 failed, 25 skipped of 1,359 (as main); acceptance 19/19; the peaks suite's gates
  pass against `tests/fixtures/peaks/baseline-hub.json`. Run on the branch's tree; no file under `Sim/` differs from
  `76fd3ce`.
- The player (183.8 MB, as 2.6.1) built from `c7b6a8c` with 0 errors and 0 warnings; the smoke check wrote its picture
  with 0 errors logged; the save check loaded back all 5 of its points (Southfield, Riverside and past midnight) as
  saved; the Steam self-test passed 111 of 111; the leak check counted 45 rebuilds (door changes, new games, site
  switches) with the mesh counts back after every one and 0 errors.
- HudShot runs in play: a curtain-sider found at a door with its doors pinned back and another pulling off and shutting
  them; with the game running in real time the sound's debug state counted barn doors played (3 in two and a half
  minutes of an afternoon) and an airliner; the road's traffic list shows a gritter each way under `real7:winter:1`. The
  made sounds rendered to WAV: no clipping or NaN, the fridge unit's loop seamless (its join 0.012 against a 99th
  percentile step of 0.054), their brightness in range (spectral centroids 0.55 to 1.3 kHz, the horn 0.27 kHz).
- Trial merges (2026-11-11 16:00 UTC, each sibling on its own with this branch): graphics-7 (`6b6e36e`), office-7
  (`2295148`) and gameplay-7 (`d058e18`) merge cleanly and each compiles. Office-7 and gameplay-7 conflict with each
  other in `Sim/UiModel/Advisor.cs` (not this branch's).
- Merge touch points: `WorldView.Sync` (one line), `WorldSite`'s tree builder, `WorldVehicles.MakeTruck` and
  `SyncTruckModels`, `WorldVehicleSignals.AddSignalLamps`, `VehicleModels.Truck` (a `body` argument; the class is now
  partial), `TrafficModels` (`Kind.gritter`, lorry bodies), `WorldTraffic` (three small hunks), `GameAudio` (three
  lines), `HudShotHooks` (one case), `WorldShowroom`.
- No exceptions from the game in any run (the one logged is Unity's own search index in a copied Library, as on main).

## 5. Left for later

- The air lines between an artic's cab and trailer, and a wider cab-to-trailer gap for reefers (the fridge unit takes the
  front 36 cm of the trailer's box today, as the cab stands close behind it).
- Drivers walking to the welfare cabin (they wait in the drivers' zones at the doors, as before).
- Cleared wheel tracks through lying snow on the lanes (the ground's snow is the rendering's, drawn evenly).
- Found while testing, in 2.6.1 already: after HudShot's `run:` fast-forward the road's traffic is refilled nose to tail
  in one lane for a moment; and `load:1` with a career copied in as `slot1.json` did not load it in the batch runs.
