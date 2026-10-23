# Capacity forecast: how it was calibrated, and how far to trust it (19 October 2026)

The Contracts tab's rush-hour figure, the upgrade cards, Needs attention and the delay advice all read one forecast,
`src/game/systems/capacityForecast.ts`. This note says what it models, where its constants come from, how its
named bottleneck compares with what held trucks up in the simulation, and where it is still wrong. Every number here
is from the simulation on the owner's PC (Core Ultra 7 270K Plus, Node 26.11.1), not from players.

## 1. What the forecast models

For the site's signed contracts (plus an offer, a renewal in place of the old terms, an upgrade or a crew change),
at the busiest hour of each shift (rush hours 9–11:30 and 14–16:30; the night at its own lower rate):

| Limit | Model | Kind |
| --- | --- | --- |
| Forklifts | The 1.12 estimate's pallet moves an hour (deliveries ×1–2 by sorting and conveyors, orders ×1.6) against 14 moves an hour × crewed forklifts^0.62 × speed, **per shift with that shift's crew** | modelled (1.12 calibration) |
| Doors | The 1.12 estimate: truck minutes at the doors against doors × 80 % of the day, overall and per direction | modelled (1.12 calibration) |
| Sorting area | One forklift at a time (`taskSystem` lane lock): a visit to drop each delivery a forklift unloads, a visit to take each sorted pallet to the racks, 17 sim seconds a visit, 75 % of the hour usable | modelled (measured here) |
| Sorters | Deliveries an hour at each shift's rush against sorters on the roster × 60 pallets an hour (×2 automated sorting); no sorter on a shift is a risk note, not a limit (the lanes are cleared unsorted) | estimate |
| Door lanes | The busiest door's lane: 14 s a pallet unloaded by forklift, 2 × 13.5 s a pallet staged and loaded, spread evenly over the doors each kind may use, ×1.2 for the busiest | estimate |
| Chargers | Energy balance over the day: 9 % of a battery a pallet move against chargers × charge rate × 85 % | estimate |
| Racks | The general racks' fill plus the stock a new client keeps (8 hours of its orders); the cold room and hazard cage only for an offer whose goods need them | modelled |

The overall figure is the largest; the bottleneck is the largest with estimates weighted ×0.9 and the racks named
only from 85 % full. The status marks (85 %, 100 %) are the 1.12 tab's. The forklift and door figures equal the
1.12 estimate's while every forklift is crewed (a unit test holds them to it), so the new figure is never more
comfortable than the old one. Breakdowns, weather, staff off sick and charger queues from a high charge threshold are
not predicted: they are risk notes.

## 2. Method

`npm run sim:workload -- all` (`scripts/workload-audit.ts`, probe in `scripts/lib/workloadProbe.ts`) plays ten
scenarios × 6 seeds (the multi-day suite's seeds) for 72–120 game hours, with the career check's player signing offers
by the 1.12 estimate, and records each game hour at each site: how long each one-forklift lane was occupied, who went
in and how long they stayed (by job), pallets on and off trucks (by forklift or conveyor), the fleet's states, the
chargers, door bookings per truck, the sort lanes and sorters, why waiting jobs waited, and the truck time the game
put down to each delay cause, beside both forecasts made at the start of the hour. Read only: the runs are the same
as without the probe (the suite's results with the probe code present are byte-for-byte the 1.12 baseline).

Scenarios: the suite's `grow`, `grown`, `regional4`, `regional10` (staged stress), and `regional10-plain` (10 forklifts,
the game's own crews and charging, no staged events), `regional4-over` and `grown-over` (the player signing up to
120 %: overloaded on purpose), `eastport` (cold store), `regional-evening-short` (8 forklifts, 4 operators in the
evening and at night, with $150,000: on $60,000 two of six went bankrupt within a day), `hybrid` (two live sites).

60 runs, 5,539 site-hours, 969 rush hours from day 2 on (the first day is the site filling up).

## 3. Does the figure separate trouble? (late shipments a site-day, by the band the forecast read that morning)

From the same runs, each whole site-day from day 2, by the forecast at its first rush hour:

| Band | Capacity forecast: site-days | late a day, mean (p90) | 1.12 estimate: site-days | late a day, mean (p90) |
| --- | ---: | --- | ---: | --- |
| Room to grow (under 85 %) | 75 | **5.0** (10) | 108 | **7.9** (19) |
| Stretched (85–100 %) | 37 | 7.8 (17) | 30 | 11.7 (23) |
| Overloaded (100–115 %) | 28 | 14.9 (23) | 11 | 8.4 (13) |
| Overloaded (over 115 %) | 21 | 13.6 (28) | 12 | 6.7 (9) |

The forecast's bands order the days by lateness; the 1.12 estimate's did not (its "Room to grow" took in the
saturated Regional depots: 18 of their 24 site-days, at 18–23 late shipments a day; the forecast read none of them as
room to grow). Of the forecast's "Room to grow" days 41 of 75 still had four or more late shipments (the 1.12
estimate: 69 of 108): mostly Southfield's door queues (section 5) and the short crew (section 5).

## 4. Each limit against what it measures

Truck time lost a rush hour (game minutes, summed over the trucks) by the forecast's figure for each limit, all
scenarios pooled:

| Forecast figure | Sorting area: lost to the sort lanes (hours) | Forklifts: lost waiting for a forklift (hours) | Doors: lost waiting for a door (hours) |
| --- | --- | --- | --- |
| under 50 % | 0.0 (107) | – | 4.4 (358) |
| 50–70 % | 0.3 (312) | 0.0 (37) | 13.5 (316) |
| 70–85 % | 0.5 (77) | 0.4 (622) | 20.6 (219) |
| 85–100 % | 3.8 (137) | 1.2 (175) | 23.9 (70) |
| 100–115 % | 2.8 (99) | 4.7 (63) | 21.5 (6) |
| over 115 % | 13.7 (57) | 3.9 (72) | – |

The sorting-area lane: occupied 21 % of the rush at a forecast under 50 %, 45 % at 85–100 %, 58 % at 100–115 % and
79 % past 115 %, with every sort lane full 8 %, 30 %, 33 % and 63 % of the time. The lane levels off at 70–78 %
(handovers and the admission rule), so the forecast's 100 % sits where the losses start; the constants
(17 s a visit, 75 % usable) reproduce that.

Per scenario (rush hours, from day 2):

| Scenario | Forecast at the rush: overall, named limit (share of rush hours) | Room / stretched / overloaded (rush hours) | 1.12 estimate | Sorting-area lane busy | Busiest door lane busy | Fleet working (of crewed) | Truck time lost a rush hour, game min: dock / forklift / lanes / sorting |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| eastport | 78.1%; forklifts 100% | 70.8% / 29.2% / 0% | 78.1% | 23.8% | 35.7% | 59.6% | 0.4 / 0.5 / 0.1 / 0 |
| grow | 87.5%; sorting 54.9%, forklifts 34% | 41.7% / 45.1% / 13.2% | 80.3% | 36.2% | 47.9% | 49.6% | 17.7 / 0.3 / 1.3 / 0 |
| grown | 87.8%; forklifts 96.3%, docks 3.7% | 25.9% / 74.1% / 0% | 87.8% | 0% | 65% | 63.8% | 10.1 / 1.6 / 2.6 / 0 |
| grown-over | 114.2%; forklifts 100% | 0% / 8.3% / 91.7% | 114.2% | 0% | 60.5% | 74% | 16.1 / 7.5 / 1.8 / 0 |
| hybrid | 80.9%; forklifts 73.7%, sorting 18.8% | 81.2% / 18.8% / 0% | 79.8% | 27.2% | 40% | 51% | 7.6 / 0.4 / 0.8 / 0 |
| regional-evening-short | 78.5%; forklifts 100% | 100% / 0% / 0% | 78.5% | 32.7% | 36.1% | 39.7% | 0.6 / 0.5 / 1.2 / 1 |
| regional10 | 110.9%; sorting 100% | 0% / 8.3% / 91.7% | 79.8% | 68.2% | 57.1% | 54.1% | 7.9 / 0.6 / 8.4 / 7.6 |
| regional10-plain | 112.8%; sorting 100% | 0% / 1.4% / 98.6% | 80.8% | 69.5% | 51.8% | 50.8% | 4.2 / 0.5 / 5.8 / 2.2 |
| regional4 | 78.5%; forklifts 100% | 100% / 0% / 0% | 78.5% | 27% | 30.3% | 46.5% | 0.5 / 0.4 / 0.8 / 0 |
| regional4-over | 112.5%; forklifts 100% | 4.2% / 0% / 95.8% | 112.5% | 43.3% | 40.7% | 68.1% | 3.4 / 0.6 / 1.6 / 6.6 |

What the measured visit times and door bookings were (all hours, from day 2):

| Scenario | Sorting-area visit, s (by job) | Door-lane visit, s | Sort visits per delivered pallet | Door-lane visits per pallet | Deliveries by conveyor | Door held per inbound truck, game min | per outbound truck |
| --- | --- | --- | ---: | ---: | ---: | --- | --- |
| eastport | 14.1 s (putaway 14.1, pick 13.6) | 12.4 s (pick 10.9, load 13.6) | 1.00 | 2.28 | 100% | 6.3 + 0.53 a pallet (conveyor) | 9.4 + 2.79 a pallet |
| grow | 14.3 s (putaway 14.3, pick 13.6) | 13.6 s (pick 12.5, load 14.4) | 1.00 | 2.44 | 100% | 5.9 + 0.59 a pallet (conveyor) | 7.5 + 3.83 a pallet |
| grown | - | 14.3 s (load 14.2, unload 15.5, pick 13.1) | 0.00 | 1.76 | 0% | 7.1 + 3.5 a pallet (forklift) | 10.2 + 3.8 a pallet |
| grown-over | - | 13 s (unload 13.5, load 13.1, pick 12.2, putaway 11.8) | 0.00 | 1.68 | 0% | 9.3 + 3.04 a pallet (forklift) | 11 + 2.96 a pallet |
| hybrid | 13.9 s (putaway 13.9, pick 14.3) | 13.2 s (pick 12, load 14) | 1.00 | 2.37 | 100% | 6.2 + 0.5 a pallet (conveyor) | 8.4 + 3.28 a pallet |
| regional-evening-short | 17.6 s (putaway 17.7, pick 16.6) | 16.3 s (pick 15.2, load 17.4) | 1.04 | 2.04 | 100% | 36.5 + 0.4 a pallet (conveyor) | 19.1 + 6.32 a pallet |
| regional10 | 21.5 s (putaway 21.5, pick 20.2) | 16.1 s (load 16.8, pick 15.4) | 1.01 | 2.19 | 100% | 4.8 + 1.77 a pallet (conveyor) | 15.5 + 5.24 a pallet |
| regional10-plain | 19.9 s (putaway 19.9, pick 17.6) | 14.3 s (load 15.1, pick 13.2) | 1.00 | 2.26 | 100% | 3.1 + 1.2 a pallet (conveyor) | 13.5 + 4.2 a pallet |
| regional4 | 16.5 s (putaway 16.5, pick 15.8) | 12.6 s (load 13.4, pick 11.6) | 1.01 | 2.33 | 100% | 5.9 + 0.59 a pallet (conveyor) | 10 + 3.12 a pallet |
| regional4-over | 17.4 s (putaway 17.4, pick 18.1) | 12.6 s (load 13.3, pick 11.6) | 1.02 | 2.26 | 100% | -1.6 + 2.64 a pallet (conveyor) | 12.9 + 2.84 a pallet |

## 5. Where it is still wrong

- **Door queues at sites with one or two doors each way.** Trucks lost 13–24 truck-minutes a rush hour waiting for a
  door at a forecast door figure of 50–100 % (Southfield grown from the unit, the classic warehouse), because trucks
  arrive in bunches and one door per direction (the unit) or a few doors queue well below full use. The door figure is
  the 1.12 model's, unchanged (changing it would change what players and the career player sign). Since 21 October
  2026 the forecast also models each direction's door queue (section 7); the one-door risk note gave way to it.
- **Matching the named limit to the game's delay record is weak evidence either way.** In the 278 rush hours with 15+
  game minutes of truck time lost, the named limit matched the cause the game booked in 17 % (the 1.12 estimate 14 %):
  the record books time where the truck waits (mostly for a door, 212 of the misses) rather than at the limit that kept
  the door busy (the sorting area or the forklifts). The late-shipment bands (section 3) are the stronger test.
- **Part-crewed shifts.** With 4 of 8 forklifts crewed in the evening and at night (`regional-evening-short`) the
  forecast read 78 % at every rush and the site averaged 9.7 late shipments a day: the forklifts left without an
  operator stood on two of the three chargers all shift, so the crewed ones queued to charge and up to 10 jobs waited
  for a forklift through the night (traced hour by hour). Fixed in the simulation on the owner's word (the outgoing
  driver parks a forklift nobody will drive off the charger): late shipments 9.4 → 6.6 a site-day, truck time lost
  29.0 → 4.7 h a day on the same 6 seeds.
- **Chargers** are an energy balance over the day: they over-read the classic warehouse and Regional 4 (forecast
  33–71 % against chargers busy 13–47 % in the rush) and under-read Regional 10 (59 % against 68–76 % busy, with
  queues from the 60 % charge threshold). Labelled an estimate; the threshold is a risk note.
- **Door lanes** over-read (busiest door lane 30–65 % busy against 40–88 % forecast): an estimate, weighted down when
  the bottleneck is named.
- **Sorters** were never the limit in any run (unsorted pallets in the lanes averaged 0.1–0.3), so their pace (60
  pallets an hour, walking included) is not calibrated from a saturated case: an estimate.
- **Forklifts** keep the 1.12 calibration, which is conservative: losses to waiting for a forklift stay under 1.2
  truck-minutes a rush hour up to 100 %.

## 6. Rerunning

```
npm run sim:workload -- all --par=10 --json=<file>      # about 5 minutes on 10 cores
npm run sim:workload -- regional10,grow --seeds=2 --hours=48
npm run sim:workload -- all --player=forecast           # the career player signing by the forecast
```

The summary prints, per scenario, the observed rush-hour figures, the forecasts' figures, the agreement counts and the
calibration measures (visit times by job, visits per pallet, door holds per truck, sorter pace, energy per move).


## 7. Door queues (21 October 2026)

`systems/dockQueue.ts`, in the forecast's doors dimension (`queue`): how long a truck is likely to wait for a door at
the rush, each direction at the doors it may use. The doors figure above stays as it was; the wait is a separate
estimate, shown as its own line.

**Model (option B, kept).** A queue with a few servers (the doors), M/G/c by the Allen–Cunneen approximation: the
Erlang C chance that a truck finds every door it may use taken, times the mean wait of those that do, times a
variability factor ((arrival irregularity² + door-time irregularity²) / 2), plus the yard's own wait to send a truck
to a free door. From 90 % of the doors' time the steady-state wait gives way to the pile-up the rush can build in its
150 minutes, so more load never waits less and nothing is infinite. Doors open to both directions are one pool where
no door is kept to one direction; otherwise each direction gets its own doors and the shared ones, less the other
direction's overflow. A conveyor door takes deliveries only. Inputs: the contracts' trucks a day at the rush rate
(PEAK_LOAD) and the workload estimate's door minutes a truck (`Demand.inDockMinutes / inTrucks`), scaled.

**Option A (rejected): a burst-aware fluid queue.** The rush in quarter hours, mean arrivals served by the doors and
the rest carried over, plus each quarter's bunch (its Poisson 90th-percentile count) past what the doors clear. It
catches more of the long waits but ranks rushes worse and raises more false alarms (below). A plain fluid queue at the
mean rate cannot queue below 100 %, which is the case to catch, so it was not tried on its own.

**Data.** `npm run sim:workload -- all --seeds=12 --json=<file>`: the ten scenarios above plus `unit` (the van unit
kept as it is, the player at 85 %) and `unit-over` (105 %), 12 seeds each, 144 runs. The probe records, per hour and
direction, trucks reaching the gate in each quarter hour, truck-seconds waiting for a door (checked in, or in a
staging bay, without a door to drive to), the longest queue, road time, and each truck's wait. A rush window is a
site's 9–11:30 or 14–16:30 from day 2 on; its prediction is the one made at its start. **Training: the suite's first
six seeds (371 rush windows, 725 directions with 2+ trucks); held out: the other six (372, 719).** Fitted on the
training seeds by least squares over a grid (`npx tsx scripts/door-queue.ts <file> --fit`): variability 0.3 (arrivals
more regular than random: each client books at its own steady interval, give or take a quarter), door times ×0.8
for deliveries and ×0.9 for orders, 1.75 game minutes for the yard to send a truck on.

**Results (held out; training in brackets).**

| Model | Rank correlation with the measured wait | Mean error, game min a truck | Bias |
| --- | ---: | ---: | ---: |
| 1.13 doors figure (a share, not minutes) | 0.66 (0.58) | – | – |
| A: fluid queue with quarter-hour bunches | 0.62 (0.57) | 2.4 (2.1) | −0.1 (+0.2) |
| B: M/G/c door queue (kept) | **0.72** (0.66) | **1.9** (1.6) | −0.2 (0.0) |

Bands of the kept model (marks: 3 minutes a truck for a line, 10 for a high risk), held out: low 514 directions,
measured 2.3 min a truck (90th percentile 4.0); medium 183, 5.5 min (11.7); high 22, 9.1 min (15.0).

A warning where trucks waited, direction by direction and rush by rush (5+ minutes a truck "material", under 2
"quiet"). 1.13 warned of door queues with its one-door note (one door takes every delivery or order) or a doors
figure at the mark:

| | Material rushes warned of | Quiet rushes warned of (false alarm) | Mean wait where it warned |
| --- | ---: | ---: | ---: |
| 1.13 one-door note or doors at the mark | 64 % (58 %) | 14.0 % (14.2 %) | 4.5 min |
| Door queue, medium or high | **69 %** (62 %) | **5.1 %** (7.8 %) | 5.8 min |

The medium mark was chosen on the training seeds (most material rushes caught less false alarms: 3 minutes, against
3.5, 4, 4.5, 5 and 6 tried). At 4 minutes it caught 54 % with 0.8 % false alarms.

**Room to grow.** Of the held-out site-days the forecast read "Room to grow" at the first rush (92), 15 had door
waits of 5+ minutes a truck: their trucks queued on the public road twice as long (6.0 against 3.0 truck-minutes a
day) but were late no more often (4.5 against 4.4 shipments a day; training: 5.7 against 4.2). The door line comes on
34 of the 92 (measured wait 5.0 min a truck, against 1.8 on the other 58). No room day reached the high mark, so the
status ("Room to grow", "Stretched") did not change on any measured day: a door queue alone makes a site stretched
only from 10 minutes a truck (a quarter of a tight order window), which these sites did not reach.

**By site (held out, measured / predicted, game minutes a truck).** Van unit orders 6.6 / 7.0 (one door; deliveries
1.9 / 2.4 on the conveyor door); unit over-signed orders 9.4 / 12.0; Southfield grown from the unit orders 5.3 / 4.2;
classic Southfield (three doors open to both) 3.1 / 2.5, over-signed 6.3 / 4.0; Regional 4 1.2 / 1.9; Eastport 1.2 /
2.4; **Regional 10 orders 9.4 / 2.5**: there orders hold their doors for 13–16 minutes and more while their picks
wait for the sorting area and the aisles (the forecast names the sorting area, 113 %); a door model that knows only
the door work cannot see that, and the line says slow loading or a full sorting area keeps doors busy longer.

**Not modelled.** Truck classes a door cannot take (the simulation has none: every door takes every truck the site
allows), weather and breakdowns (risk notes), how the yard's assignment order and the "ready to load" rule
(dockSystem `freeDoorForReady`) reorder the queue, and a client's windows (a Major client's express order has about 27 minutes to load, a Small client's standard order
about 48: the same wait matters more to the first; the offer card shows both). Correlations are for the career check's
player; people sign differently.

Rerun: `npm run sim:workload -- all --seeds=12 --par=10 --json=<file>` (about 10 minutes on 10 cores), then
`npx tsx scripts/door-queue.ts <file> --fit [--sweep] [--marks=3,10] [--csv=<file>]`.

## 8. The parcel hub (23 October 2026)

A career started since the parcel hub came runs in a different building (docs/parcel-hub-2026-10.md): every delivery
rides a conveyor from an inbound door in the north wall, a ring road away, and every order loads at the loading doors
in the south wall. The audit's door holds per truck on the hub (`sim:workload grow,regional4 --seeds=2`,
`.cache/hub/workload-hub.json`):

| Scenario (hub) | Door held per inbound truck, game min | per outbound truck | Mean load |
| --- | --- | --- | ---: |
| grow | 9.4 + 0.93 a pallet (conveyor; 12.6 min for 3.5 pallets) | 7.5 + 4.42 a pallet (20.5 min for 2.9 pallets) | 597 orders |
| regional4 | 11.7 + 0.56 a pallet (conveyor; 16.1 min for 7.8 pallets) | 9.8 + 3.11 a pallet (33.9 min for 7.8 pallets) | 81 orders |

Against the classic building's rows above (grow 5.9 + 0.59 in, 7.5 + 3.83 out): a hub's inbound door is held about
four minutes longer per truck, the drive round the ring road while the door is reserved (the north-lane queue takes
most of that back at the eastmost door, where the next delivery waits at the reverse start); its loading doors take
about 15 % longer a pallet in the grow career, the rush's forklift traffic (every cage is put away from the sort hall
by forklift) standing between the staged cages and the van. The 1.12 estimate and the forecast weigh a hub's doors by
these figures (`WORKLOAD.hubLoadBase` 7.5, `hubLoadPerPallet` 4.4, `hubUnloadBase` 9.5; `loadMinutes()` and
`unloadMinutes()` in config/contracts.ts), the classic building keeps 6 and 3.5: the hub's player had signed about a
fifth more work than the classic building's on the lighter forklift figure, and its loading doors gave at the evening
peaks (vans in the stalls with their cages staged while the three doors took 20 to 45 minutes a load).

The second pass of the hub (the evening of the 23rd) took the forklifts out of the inbound flow: the sorters push each
cage from the chute bank to a holding row (the hub's storage, in place of racks). The audit on that hub (`sim:workload
grow,regional4 --seeds=2`, `.cache/hub/workload-hub3.json`): a sorter manages 8.4 cages a game hour in the grow career
and 6.2 at Regional, against 18.8 at the sort benches before (the walk to the row and back, about six seconds each way
with the rows built nearest the bank), so `CAPACITY.hubSorterPerHour` is 9 and a hub rosters a sorter crew two more than its
size (three at the unit, four at a warehouse and a distribution centre, `createInitialState.hubSorters`). The forklift
estimate counts no inbound move at a hub, and the 1.12 estimate gains a sorters' share at a hub (`Workload.sorters`:
the day's cages against the thinnest shift's crew at that pace), so the career player signs within what the crew can push. With cage trains (three a trip) the day-5 evening of grow seed 2
reads: bank never full over three game hours (28 % of samples before), the sorters' push walks 23–26 % of their time
(42–47 %), one of two idle a third of it. The holds at the doors are unchanged in kind: a load 10.4 + 3.3 a pallet in
the grow career (6 + 5.2 at Regional, where the pick from the deeper rows is the cost), a delivery 10.4 + 1.0.
