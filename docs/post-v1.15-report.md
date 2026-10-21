# Graphics Overhaul 2 and gameplay advice: report (post-1.15.0 pass)

Brief: "WareFlow v1.15 Graphics Overhaul 2 + Gameplay Enhancements, Claude Code master prompt" (21 October 2026).
Design notes for what was not built: `docs/post-v1.15-design-notes.md`. Status words as the brief asks: IMPLEMENTED,
TESTED, MEASURED, EXPERIMENT REVERTED, NOT RUN, REQUIRES OWNER. Every number below comes from a run on Andrew's PC on
21 October 2026; the runs are simulations played by the career check's model player, not people.

## A. Executive result

- **The loading bay now works like one.** Each door has a dock leveller whose lip swings onto the trailer floor as the
  door rolls up and drops as the trailer pulls away, shelter curtains that give as a trailer backs in, laminated
  bumpers and a bay lamp swung into the trailer once the door is open. The truck's own roller shutter goes up with the
  door, and its real pallets stand in the load space, coming off or going on one by one. All of it follows the game's
  dock and truck state and holds still on pause. IMPLEMENTED, TESTED; before/after in E.
- **The floor reads as real work.** Pallets of the same product look alike wherever they go and differ from others
  (boxes, wraps, timber cases, machinery on skids), part-used ones show fewer pieces, and each sits on a soft shade.
  Checkers hold a tablet and turn to scan the pallet a forklift brings; sorters scan, label and confirm in step with
  the sort; masts tilt back under a load. Racks carry location labels and load notices.
- **Weather and night show.** After rain the yard has puddles, wheel paths and patches; at night the warehouse has light
  pools over the aisles, staging, sort benches and chargers, and each worked door its lamp's pool.
- **The first Operations press no longer stalls** (52.6 ms frame → 18.5 ms): the two programs it compiled are warmed up
  front.
- **Service advice that is honest about money.** For the usual player, who waits breakdowns out, it says a service costs
  more than it saves, with the figures, and in 36 runs it booked nothing. For a player who pays $600 call-outs it names
  the forklift to book tonight; following it earned +$4.9k a run at grow with 3 services instead of blanket servicing's
  16. MEASURED (D1).
- **Off-peak and the Dock schedule tell the trade, not a promise.** Five ways of choosing off-peak clients were measured;
  none beat doing nothing reliably, so each client card shows the exact cost a day, the estimated relief and the jam it
  could move, and recommends nothing. The Dock schedule shows each move's unchanged deadline and the time it leaves,
  and says a long wait it expects comes true about one time in three (measured on 4,888 trucks). D2, D3.
- **The heat map explains itself.** Clicking a lane says whether it is still collecting, flowing or blocked, what is
  waiting on it, and which existing controls act on it. It stays a meter.
- **X1, researched as Andrew approved:** a split sorting area passed the gates and helped Regional sites but cost the
  grow career $4k a run, so it waits on his decision (D5).
- **Not done:** AO/SMAA, real (shadowed) lights at night, cloth curtains; nothing has been played by a person; nothing
  is pushed. With no advice followed, the 36-run suite is identical to 1.15.0 run for run, and 738 tests and 19/19
  acceptance checks pass.

## B. Checkout/provenance

| | |
| --- | --- |
| Repository | `C:\Users\andre\Documents\GitHub\wareflow-logistics-command` (GitHub `Amepps1994/wareflow-logistics-command`) |
| Worktree, branch | `.worktrees\master-1.15`, `claude/project-thread-77ez7w`, made fresh off main |
| Base | main `08100f5` (Merge PR #41, WareFlow 1.15.0), clean; package version 1.15.0 (no bump in this pass) |
| End | `e516d98` plus the report commit, local on the branch above; the X1 experiment on the local branch `x1-sort-split` (`2d2dd0f`) |
| Base checkout for comparisons | `.worktrees\master-1.15-base`, detached at `08100f5`, used only for before-shots, its `dist/` build and benchmarks; nothing edited there |
| Dirty-state protection | no other worktree touched; `C:\Games\WareFlow` not touched; node_modules copied from `.worktrees\master-1.14` (same lockfile), no install |
| Machine | Windows 11 Pro 26300, Intel Core Ultra 7 270K Plus (24 threads), 63 GB, NVIDIA RTX 5070 Ti and Intel Graphics |
| Tools | Node 26.11.1, npm 11.20.0 (npm.cmd/npx.cmd), Electron 44.7.0, three 0.186.1, Vite 8.3.4, React 19.3, PowerShell 7.6.7 |
| Push status | nothing pushed, no PR, no tag, no release; all commits are local on the branch above |

## C. Implementation matrix

| Milestone | Code path | Before (1.15.0) | Now | Kind | Tests | Status |
| --- | --- | --- | --- | --- | --- | --- |
| M0 baseline | `.cache/review-v115/baseline/` | | 717 tests, 19/19, 36-run gates pass, soak, traffic, smoke, six saves photographed on the base build | evidence | as listed | MEASURED |
| M1 dock levellers | `render/dockPose.ts`, `layers/warehouse.ts` (`buildDockGear`, `poseDockGear`, pits in the slab) | flat painted pad at each door | a pit with a hinged deck and a lip that swings onto the trailer floor as the door rolls up, and drops as the trailer's rear leaves the bumpers; laminated bumpers on plates | art driven by dock/truck state | `dockGear.test.ts` (7), `coplanar.test.ts` | IMPLEMENTED, TESTED |
| M1 shelters | `warehouse.ts` (`addCurtains`) | none | side and head curtains; side flaps press back as a trailer's rear enters the shelter | art | `dockGear.test.ts` | IMPLEMENTED, TESTED |
| M1 bay lamp | `warehouse.ts`, `dockPose.ts` (`lamp`, `lampLit`) | none | a lamp on a swing arm beside each door, swung into the trailer and lit once the door is fully open; a pool of light inside | art | `dockGear.test.ts`, `statusCues.test.ts` | IMPLEMENTED, TESTED |
| M1 open trucks | `models/vehicles.ts` (hollow `cargoBox`, `shutterGeometry`), `layers/vehicles.ts`, `layers/pallets.ts` (`truckCargoSpot`) | closed box; the load not shown | a lined load space with a rear frame; the roller shutter rolls up with the dock door; the truck's real pallets stand inside, two abreast, each in its slot as pallets come off or go on | art driven by truck state | `cargoPoses.test.ts`, `coplanar.test.ts` | IMPLEMENTED, TESTED |
| M2 cargo looks | `models/cargo.ts`, `data/products.ts`, `types/game.ts` (`LoadStyle` + machinery, fragile) | one look per load style | several looks per style chosen by the pallet's own variant (the same wherever it goes), part-used pallets show fewer pieces; machinery on skids, fragile goods in timber cases | art | `cargoPoses.test.ts` | IMPLEMENTED, TESTED |
| M2 pallet shade, rack labels | `layers/pallets.ts`, `textures.ts`, `warehouse.ts` | pallets float on the floor | a soft contact shade under each pallet (not under one on the forks); location labels on the beams, load notices on the rack ends, aisle names | art | `cargoPoses.test.ts`, `coplanar.test.ts` | IMPLEMENTED, TESTED |
| M2 worker poses | `layers/people.ts` (`workPose`, `turnTowards`) | checker scanner up or down; sorter scanner up or down | checker holds a tablet while a truck is docked and turns to scan the pallet a forklift handles at the door; sorter scans, labels and confirms in step with the sort timer | art driven by state | `cargoPoses.test.ts` | IMPLEMENTED, TESTED |
| M2 mast tilt | `render/forkliftPose.ts`, `models/vehicles.ts`, `layers/vehicles.ts`, `layers/pallets.ts` | mast upright | the mast tilts back 0.07 rad while carrying, eased in sim time (a pause holds it), and the pallet tilts with the forks | art | `cargoPoses.test.ts` | IMPLEMENTED, TESTED |
| M2 wet yard, night light | `render/yardWear.ts`, `geo.ts` (`wetDecalMaterial`), `textures.ts`, `nightLights.ts` (`setWetness`), `warehouse.ts` | dry yard always; night pools only outside | wheel paths and patches on the yard; puddles that show as the yard is wet (none under snow); high-bay light pools over aisles, staging, sort benches and chargers at night; outdoor pools stronger on a wet yard | art driven by weather/clock | `cargoPoses.test.ts`, `coplanar.test.ts` | IMPLEMENTED, TESTED |
| M3 service advice | `ui-model/serviceAdvice.ts`, `FleetSection.tsx`, `ForkliftPanel.tsx` | a Service button per forklift, no advice | one block over the forklift list and a line on each forklift's panel: no service for a player who waits breakdowns out (with what it would save paid); for one who pays call-outs, the forklift to book tonight with the call-outs it should save, one a night, never on a busy night; a Book button using the forklift's own command | gameplay (advice only) | `advice.test.ts` | IMPLEMENTED, TESTED, MEASURED (D1) |
| M4 off-peak advice | `ui-model/offPeakAdvice.ts`, `ContractsPanel.tsx` | "Ask for off-peak" with no figures | each client card: the exact cost a day, the model's estimate for the rush and the hours after it, the day's lates at the doors, "possible relief", "moves the wait" or "no clear benefit"; a confirmation naming the cost; no recommendation (D2) | gameplay (advice only) | `advice.test.ts` | IMPLEMENTED, TESTED, MEASURED (D2) |
| M4 Dock schedule trust | `ui-model/schedule.ts`, `SchedulePanel.tsx`, `systems/doorTimeline.ts` (`planSpread` options) | "Likely saves N" and a list of truck labels | each move with its arrival now and after, unchanged deadline, time left after its door time (tight flagged); why a move would not help; the timeline's measured hit rate in words; the careful planner tried and not adopted (D3) | gameplay (advice only) | `advice.test.ts`, `appointments.test.ts` | IMPLEMENTED, TESTED, MEASURED (D3) |
| M4 day report | `ui-model/dayReport.ts`, `LeftStack.tsx` | | "Your choices": the day's services and faults caught, off-peak clients and their cost, Dock schedule moves, each worded as an observation, not a controlled result | gameplay (report) | `advice.test.ts` | IMPLEMENTED, TESTED |
| M5 heat map cause | `ui-model/trafficCause.ts`, `TrafficSection.tsx` | rows with figures; a click frames the zone | a click opens the zone's cause: still collecting, quiet, flowing or blocked; the jobs waiting on it now; the existing controls that act on that kind of lane (with the page to find them) and what they cannot do. Passive: no rule changed | gameplay (advice only) | `advice.test.ts`, `heatmap.test.ts` | IMPLEMENTED, TESTED |
| M6 first-press stall | `render/WorldRenderer.ts` (`warmUp`), `markers.ts`, `warehouse.ts` (`roofFadeMat`) | 52.6 ms frame on the first Operations press (two programs compiled then) | 18.5 ms; no program compiled on any of six presses | technical | world-shots `--hitch` | IMPLEMENTED, MEASURED |
| M6 AO/SMAA | | | not built (design note X5) | | | NOT RUN |
| X1 split sorting area | branch `x1-sort-split` (`2d2dd0f`): `siteLayout.ts`, `navGraph.ts`, `taskSystem.ts`, `helpers.ts`, `conveyorSystem.ts`, `capacityForecast.ts`, labels | one sorting lane, one entry | an east entry by docks 4–5 so its halves take a forklift each; behind a switch, off in the game | gameplay (layout) | 36-run suite with `--experiment=sort-split` | EXPERIMENT, REQUIRES OWNER (D5) |
| Tooling | `scripts/world-shots.mjs` (`--set=bay|ui`, `--size`, `--scale`, `--root`, `--clip`, `--hitch`), `scripts/peaks.ts` (`save --busy`, players below), `scripts/desktop-bench.mjs` (`--dist`, `--click`) | | as listed | tooling | used in E–G | IMPLEMENTED |

## D. Gameplay results

All runs are the 36-run suite (`npm.cmd run sim:peaks -- all`): grow 12 seeds × 120 h, grow-reload 6 × 120 h (a save
and reload mid-run), grown 6 × 96 h, Regional 4 and the staged Regional 10 stress 6 × 72 h each, played by the career
check's model player. Each policy is paired seed by seed against the same runs with no policy (the base, identical to
1.15.0's, H). Medians are of the paired differences; "worst seed" is the policy's worst single run against its own base
run; "more net" counts seeds where the policy ended with more money. These are simulations of one scripted player, not
people: a person who reacts to the advice differently will see different results, and none of this is a playtest.

### D1. Forklift service advice (M3)

**What a service buys, from the game's own rules** (`config/maintenance.ts`, `systems/eventSystem.ts`): breakdowns come
from the decision stream at about a quarter of one a game hour per site whatever the fleet (measured in the base runs:
grow 30 in 120 h, grown 23.5 in 96 h, Regional 4 19 and Regional 10 20.5 in 72 h), and fall on a forklift that is
free at the time (not carrying or charging), picked at random. Hours worked do not make a forklift likelier to break,
so there is no wear to rank by; the advice says so instead of inventing a usage score. A breakdown waited out (the
decision's free default) stops the forklift for 15 game minutes; paid for, it costs a $600 call-out and 2 minutes. A
service costs $250 at night and 40 minutes off the floor, and catches half the faults that fall on that forklift for
two days. So for a player who waits breakdowns out, a service costs more forklift time than it saves on any fleet
above two; for one who pays call-outs, it can pay.

**Players who wait breakdowns out** (the career player's default; base = 1.15.0's runs):

| Policy | Site | Δ net (median, worst seed) | Δ on time | Δ reputation | collapses | more net | services / fees / caught | call-outs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| every forklift, every night | grow (12) | −3,452 (−11,547) | −0.9 | +0.8 | 1 → 0 | 2/12 | 17.0 / $4,250 / 14.5 | 0 |
| every forklift, every night | grow-reload (6) | −5,894 (−11,547) | +2.6 | +2.3 | 0 → 0 | 0/6 | 17.0 / $4,250 / 13.5 | 0 |
| every forklift, every night | grown (6) | −19,189 (−23,647) | +1.8 | +8.1 | 2 → 1 | 1/6 | 14.0 / $3,500 / 11.0 | 0 |
| every forklift, every night | regional10 (6) | −6,355 (−8,707) | −0.9 | +0.4 | 6 → 6 | 1/6 | 20.0 / $5,000 / 11.0 | 0 |
| every forklift, every night | regional4 (6) | −792 (−2,553) | +0.9 | +2.6 | 2 → 2 | 2/6 | 8.0 / $2,000 / 8.5 | 0 |
| first rules, booked 21:00 | grow (12) | −127 (−11,030) | 0.0 | 0.0 | 1 → 1 | 1/12 | 1.5 / $375 / 2.0 | 0 |
| first rules, booked 21:00 | grow-reload (6) | 0 (−5,241) | +0.8 | +1.1 | 0 → 0 | 1/6 | 0.5 / $125 / 1.0 | 0 |
| first rules, booked 21:00 | grown (6) | −14,610 (−16,963) | −5.4 | −9.9 | 2 → 5 | 0/6 | 7.0 / $1,750 / 4.5 | 0 |
| first rules, booked 21:00 | regional10 (6) | 0 (0) | 0.0 | 0.0 | 6 → 6 | 0/6 | 0 | 0 |
| first rules, booked 21:00 | regional4 (6) | 0 (0) | 0.0 | 0.0 | 2 → 2 | 0/6 | 0 | 0 |
| first rules, booked 00:00 | grow (12) | 0 (−11,423) | 0.0 | 0.0 | 1 → 2 | 2/12 | 0.5 / $125 / 0.0 | 0 |
| first rules, booked 00:00 | grow-reload (6) | 0 (−11,423) | 0.0 | 0.0 | 0 → 1 | 0/6 | 0 | 0 |
| first rules, booked 00:00 | grown (6) | −5,640 (−28,029) | −1.8 | −8.2 | 2 → 3 | 1/6 | 12.0 / $3,000 / 3.0 | 0 |
| first rules, booked 00:00 | regional10 (6) | 0 (0) | 0.0 | 0.0 | 6 → 6 | 0/6 | 0 | 0 |
| first rules, booked 00:00 | regional4 (6) | 0 (0) | 0.0 | 0.0 | 2 → 2 | 0/6 | 0 | 0 |
| busiest forklift at 10:00, now | grow (12) | −10,342 (−21,076) | 0.0 | −2.6 | 1 → 2 | 1/12 | 15.5 / $6,200 / 11.5 | 0 |
| busiest forklift at 10:00, now | grow-reload (6) | −10,442 (−21,076) | −0.8 | −3.1 | 0 → 1 | 0/6 | 15.0 / $6,000 / 11.0 | 0 |
| busiest forklift at 10:00, now | grown (6) | −13,079 (−22,532) | +1.0 | 0.0 | 2 → 2 | 1/6 | 14.0 / $5,600 / 10.0 | 0 |
| busiest forklift at 10:00, now | regional10 (6) | −13,560 (−19,829) | −1.8 | −0.6 | 6 → 6 | 0/6 | 17.5 / $7,000 / 8.5 | 0 |
| busiest forklift at 10:00, now | regional4 (6) | −4,588 (−8,662) | 0.0 | −14.5 | 2 → 2 | 2/6 | 7.0 / $2,800 / 7.5 | 0 |

Every way of servicing lost money: every forklift every night (the brief's reference, −$3.5k at grow, −$19.2k at
grown), the busiest forklift serviced at 10:00 at the day rate, and the first version of this advice, which booked a
service when the fleet would be stretched at the rush with one forklift down. That first version cost the grown site
reputation and collapses (2 → 5 at 21:00, 2 → 3 at midnight) because grown's nights are busy too. It is not shipped.

**Players who pay call-outs** (`--callouts=pay`: the player pays the $600 for every breakdown; base = the same player
with no services, which itself ends about $18k–25k a run poorer at grow than the default player):

| Policy | Site | Δ net (median, worst seed) | Δ on time | Δ reputation | collapses | more net | services / fees / caught | call-outs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| every forklift, every night | grow (12) | +4,128 (−5,175) | −2.7 | −3.4 | 0 → 0 | 10/12 | 16.0 / $4,000 / 13.5 | 18 |
| every forklift, every night | grow-reload (6) | +4,539 (−2,065) | 0.0 | +0.5 | 0 → 0 | 5/6 | 16.0 / $4,000 / 12.5 | 21 |
| every forklift, every night | grown (6) | −3,857 (−10,890) | +4.4 | +0.4 | 0 → 1 | 2/6 | 15.0 / $3,750 / 11.0 | 17 |
| every forklift, every night | regional10 (6) | −4,037 (−10,801) | −5.3 | −0.7 | 6 → 6 | 1/6 | 20.0 / $5,000 / 9.0 | 12 |
| every forklift, every night | regional4 (6) | +2,289 (−7,499) | −4.5 | −10.0 | 0 → 1 | 3/6 | 8.0 / $2,000 / 10.5 | 12 |
| advice, before the fixes below | grow (12) | +4,387 (−8,996) | 0.0 | −0.8 | 0 → 1 | 9/12 | 6.0 / $1,500 / 6.0 | 26 |
| advice, before the fixes below | grow-reload (6) | +4,872 (−2,691) | −1.8 | −1.5 | 0 → 1 | 5/6 | 6.5 / $1,625 / 5.5 | 28 |
| advice, before the fixes below | grown (6) | −1,332 (−15,681) | +7.1 | +9.6 | 0 → 2 | 1/6 | 3.0 / $750 / 2.0 | 23 |
| advice, before the fixes below | regional10 (6) | 0 (0) | 0.0 | 0.0 | 6 → 6 | 0/6 | 0 | 20 |
| advice, before the fixes below | regional4 (6) | +818 (−2,434) | 0.0 | +1.3 | 0 → 0 | 4/6 | 3.0 / $750 / 2.5 | 16 |
| advice, as shipped | grow (12) | +4,912 (−6,339) | +0.9 | +0.4 | 0 → 0 | 9/12 | 3.0 / $750 / 4.5 | 26 |
| advice, as shipped | grow-reload (6) | +5,498 (−6,335) | +1.8 | +2.0 | 0 → 0 | 5/6 | 3.0 / $750 / 5.0 | 27 |
| advice, as shipped | grown (6) | −42 (−16,979) | 0.0 | 0.0 | 0 → 2 | 1/6 | 1.0 / $250 / 0.5 | 23 |
| advice, as shipped | regional10 (6) | 0 (0) | 0.0 | 0.0 | 6 → 6 | 0/6 | 0 | 20 |
| advice, as shipped | regional4 (6) | +818 (−2,434) | 0.0 | +1.3 | 0 → 0 | 4/6 | 3.0 / $750 / 2.5 | 16 |

For a player who pays call-outs, servicing every forklift every night pays at grow (+$4.1k, 10 of 12 seeds) but not at
grown (−$3.9k) or Regional 10 (−$4.0k, on time −5.3). The advice as shipped earns as much or more with far fewer
services: +$4.9k at grow (9 of 12 seeds, 3 services a run against 16), +$5.5k on reload, +$0.8k at Regional 4 (4 of 6),
and none at Regional 10. At grown it booked one service a run and the runs split both ways (two seeds' on time rose
to 98 %, two collapsed): one 40-minute service is enough to send a site that close to its limit down a different path,
so six seeds cannot separate the advice's effect from that sensitivity there.

**The estimate against what happened.** With the advice followed by the call-out player, the faults it expected its
bookings to catch were 89.1 against 98 caught: training seeds (first half of each site's seeds) 42.5 expected, 47
caught; held-out seeds 46.6 expected, 51 caught. The even-share rate first over-estimated (0.83 and 0.78 of it came true,
training and held-out) because a fault never falls on a forklift that is carrying; the shipped estimate takes 0.8 of
it (`ADVICE.faultShare`) and now under-estimates by about a tenth. Per site, expected → caught: grow 40.2 → 50,
grow-reload 23.0 → 28, grown 5.5 → 4, Regional 4 20.4 → 16.

**What shipped** (`ui-model/serviceAdvice.ts`, the Fleet list and each forklift's panel):

- **No service needed** when there is one forklift (a fault never stops a site's last free forklift), no work, every
  forklift covered, and above all for a player who waits breakdowns out: "A service on FL-03 costs $250 and 40 minutes
  off the floor and would save about 12 minutes of stops over two days (an estimate), so it costs more than it saves.
  If you paid $600 call-outs, it would save about $480." (the grow save, six forklifts) Whether the player pays call-outs is read from the ledger's
  recent "Repair FL-…" lines.
- **Not tonight** when the night shift would be 80 %+ busy with one forklift off.
- **Book FL-03 for tonight** (or "worth weighing") for a player who pays call-outs, when the call-outs it should save
  come to twice the fee (1.2 times to weigh), with the reason in figures and the forklift next in line for the night
  after. One a night (two on a fleet of six or more), counting a service done earlier the same night; the forklift with
  the least cover first, then a free one. Never "now" (the advice books the night rate; the forklift's own Service now
  button stays, with its own checks).
- The button is the forklift's own "Service tonight" command, which checks again before it books. Each forklift's
  panel says where it stands: covered for N hours, booked, in service, advised or not first in line.
- Two caveats under the advice: faults come at random (two days may bring none, or several), and it leaves out what a
  stop costs on the day.

**Doing nothing, measured.** For the default player (who waits breakdowns out) the advice as shipped, followed with or
without its "worth weighing" bookings, booked no service in any of the 36 runs, and all 36 ended identical to the
base: the correct advice there is "no service needed", and the runs show it costs nothing to give.

**Advise against weigh.** For the call-out player, also booking what the advice calls worth weighing added services
for less return, as the thresholds intend:

| Policy | Site | Δ net (median, worst seed) | Δ on time | Δ reputation | collapses | more net | services / fees / caught | call-outs |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| advice and worth-weighing | grow (12) | +2,694 (−8,996) | 0.0 | −1.5 | 0 → 1 | 8/12 | 7.0 / $1,750 / 6.0 | 26 |
| advice and worth-weighing | grow-reload (6) | +2,694 (−2,691) | −1.8 | −1.5 | 0 → 1 | 5/6 | 7.0 / $1,750 / 5.5 | 28 |
| advice and worth-weighing | grown (6) | −3,996 (−15,681) | +4.5 | +1.5 | 0 → 2 | 1/6 | 6.0 / $1,500 / 2.5 | 23 |
| advice and worth-weighing | regional10 (6) | 0 (0) | 0.0 | 0.0 | 6 → 6 | 0/6 | 0 | 20 |
| advice and worth-weighing | regional4 (6) | +818 (−2,434) | 0.0 | +1.3 | 0 → 0 | 4/6 | 3.0 / $750 / 2.5 | 16 |

**Dominated recommendations ruled out** (TESTED in `advice.test.ts`): never a forklift already booked, in service or
covered for 24 hours or more; never the whole fleet (one a night, two from six forklifts, counting one done earlier
that night); never "now"; never when the fee would leave less than $4,000; never with one forklift.

### D2. Off-peak advice (M4)

Five ways of choosing clients for off-peak deliveries (each asks one client a day at 23:00 at most, except "every
client"):

| Policy | Site | Δ net (median, worst seed) | Δ on time | Δ reputation | collapses | more net |
| --- | --- | --- | --- | --- | --- | --- |
| every client | grow (12) | −6,536 (−17,822) | +2.6 | +2.5 | 1 → 1 | 2/12 |
| every client | grow-reload (6) | −9,065 (−13,259) | +2.6 | −0.5 | 0 → 0 | 0/6 |
| every client | grown (6) | −11,779 (−20,901) | +0.9 | +5.4 | 2 → 0 | 0/6 |
| every client | regional10 (6) | +106 (−24,220) | −3.6 | +2.0 | 6 → 6 | 3/6 |
| every client | regional4 (6) | +60 (−7,156) | +0.9 | +2.4 | 2 → 0 | 3/6 |
| costliest first | grow (12) | −3,966 (−10,840) | +1.7 | +0.1 | 1 → 0 | 3/12 |
| costliest first | grow-reload (6) | −6,534 (−10,840) | +1.7 | +0.2 | 0 → 0 | 1/6 |
| costliest first | grown (6) | −7,374 (−25,452) | +5.3 | +10.1 | 2 → 2 | 1/6 |
| costliest first | regional10 (6) | −6,300 (−23,266) | −3.6 | +1.9 | 6 → 6 | 2/6 |
| costliest first | regional4 (6) | +1,311 (−3,521) | +1.8 | +1.8 | 2 → 0 | 4/6 |
| model's pick, first rules | grow (12) | 0 (−33) | 0.0 | 0.0 | 1 → 1 | 0/12 |
| model's pick, first rules | grow-reload (6) | 0 (−33) | 0.0 | 0.0 | 0 → 0 | 0/6 |
| model's pick, first rules | grown (6) | −3,087 (−10,030) | −1.8 | +0.5 | 2 → 1 | 3/6 |
| model's pick, first rules | regional10 (6) | 0 (−39,280) | 0.0 | 0.0 | 6 → 6 | 0/6 |
| model's pick, first rules | regional4 (6) | 0 (0) | 0.0 | 0.0 | 2 → 2 | 0/6 |
| lates at the doors | grow (12) | −205 (−21,601) | +3.5 | +1.0 | 1 → 1 | 6/12 |
| lates at the doors | grow-reload (6) | −3,194 (−9,312) | +4.5 | +1.5 | 0 → 0 | 2/6 |
| lates at the doors | grown (6) | −8,135 (−58,879) | +0.8 | −12.8 | 2 → 3 | 1/6 |
| lates at the doors | regional10 (6) | −4,890 (−12,280) | −3.5 | −0.4 | 6 → 6 | 2/6 |
| lates at the doors | regional4 (6) | 0 (−8,598) | 0.0 | +0.0 | 2 → 0 | 2/6 |
| model's pick, as shipped | grow (12) | 0 (−33) | 0.0 | 0.0 | 1 → 1 | 0/12 |
| model's pick, as shipped | grow-reload (6) | 0 (−33) | 0.0 | 0.0 | 0 → 0 | 0/6 |
| model's pick, as shipped | grown (6) | −2,006 (−62,978) | −6.3 | −9.8 | 2 → 2 | 3/6 |
| model's pick, as shipped | regional10 (6) | 0 (−39,280) | 0.0 | 0.0 | 6 → 6 | 0/6 |
| model's pick, as shipped | regional4 (6) | 0 (0) | 0.0 | 0.0 | 2 → 2 | 0/6 |

- **Every client off-peak** (the 1.15 reference): it bought on-time deliveries and fewer collapses with income: net
  −$6.5k a run at grow and −$11.8k at grown, as the brief says; Regional 10's on time fell 3.6 points.
- **The costliest client first** (meant as the poor choice) turned out no worse than "every client": it lost less money
  and raised grown's reputation most (+10.1), and it ended both Regional 4 collapses.
- **The model's pick** (the per-client door and forklift estimate, first rules and as shipped with the check on the
  forklifts' hours after the rush) asked nobody at grow or Regional 4: the model saw short door waits and forklifts
  with room, which was right for net (identical runs) but missed the Regional 4 collapses the other policies ended. At
  grown it asked in every seed with mixed results (3 of 6 seeds richer, reputation −9.8 median as shipped, one seed
  −$63k), and at Regional 10 it asked once, in seed 99, which then lost a client and $39k.
- **The site's own lates at the doors** (asks while 3+ shipments a day are late for want of a door or a forklift) raised
  on time at grow (+3.5) and grow-reload (+4.5) at a small net cost, but at grown it set off two extra collapses and
  lost $58.9k in one seed.

**What shipped.** No rule improved on doing nothing reliably, so the advice does not recommend (the brief's stop-go:
"implement safe qualitative guidance and report why"). Each client card shows the exact cost a day (the 5 % on its
delivered pallets, from `dailyValue`, TESTED to the cent), the model's estimates for the rush and the hours after it
(deliveries an hour, a delivery's door wait, the forklifts' load) marked as estimates, and one line: "Possible
relief", "It moves the wait (or the forklifts' busy hour) rather than taking it away", "No clear benefit", or "Off-peak"
for a client already off. When the site had 3+ shipments late today for want of a door or a forklift (not for stock,
picking or sorting), a card that sends its share of the rush says so and leaves it as "your call". The tab's summary
names the clients with the most relief for the money "by the estimate" and calls it a trade, not a fix. Asking still
goes through the existing "Ask for off-peak" button, with a confirmation naming the daily cost, from the next midnight.
A case where off-peak is not recommended: grow and Regional 4 (calm doors). A case where it helps one direction only:
deliveries leave the rush and orders keep it, which the card's figures show (deliveries an hour at the rush fall; the
orders' trucks stay).

### D3. Dock schedule: trust (M4)

**Calibration of the door timeline as shipped** (`scripts/appointment-audit.ts grow,grown,regional4,regional10
--seeds=6 --hours=72`: 4,888 trucks, each predicted on booking and timed at the door; the timeline's shipped variant,
the clients' next bookings counted and door times × 1.3; tool `tools/appt-calib.mjs`):

| Trucks | n | mean predicted / actual wait (min) | MAE | bias | corr | ≥5 min: precision / recall | ≥10 | ≥15 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| all | 4,888 | 1.3 / 1.4 | 1.5 | −0.1 | 0.49 | 43 % / 58 % (273 false alarms) | 37 % / 46 % | 29 % / 32 % (83 false alarms) |
| training seeds (first half) | 2,434 | 1.4 / 1.4 | 1.6 | 0.0 | 0.51 | 44 % / 60 % | 35 % / 46 % | 24 % / 28 % |
| held-out seeds | 2,454 | 1.2 / 1.4 | 1.5 | −0.2 | 0.48 | 41 % / 57 % | 40 % / 46 % | 34 % / 36 % |
| grow (van unit to grown unit) | 1,625 | 2.5 / 1.5 | 2.0 | +1.0 | 0.58 | 36 % / 67 % | 28 % / 58 % | 21 % / 52 % |
| grown | 1,546 | 1.2 / 1.3 | 1.2 | 0.0 | 0.64 | 53 % / 66 % | 46 % / 51 % | 30 % / 26 % |
| Regional 4 | 641 | 0.0 / 0.6 | 0.6 | −0.6 | 0.26 | 0 % / 0 % (1 predicted) | – | – (none real) |
| Regional 10 (staged stress) | 1,076 | 0.4 / 1.9 | 1.7 | −1.5 | 0.55 | 71 % / 30 % | 72 % / 25 % | 82 % / 22 % |

Most yard waits are short (106 of 4,888 trucks waited 15+ minutes), so a long wait the schedule expects comes true
about one time in three, and the held-out seeds match the training ones (no tuning to the sample). The small sites
over-predict and Regional 10 under-predicts (its waits come from the sorting lock and the cross aisle, which the
timeline cannot see). The Dock schedule now says this in words: "a long one the schedule expects comes true only now
and then (about one in three in test games)".

**What the plan shows now.** "Spread arrivals" lists each move: its arrival now and after, its deadline (unchanged),
and the minutes it leaves after its door time, flagged "tight, a slow door could still make it late" under 15. The
saving reads "could save about N truck-minutes of yard waiting, if the estimate is right". A truck whose order is short
of stock, whose doors are all shut for a fault, or whose delivery waits for a backed-up sorting area says that a new
slot would not help. Paid moves still need their own button ("Spread with fees · $N", not refunded on undo).

**Fewer, bigger moves: tried, not adopted.** The model player presses "Spread arrivals" every 5 game minutes with
the planner as shipped, or with a careful one (`planSpread` options `minGain: 10, laterMargin: 15`: a move must save
twice as much, and a later slot must leave 15 minutes more; `--planner=strict`):

| Policy | Site | Δ net (median, worst seed) | Δ on time | Δ reputation | collapses | more net |
| --- | --- | --- | --- | --- | --- | --- |
| spread, as shipped | grow (12) | −5,176 (−12,307) | −0.1 | +0.3 | 1 → 0 | 3/12 |
| spread, as shipped | grow-reload (6) | −5,176 (−12,307) | −0.1 | +0.3 | 0 → 0 | 1/6 |
| spread, as shipped | grown (6) | −8,420 (−20,415) | −0.9 | +11.4 | 2 → 2 | 2/6 |
| spread, as shipped | regional10 (6) | 0 (−2,218) | 0.0 | 0.0 | 6 → 6 | 0/6 |
| spread, as shipped | regional4 (6) | 0 (0) | 0.0 | 0.0 | 2 → 2 | 0/6 |
| spread, careful | grow (12) | −2,123 (−28,374) | +1.7 | −1.3 | 1 → 3 | 5/12 |
| spread, careful | grow-reload (6) | −2,123 (−9,026) | +1.8 | −1.7 | 0 → 2 | 2/6 |
| spread, careful | grown (6) | −6,515 (−12,886) | −0.9 | +0.3 | 2 → 1 | 1/6 |
| spread, careful | regional10 (6) | 0 (0) | 0.0 | 0.0 | 6 → 6 | 0/6 |
| spread, careful | regional4 (6) | 0 (0) | 0.0 | 0.0 | 2 → 2 | 0/6 |

Moves a run (median): grow 10 → 5.5, grown 3 → 1.5, none at Regional; no fees (the free changes sufficed). Reputation
lost to trucks queued on the road, against no spreading: as shipped +6.6 points kept at grow, careful +2.4; lost to
lateness: as shipped 1.5 points fewer, careful 21 more at grow and 34.5 more on reload. The careful planner lost less money
but kept fewer trucks off the road, let more shipments run late at grow and had more collapses there (1 → 3), so
the planner's defaults are unchanged; the options stay in `planSpread` for the audit. As in 1.14, spreading mostly
keeps trucks off the public road; it does not raise throughput, and the page now says how often a long wait it
expects comes true.

### D4. Heat map cause panel (M5)

Pure and passive: it reads the traffic record and the jobs waiting now, changes no rule, and the 36-run suite does
not open it. TESTED: a record minutes old says "still collecting" (never all clear); a busy lane with nobody waiting
is "flowing"; a lane queueing forklifts or holding jobs is "blocked", and for a one-forklift lane the panel says
another forklift would only join the queue; a door lane held by an order waiting for stock points at stock, not doors.
Each action names the page where the control is (Overview → Storage, Upgrades, Staff, Dock schedule, Contracts).

### D5. X1 research: a split sorting area (Andrew's "Yes", 21 Oct)

Asked in the thread and approved as research on its own patch. The 1.14 attempt put a second sorting lane at the
far east end, and every trip to it ran the whole cross aisle. This one adds no lane and moves no trip east: the
existing sort lane is cut in two, and its east half gets its own entry from the cross aisle at x −7.6, between the
conveyor doors (docks 4 and 5) and the cold room, in place of a parking spot. Two forklifts can then work the sorting
area at once. Deliveries and conveyor cages prefer the half with no forklift in it or queueing for it, and the
capacity forecast counts two lanes. It is behind a switch that is off in the game (`SORT_SPLIT.on`,
`sim:peaks --experiment=sort-split`), on the local branch `x1-sort-split` (commit `2d2dd0f`, patch
`x1/experiment-sort-split.patch`), not merged into this pass's branch. It has no renderer, save or upgrade work.

36-run suite with the split, against the final code's base runs (gates **passed**; 0 invariant, orphan or economy
faults; reloads identical):

| Policy | Site | Δ net (median, worst seed) | Δ on time | Δ reputation | collapses | more net |
| --- | --- | --- | --- | --- | --- | --- |
| split sorting area | grow (12) | −3,955 (−16,185) | −1.8 | −2.1 | 1 → 1 | 5/12 |
| split sorting area | grow-reload (6) | −5,889 (−9,652) | −0.0 | −1.9 | 0 → 0 | 2/6 |
| split sorting area | grown (6) | 0 (0) | 0.0 | 0.0 | 2 → 2 | 0/6 |
| split sorting area | regional10 (6) | +993 (−15,022) | −0.9 | −0.6 | 6 → 6 | 4/6 |
| split sorting area | regional4 (6) | +3,940 (−393) | +0.9 | +4.9 | 2 → 0 | 5/6 |

The grown scenario never buys the sorting area, so its runs are identical. Where the sorting area is the limit it
helped: Regional 4's two collapses went away, with +$3.9k net in 5 of 6 seeds and dwell p95 47.3 → 44.8 game min.
Regional 10's dwell p95 fell 88.6 → 79.4 and penalties fell $33.8k → $29.4k a run (net +$1k, 4 of 6 seeds). At grow,
where the van unit buys the sorting area late and its lane is seldom the limit, it cost $4.0k a run (5 of 12 seeds
richer) and 21.5 shipments; I have not diagnosed why (candidates: the lost parking spot, and a locked lane mouth 1.6 m
from dock 5's).

**Status: EXPERIMENT, REQUIRES OWNER.** It passes the gates but does not help everywhere, so it should not be a silent
layout change. If Andrew wants it, the shape I would build is an upgrade ("Second sorting entry") offered once a site
has the sorting area and 4+ docks, with the floor paint and parking row redrawn, a save migration for a forklift
standing in the east half at load, and the 36-run suite and a Regional 10 trace again.

### D6. Doing nothing changes nothing

With no advice followed, the suite's 36 runs are identical to 1.15.0's line for line (H): the advice modules draw no
random number and change no state (`advice.test.ts` compares the whole state, its random stream included, before
and after reading each one twice).


## E. Graphics before/after

All pairs are the same save, camera, game hour and weather, RTX 5070 Ti at High, 1920×1080, HUD hidden, BASE = the
1.15.0 build in `.worktrees\master-1.15-base`, MODIFIED = this branch. The saves are the career check's model player's
own games (`scripts/peaks.ts save … --busy=N`, played on to a moment with N trucks at the doors and a forklift
carrying), not a person's, plus the bench save with loads on the conveyors.

| Save | Source | Moment |
| --- | --- | --- |
| `sf-van.json` | grow seed 1, day 1 | 11:43, the van unit |
| `sf-grow.json` | grow seed 1, day 4 | 10:11, the grown unit, 2 trucks at doors |
| `sf-grown.json` | grown seed 7, day 2 | 10:00, Southfield grown, 2 trucks at doors |
| `r4.json` | regional4 seed 20481, day 2 | 13:00, Regional with 4 forklifts |
| `r10.json` | regional10 seed 20481, day 2 | 18:10, the staged Regional 10 stress, 3 trucks at doors |
| `conveyor.json` | `bench-save.ts … conveyor` | day 2, five loads on the conveyors |

Each save has 16 views (`--set=bay`): day with roof lifted and with roof on, rain, dusk after rain, night, night rain,
the dock close-up, an empty door, the doors from inside, a selected door, a forklift at work, the Operations view
(day, rain, night), the default camera and an overview; plus 1280×720 and 1536×864 at 125 % sets of four.

The contact sheet `contact-sheet.jpg` stacks eight pairs. What changed, at normal zoom and close up:

- **The doors (pairs 1, 2, 6).** Before, a door was a flat painted pad and a closed box backed onto a wall. Now each
  door has its leveller pit with the deck and lip bridging onto the trailer floor, black shelter curtains around the
  trailer's rear, a bay lamp swung into the trailer and, through the open shutter, the truck's own pallets in their
  slots. From inside (pair 2) the open trailers read as load spaces being worked. At the default zoom the levellers
  and lamps are small but the open, lit trailers and the curtains carry.
- **Night (pairs 3, 5).** Before, the floor went uniformly dark under a lifted roof. Now light pools sit over the
  aisles, the cross aisle, staging, the sort benches and the chargers, and each worked door has its lamp's pool.
- **Rain and after (pairs 4, 7).** Before, the yard stayed dry-looking. Now there are wheel paths, patched asphalt and
  puddles that brighten with the wet and fade as the yard dries; the outdoor pools strengthen on a wet yard.
- **Cargo.** Mixed looks (several boxes and wraps per style, machinery on skids, timber cases), part-used pallets with
  fewer pieces, and a contact shade under each pallet.
- **Deficiencies.** At the overview zoom the levellers and rack labels are a few pixels; the curtains are flat panels
  (no cloth folds); puddles are decals and reflect nothing; the night pools are additive quads, not lights, so
  pallets and people are not lit by them. The shots of the regional saves are from staged runs.

The reference picture (project files, briefs/v1.13-master) was used as a style target only; no comparison against it
is claimed.

## F. Motion/state proof

| What moves | Driven by | Pause | 1x/8x | Reduced motion |
| --- | --- | --- | --- | --- |
| Leveller deck and lip | `dockPose(dock, truck, rearGap)`: the truck's status, its rear's distance from the bumpers and the door's open fraction | holds (pure function of state) | same pose for the same state | unchanged (state, not decoration) |
| Shelter curtains | the trailer's rear within the shelter's depth | holds | same | unchanged |
| Bay lamp | swung out with the door, lit once it is fully open | holds | same | unchanged |
| Truck shutter, load inside | the truck's `doors` fraction and its pallets (`truckCargoSpot`) | holds | same | unchanged |
| Checker and sorter poses | `workPose(s, m)`: a docked truck at their door, a forklift handling a pallet there, the sort timer | holds | same | unchanged |
| Mast tilt | `MastTilts.advance(f, s.time)`, eased in sim time | holds (sim time stops) | the same tilt at the same sim time | unchanged |
| Puddles, night pools | the weather's wetness, the clock | holds | same | unchanged |

Tests: `dockGear.test.ts` (7: stowed when free/expected/faulty; curtains press as the trailer reverses in; lip
swings out with the door; no bridge left behind a departing trailer; lip stays on a truck held at a faulty door; rear
in line with its door; the pose holds however many frames pass) and `cargoPoses.test.ts` (6). Captures: two clips of a
real unload on `sf-grown.json`, 24 frames 250 ms apart from the running game (`--clip=24 --every=250`):
`clips/sf-grown-bay-close.mp4` and `clips/sf-grown-bay-inside.mp4`, with frame sheets. Reproduce:
`node scripts/world-shots.mjs <out> --save=.cache\review-v115\saves\sf-grown.json --set=bay --only=bay-close,bay-inside --clip=24 --every=250`.

## G. Performance

All MEASURED on Andrew's desktop (B), the same bench save for both builds (`bench/bench-save.json`, from
`scripts/bench-save.ts`: day 2, 4 forklifts, 54 pallets, two trucks), both builds timed by this branch's harness
(`desktop-bench.mjs --dist=…`), uncapped, 8 s warm-up then 10 s per tier, Windows scaling 150 %. "Heat map on" clicks
the camera bar's flame once the game is on screen (`--click=…`; the bench records that the button was found), which
also lifts the roof into the Operations view. Intel runs use `-- --force_low_power_gpu` (low-latency Auto is on, as
the game sets it for Intel).

| GPU | heat map | tier | 1.15.0: fps / p95 / p99 ms | this branch: fps / p95 / p99 ms | canvas |
| --- | --- | --- | --- | --- | --- |
| RTX 5070 Ti | off | ultra | 930.3 / 1.8 / 2.5 | 871.1 / 1.7 / 2.2 | 3819×1993 |
| RTX 5070 Ti | off | high | 999.8 / 1.5 / 2.0 | 927.1 / 1.4 / 1.9 | 3819×1993 |
| RTX 5070 Ti | off | balanced | 1042.4 / 1.2 / 1.5 | 960.2 / 1.3 / 1.8 | 3182×1661 |
| RTX 5070 Ti | off | low | 1478.4 / 0.9 / 1.1 | 1376.7 / 0.9 / 1.2 | 2546×1329 |
| RTX 5070 Ti | on  | ultra | 811.8 / 1.9 / 9.7 | 709.1 / 2.7 / 4.0 | 3819×1993 |
| RTX 5070 Ti | on  | high | 844.7 / 1.8 / 9.3 | 737.0 / 2.5 / 4.0 | 3819×1993 |
| RTX 5070 Ti | on  | balanced | 1104.8 / 1.3 / 3.6 | 959.9 / 1.8 / 3.0 | 3182×1661 |
| RTX 5070 Ti | on  | low | 1651.9 / 0.8 / 1.0 | 1526.9 / 0.8 / 1.1 | 2546×1329 |
| Intel Graphics | off | ultra | 48.1 / 22.6 / 27.6 | 47.0 / 25.9 / 28.9 | 3819×1993 |
| Intel Graphics | off | high | 50.0 / 21.8 / 27.3 | 48.7 / 24.6 / 26.8 | 3819×1993 |
| Intel Graphics | off | balanced | 69.6 / 15.6 / 32.2 | 68.1 / 30.8 / 32.8 | 3182×1661 |
| Intel Graphics | off | low | 146.4 / 7.5 / 12.4 | 145.7 / 11.2 / 12.9 | 2546×1329 |
| Intel Graphics | on  | ultra | 40.6 / 26.1 / 31.5 | 37.6 / 28.5 / 33.2 | 3819×1993 |
| Intel Graphics | on  | high | 41.4 / 25.8 / 30.7 | 38.3 / 27.9 / 32.0 | 3819×1993 |
| Intel Graphics | on  | balanced | 57.3 / 34.5 / 35.3 | 53.2 / 35.2 / 36.3 | 3182×1661 |
| Intel Graphics | on  | low | 133.1 / 8.2 / 13.1 | 127.4 / 8.6 / 13.6 | 2546×1329 |

- **RTX 5070 Ti.** 6–8 % fewer frames a second with the heat map off (930 → 871 at Ultra), p95 the same or better;
  with it on, 13 % fewer (812 → 709 at Ultra) and p95 1.9 → 2.7 ms, but a lower p99 (9.7 → 4.0 ms). Hundreds of
  frames a second either way.
- **Intel Graphics, frames a second:** 1–3 % fewer with the heat map off, 4–7 % fewer with it on.
- **Intel Graphics, slow frames (a regression, small but real).** At Balanced the frame time is bimodal on both builds:
  most frames take about 14 ms and a few take about 31 ms (a missed frame). The share of those slow frames rose from
  4.0 % to 5.4–6.0 % (two runs each, the harness's new `slow` figure: frames over 1.5 × the median), and at Low from
  3.8 % to 5.2–5.6 %; at High 0.2–0.8 % → 0.6–1.4 %. Because the share crosses 5 %, the p95 jumps from 15.5 to 31 ms
  at Balanced and from 7.7 to 10.6–11.2 ms at Low (reproduced in five runs), which overstates the change. A bisect
  hiding the dock gear, the load looks, the pallet shades or the loads inside trucks one at a time (`bisect-*.log`)
  moved the Balanced share back under 5 % with the gear or the looks hidden, but not with all four hidden at once, so
  it is the scene's added cost as a whole pushing a few more frames over the line, not one part. Follow-up K3.
- **Memory over 5 minutes on the Intel at 8× speed** (`desktop-session.mjs 5 high 4`, vsync on as a player has it,
  1920×1080 at 150 %): GPU process private memory 1,147 → 1,178 MB on 1.15.0 and 1,222 → 1,253 MB on this branch: the
  same growth (0.11 MB/s), starting 75 MB higher (the new meshes and textures). All processes 1,781 → 1,813 MB and
  1,829 → 1,880 MB; JS heap 65 → 43 MB and 73 → 64 MB (it falls and rises with collection). Buffer uploads fell from
  about 368 MB to about 160 MB per 15 s, because the pallet layer now uploads only the instances drawn
  (`addUpdateRange`). 37.6 vs 38.5 frames a second, p95 36.0 vs 35.9 ms. No context lost, no console errors.
- **Renderer resources** (world-shots `--hitch=6` on `r10.json`): 1.15.0 25 → 27 programs, 38 → 40 textures and 170
  geometries over the first Operations press; this branch 28 programs, 47 textures and 210–211 geometries, warmed up
  front, with no program compiled on any press. Draw calls per frame were not counted (NOT RUN).
- **Shader warm-up:** the first Operations press took a 52.6 ms frame on 1.15.0 (two programs compiled: the roof's
  transparent variant and the sprite pins); 18.5 ms on this branch (M6).
- **Not run:** VSync-on frame-rate runs per tier, an 8 GB laptop, AMD graphics.

## H. Automated quality

| Command | Result |
| --- | --- |
| `npm.cmd run check` (typecheck, lint, tests, acceptance), on the final code | PASS: **738 tests** (717 at 1.15.0 + 7 dock gear, 6 cargo and poses, 8 advice; coplanar extended), 0 failures, 38.5 s; **19/19** acceptance checks |
| `npm.cmd run sim:peaks -- all --baseline=tests/fixtures/peaks/baseline-post-1.12.json` (final code) | PASS: gates passed; **36 of 36 runs identical** to the 1.15.0 base runs (`tools/same-runs.mjs`, which ignores wall time and this pass's two experiment-only tallies, always 0 here); grow-reload 6/6 identical after reload; 0 invariant, orphan or economy faults |
| The same after the graphics commit (9fe999f) | PASS, 36/36 identical (M1) |
| 20 experiment suites (720 runs: services ×10, off-peak ×6, planner ×2, call-outs, blanket) | 0 invariant, orphan or economy faults in any run; every reload run identical after save and load with services, call-outs, off-peak changes and moved bookings in flight |
| `scripts/appointment-audit.ts grow,grown,regional4,regional10 --seeds=6 --hours=72` | MEASURED: D3 (4,888 trucks) |
| Save fixtures and 1x/8x | PASS within `check`: 1.4.0–1.11.0 fixtures load (`saveSafety`); the graphics read state only, and the poses' tests run the same state at different frame counts and get the same pose (`dockGear`, `cargoPoses`); no save field added in this pass |
| Purity of the advice | PASS: `advice.test.ts` serialises the whole state, its random stream included, before and after reading each aid twice |
| `node scripts/ui-qa.mjs` (all 18 sizes, scales and UI sizes) | 104 screenshots at 1280×720 to 2560×1440, compact/standard/large UI and Windows scaling 125 % and 150 %: **0 low-contrast texts, 0 HUD panels past the window**; 3 clipped texts (client names that take an ellipsis, and a staff header), 141 small texts (the compact UI size's own) and 18 controls scrolled out of view inside lists, none of them in the new panels. The new panels at 1920×1080 with the HUD: `ui/sf-grown-hud/`, `ui/sf-grow-hud/` |
| `node scripts/world-shots.mjs` (both builds, six saves, 16 views; UI set) | done: E, F, L |
| `node scripts/desktop-bench.mjs` (both builds, RTX and Intel, heat map off and on) | MEASURED: G |
| `npm.cmd run desktop:smoke` | PASS: four launches, WebGL, fonts, sounds, a killed launch's save kept, no network requests, no errors (`final-smoke.log`) |
| Baseline (1.15.0, before any change) | 717 tests, 19/19, gates passed, soak, traffic and smoke passed (`baseline/`) |

## I. Discarded options

- **Service advice, first rules** (book when the fleet would be stretched at the rush with one forklift down; tried
  at 21:00 and after midnight). EXPERIMENT REVERTED: grown's reputation fell 8–10 points and collapses rose 2 → 5 and
  2 → 3, because grown's nights are busy too; and the advice could book a second service the same night after the first
  finished (found by the call-out runs; fixed and TESTED).
- **Off-peak "lates at the doors" rule** (ask while 3+ shipments a day are late for want of a door or a forklift).
  EXPERIMENT REVERTED: it raised on time at grow (+3.5) but cost grown two more collapses and one seed $58.9k. The
  day's lates are still shown on the cards, as a note, never as advice.
- **Off-peak model picks as advice** ("Worth asking" from the door and forklift model): kept as information ("possible
  relief"), no longer phrased as a recommendation, because grown's results split both ways (D2).
- **The careful spread planner** (`minGain 10`, `laterMargin 15`): EXPERIMENT, not adopted (D3). Its options stay in
  `planSpread`; the defaults are 1.15.0's.
- **Two invalid experiment runs, discarded**: the first call-out runs (the test player resolved breakdowns after the
  game had already let them lapse, so it paid almost none; fixed by paying before the player's own event handling), and
  one off-peak run whose child processes loaded advice code edited mid-run. Neither is quoted.
- **Unchanged rules, as the brief requires**: the service fee, cover and catch share, the 5 % off-peak discount and
  rush windows, the planner's defaults, dispatch admission, layouts, the game's random stream. Not retried: the hot-aisle
  put-away rule (failed after 1.14), the idle battery-drain fixes (failed after 1.12), the 1.14 far-east second sorting lane
  (left out, as the brief and the coordinator's correction say).
- **AO/SMAA** (M6 optional): NOT RUN; the design note X5 says why (the render-target graph, Intel's low-latency canvas).
- **Not done in the art**: real lights from the bay lamps and pools (they are additive quads), cloth folds in the
  curtains, reflections in puddles, rack labels readable at the default zoom.

## J. Owner/manual gates

| Gate | Status |
| --- | --- |
| Independent playtest (10–20 people) | NOT RUN. Tasks 29–38 added to `docs/steam/playtest-plan.md` (levellers and shutters seen or not, poses, night and rain, service advice, off-peak advice, the plan's moves, the heat map's cause) with rows in the observer notes |
| 8 GB Intel/AMD laptop | NOT RUN |
| Headphones | NOT RUN (no audio change in this pass) |
| Steam client, store assets, AI-content disclosure, code signing | NOT RUN / REQUIRES OWNER, as after 1.15.0 |
| Licences | no new third-party asset, texture, model or sound; everything new is generated in code |
| X1 split sorting area | REQUIRES OWNER: researched on Andrew's "Yes" (D5); not merged; build as an upgrade only on his word |
| Advice thresholds | no rate, fee, window or rule changed; the advice thresholds (call-outs worth 2× the fee to advise, 1.2× to weigh; night 80 % busy; 3 lates for the note) are Claude's, set from the runs in D, and can be changed on request |

## K. Follow-up roadmap

1. **Real playtesting (owner).** Impact high, risk none, effort a session per tester. Run tasks 29–38 of
   `docs/steam/playtest-plan.md` with 10–20 people: do they notice the levellers and open trucks, do they understand
   "no service needed" and the off-peak trade, and does anyone use the heat map's cause panel. Evidence so far is the
   model player only. Owner action: recruit and run.
2. **X1, a split sorting area (owner approved as research).** Impact medium to high at grown and Regional, risk
   medium (a layout change), effort a day with measurement. The patch is written (a second entry at the sorting area's
   east end, by docks 4–5); it ships only if it passes the 36-run suite and Andrew approves. Measured (D5): gates pass, Regional 4 +$3.9k and no collapses, Regional 10 dwell p95 −9 min, grow −$4.0k; build it as an upgrade only if Andrew wants it.
3. **Intel slow frames, then an 8 GB laptop.** Impact high for the Steam audience, risk low. The share of missed
   frames on the Intel rose about 1.5 points at Balanced and Low (G). Next: count draw calls, merge the dock gear's
   per-door meshes and cap the load looks' piece steps (each is a mesh), then re-measure; after that, the 8 GB laptop
   run (owner hardware).
4. **Night lighting with real light** (High/Ultra only). Impact medium (night is where the scene gains most), risk
   medium on Intel. Replace the additive pools over the docks with a few shadowless spot lights, measured on the Intel
   low-latency canvas first.
5. **Service and off-peak advice from the player's own history.** Impact medium, risk low. The ledger shows call-outs
   only for its last 80 lines, and the off-peak note reads one day's lates; a small saved per-site history (call-outs
   paid, lates at the doors by day) would make both steadier. Needs a save field, so a save migration.

## L. Reproduction index

Evidence lives in the worktree's `.cache/review-v115/` (not committed; kept on the PC). Times are wall-clock on the
machine in B.

| What | Path | Command | Time |
| --- | --- | --- | --- |
| Input saves | `saves/sf-van.json`, `sf-grow.json`, `sf-grown.json`, `r4.json`, `r10.json`, `conveyor.json` (+ `.log`) | `npx.cmd tsx scripts/peaks.ts save grow 1 4 10 <file> --busy=2` (and the rows in E); `npx.cmd tsx scripts/bench-save.ts <file> 150 20481 conveyor` | about 1 min each |
| Baseline (1.15.0) | `baseline/check.log`, `peaks.json/log`, `soak.log`, `traffic.json/log`, `smoke.log`, `build.log` | `npm.cmd run check`; `npm.cmd run sim:peaks -- all --baseline=tests/fixtures/peaks/baseline-post-1.12.json --json=…`; `sim:soak`; `sim:traffic`; `desktop:smoke` | 1, 5, 1, 9, 0.1 min |
| Before/after PNGs | `shots-before/<save>/`, `shots-after/<save>/` (16 views each), `shots-*/sf-grow-720/`, `sf-grow-125/` | `node scripts/world-shots.mjs <out> --save=<save> --set=bay [--root=..\master-1.15-base]` | about 1.5 min a save |
| Contact sheet | `contact-sheet.jpg` (8 pairs, `sheet/01–08.png`) | `tools/pair.sh` per pair, then `ffmpeg … vstack=inputs=8` | seconds |
| Motion clips | `clips/sf-grown-bay-close.mp4`, `clips/sf-grown-bay-inside.mp4`, `clips/sf-grown/*-frames/`, `*-sheet.png` | world-shots `--clip=24 --every=250`, then `ffmpeg -framerate 4` | 2 min |
| Operations press | `hitch/base-1/hitch.json`, `hitch/branch-1…4/hitch.json` | world-shots `--hitch=6` on `r10.json` (base with `--root`) | 1 min |
| Decision panels | `ui/<save>/ui-fleet.png`, `ui-contracts.png`, `ui-traffic.png`, `ui-schedule.png` | world-shots `--set=ui --hud` | 1 min |
| Final check and gates | `final-check.log`; `m7/peaks.json`, `m7/peaks.log` | `npm.cmd run check`; `npm.cmd run sim:peaks -- all --baseline=tests/fixtures/peaks/baseline-post-1.12.json --json=…`; `node .cache/review-v115/tools/same-runs.mjs baseline/peaks.json m7/peaks.json` | 1 min; 5.5 min |
| Service experiments (D1) | `m3/maintenance.json`, `service-advice.json`, `service-advice-h0.json`, `service-poor.json`, `service-advice2.json`, `service-weigh2.json`, `callouts.json`, `callouts-blanket.json`, `callouts-advice2.json`, `callouts-advice3.json`, `callouts-weigh.json` (+ `.log`) | `npm.cmd run sim:peaks -- all --player=maintenance\|service-advice\|service-weigh\|service-poor [--callouts=pay] [--service-hour=0] --json=…`; tables: `tools/table.mjs <base.json> label=<exp.json>…` | 5.5 min each |
| Off-peak experiments (D2) | `m3/offpeak.json`, `offpeak-poor.json`, `offpeak-advice.json`, `offpeak-advice3.json`, `offpeak-advice4.json` (`offpeak-advice2.json` is a discarded, contaminated run) | `… --player=offpeak\|offpeak-poor\|offpeak-advice` | 5.5 min each |
| Planner (D3) | `m3/appointments.json`, `appointments-strict.json`; `m4/audit.json`, `audit.log` | `… --player=appointments [--planner=strict]`; `npx.cmd tsx scripts/appointment-audit.ts grow,grown,regional4,regional10 --seeds=6 --hours=72 --json=…`; `node .cache/review-v115/tools/appt-calib.mjs m4/audit.json` | 5.5 min each; audit 25 min |
| X1 (D5) | `x1/sort-split.json`, `.log`, `x1/experiment-sort-split.patch`; branch `x1-sort-split` | `git switch x1-sort-split`; `npm.cmd run sim:peaks -- all --experiment=sort-split --baseline=…` | 5.5 min |
| UI QA | `uiqa-final/` (104 PNG + results JSON), `uiqa-final.log` | `npx.cmd vite build`; `node scripts/ui-qa.mjs .cache/review-v115/uiqa-final` | 7 min |
| Benchmarks (G) | `bench/bench-save.json`; `bench/<base\|branch>-<rtx\|intel>-heat<off\|on>.json/.log`; `bench/session-<base\|branch>-intel.json/.log` | `tools/bench.ps1` (`desktop-bench.mjs ultra,high,balanced,low 10 --save=… --dist=… [--click=…] [-- --force_low_power_gpu]`; `desktop-session.mjs 5 high 4 … -- --force_low_power_gpu`) | about 35 min |
| Reproducing a single policy run | | `npx.cmd tsx scripts/peaks.ts replay regional10 99 --player=offpeak-advice` (the worst six hours, every ten minutes) | 1.5 min |

Commits on `claude/project-thread-77ez7w` (local, not pushed): `2566a68` tooling, `9fe999f` graphics, `9d8b6c8` rack
labels and puddles, `09095ba` decision aids, `e516d98` service box wording, and the report commit. The X1 experiment is
`2d2dd0f` on the local branch `x1-sort-split`, made from `09095ba`.

How to see it in the game: load any save with trucks at the doors and watch a door from inside (the levellers, the
shutter and the load); Overview → Forklifts for the service advice; Contracts → a client's card for off-peak; B for
the Dock schedule and Spread arrivals; Performance → Forklift traffic → click a lane for its cause.

## Final acceptance checklist

- [x] Started from the real checkout safely; no dirty branch or worktree overwritten (B: a fresh worktree off main
  `08100f5`; a detached base worktree for comparisons; `C:\Games\WareFlow` untouched).
- [x] Confirmed the current version and features; 1.15 systems improved, not duplicated (the Dock schedule, off-peak,
  service and heat map are the same systems with advice on top; no rule changed).
- [x] The real playable loading bay looks meaningfully better before vs after (E, contact sheet).
- [x] A complete dock sequence animates truthfully and holds on pause (F: tests and two clips of a real unload).
- [x] Cargo, racks and worker poses show actual state, not staged work (F, `cargoPoses.test.ts`).
- [~] Roof, camera, pickability, site changes, weather and colour-blind modes: roof, camera, picking (`statusCues`,
  pallet pick proxies), sites (six saves across four sites), weather (rain, dusk after rain, night rain) checked in
  shots and tests; colour-blind modes not re-photographed (the new art adds no colour-coded state; the bay lamp is
  lit/unlit, not red/green).
- [x] Day, rain and night screenshots on fixed saves with matched perspectives (E).
- [x] Maintenance advice is specific, economical and measured (D1), with the estimate checked against outcomes.
- [x] Off-peak advice compares real client demand, revenue loss and post-rush risk (D2); measured, and caveated where
  the evidence is weak (it does not recommend).
- [x] Appointment improvements never weaken deadlines, skip costs or rebook automatically (D3; the deadline is shown
  unchanged, paid moves keep their own button, nothing moves without a click).
- [x] Heat map stays passive, links to the player's own controls, ON/OFF measured (D4, G).
- [x] No change to the game's random stream, finances, contract rules, dispatch admission or layouts (36/36 identical;
  X1 is a switch that is off, on a separate local branch).
- [x] 36-run suite and targeted scenarios pass (H); every experiment's failures diagnosed or reverted (I).
- [x] Legacy saves load, reload identical, 19 acceptance checks pass (H); 1x/8x poses from state.
- [~] Renderer tiers, upscaling, low-latency Auto and resource disposal: all four tiers on both GPUs, FSR/NIS at 100 %
  as the game picks them, low-latency Auto on the Intel; resource disposal covered by the existing graphics tests, not re-measured. A small rise in the Intel's
  slow-frame share is reported, not fixed (G, K3).
- [~] Real FPS, frame-time and memory data collected (G); draw calls per frame not counted.
- [x] UI QA at compact and Windows scaling (H: 18 configurations, 104 screenshots); reduced motion leaves the
  state-driven poses on and stops nothing the player needs (F).
- [x] Human, licensing, Steam and 8 GB laptop checks left open (J).
- [x] Local commits, provenance and all kept, reverted and unfinished changes reported (B, C, I, L).
- [x] No push, merge, release or store upload (B).

## Addendum: Intel frame pacing after 1.16.0 (K3)

1.16.0 shipped with the Intel costs in G over the brief's limits (section 09): its share of late frames rose at
Balanced and Low, and its p95 frame time rose 13–20 % at High and Ultra and with the heat map on. Andrew asked for the
fix ("Fix", then "Keep digging", then "Rework the people"). Found, by timing both builds with one part of the scene
hidden at a time (`tools/layer-bisect.mjs`, `child-bisect.mjs`), recording frame and heap series (not garbage
collection), and blocking uploads one buffer at a time:

- **Partial instance updates every frame.** The pallet layer sent part of its instance buffers each frame while the
  GPU was still drawing from them, and the Intel driver waited. Now an instance buffer goes only when what it draws
  changed, and whole (`geo.uploadIfChanged`).
- **The dock gear** drew a mesh per door per part; it is now one instanced mesh per part (315 → 265 draw calls).
- **The slab** round the dock pits was two stacked blocks, so a buried layer was drawn under the whole floor before
  the top covered it; with the roof lifted (the heat map, the Operations view) that cost about 6 % of the frame rate.
  It is now blocks side by side.
- **The people's eighteen part buffers**, re-sent every frame, made frames uneven at High and Ultra. There
  (`GraphicsPreset.packPeople`) the parts' matrices are one buffer, a part's block after another, sent once a frame
  when someone moved. Not at Balanced and Low, where the one bigger upload did worse.
- **The cost:** the loads on pallets and the dock gear cast no sun shadow at any setting (`detailShadows`); their
  contact shades ground them.

Intel against 1.15.0 after the fix (same bench save, medians of three runs; RTX one run, CPU-bound at several hundred
frames a second):

| GPU | heat map | tier | runs | 1.15.0 fps / p95 / p99 ms / slow | fix fps / p95 / p99 ms / slow | Δ fps | Δ p95 | Δ p99 | brief limit |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Intel Graphics | off | ultra | 3+3 | 48.2 / 22.3 / 27.5 / 0.4 % | 47.9 / 22.6 / 28.0 / 0.4 % | −0.7 % | +1.3 % | +1.8 % | within |
| Intel Graphics | off | high | 3+3 | 50.1 / 21.6 / 26.5 / 0.4 % | 49.7 / 21.5 / 27.2 / 0.4 % | −0.8 % | −0.5 % | +2.6 % | within |
| Intel Graphics | off | balanced | 3+3 | 70.1 / 15.4 / 32.1 / 4.0 % | 69.4 / 15.6 / 32.7 / 4.6 % | −0.9 % | +1.3 % | +1.9 % | within |
| Intel Graphics | off | low | 3+3 | 145.7 / 7.9 / 12.5 / 3.8 % | 148.5 / 7.6 / 12.7 / 3.0 % | +1.9 % | −3.8 % | +1.6 % | within |
| Intel Graphics | on | ultra | 3+3 | 40.5 / 26.3 / 31.1 / 0.0 % | 40.4 / 26.9 / 35.7 / 0.7 % | −0.4 % | +2.3 % | +14.8 % | within |
| Intel Graphics | on | high | 3+3 | 41.4 / 25.8 / 30.6 / 0.0 % | 41.2 / 28.3 / 41.0 / 1.5 % | −0.5 % | +9.7 % | +34.0 % | within |
| Intel Graphics | on | balanced | 3+3 | 57.4 / 34.6 / 35.4 / 17.2 % | 57.0 / 34.8 / 35.4 / 19.6 % | −0.6 % | +0.6 % | +0.0 % | within |
| Intel Graphics | on | low | 3+3 | 132.9 / 8.3 / 13.1 / 3.8 % | 134.0 / 8.6 / 14.3 / 3.9 % | +0.8 % | +3.6 % | +9.2 % | OVER |
| RTX 5070 Ti | off | ultra | 1+1 | 930.6 / 1.7 / 2.2 / 8.2 % | 998.5 / 1.2 / 1.7 / 1.2 % | +7.3 % | −29.4 % | −22.7 % | n/a |
| RTX 5070 Ti | off | high | 1+1 | 1000.8 / 1.6 / 2.0 / 9.5 % | 893.8 / 1.5 / 1.8 / 1.7 % | −10.7 % | −6.2 % | −10.0 % | n/a |
| RTX 5070 Ti | off | balanced | 1+1 | 1093.6 / 1.1 / 1.5 / 1.3 % | 1047.7 / 1.2 / 1.4 / 1.3 % | −4.2 % | +9.1 % | −6.7 % | n/a |
| RTX 5070 Ti | off | low | 1+1 | 1505.8 / 0.9 / 1.1 / 2.4 % | 1417.8 / 0.9 / 1.1 / 1.6 % | −5.8 % | +0.0 % | +0.0 % | n/a |
| RTX 5070 Ti | on | ultra | 1+1 | 811.3 / 1.8 / 10.6 / 9.9 % | 912.6 / 1.8 / 2.5 / 10.5 % | +12.5 % | +0.0 % | −76.4 % | n/a |
| RTX 5070 Ti | on | high | 1+1 | 843.0 / 1.7 / 9.6 / 8.2 % | 740.7 / 1.8 / 2.5 / 8.3 % | −12.1 % | +5.9 % | −74.0 % | n/a |
| RTX 5070 Ti | on | balanced | 1+1 | 1088.5 / 1.3 / 4.6 / 5.9 % | 975.6 / 1.5 / 2.1 / 3.8 % | −10.4 % | +15.4 % | −54.3 % | n/a |
| RTX 5070 Ti | on | low | 1+1 | 1665.6 / 0.8 / 1.0 / 1.7 % | 1305.9 / 1.1 / 1.5 / 6.5 % | −21.6 % | +37.5 % | +50.0 % | n/a |

Every setting is now within the limits with the heat map off, and within on frame rate and p95 with it on; with the
heat map on, High's p99 is still 34 % over (High's limit is on p95) and Low's p99 9 % over (14.3 against 13.1 ms).
738 tests and 19/19 pass, and the 36-run suite is identical to 1.15.0. Commits `d0f442b`, `d5f92d1`, `f00b7cd`
(local until Andrew's word); evidence in `.cache/review-v115/k3/`.
