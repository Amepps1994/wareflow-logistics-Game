# Forklift traffic audit (October 2026)

Stage 1 of the local-first work: why forklifts got blocked, what was changed, and how it was measured.
Baseline is `main` at 1.4.0 (`763b559`). Everything below ran on Andrew's PC (Node 26, pwsh 7).

## 1. Summary

- **Build health (before and after):** typecheck, lint, 208 → 220 unit tests, acceptance script, soak, career and
  `vite build` all pass. The packaged Windows build was not rebuilt in this stage (it is rebuilt in stage 2).
- **Forklift blocking:** reproduced and root-caused. Forklifts jammed at the junctions where side lanes meet the cross
  aisle, and behind forklifts standing still in their lane. Both now have real traffic rules; the "drive through the
  other forklift" escape is kept only as a bounded last resort.
- **Other gameplay systems:** a state invariant checker (lane locks, pallet locations, task ownership, chargers,
  finite numbers) ran every second across 7 scenarios × 3–6 seeds × 10 game hours: **0 violations**, before and
  after. No inventory, task or lock bug was found. The dock/truck/economy loop was exercised by the career and soak
  runs rather than audited line by line.

## 2. Root causes (REPRODUCED, ROOT-CAUSE-CONFIRMED, FIXED, TESTED)

The recorder in `scripts/traffic.ts` (`npm run sim:traffic -- [scenario|all] [seeds] [minutes] [verbose]`) traces
every jam break-through with the chain of forklifts involved. Three causes accounted for nearly all of them:

1. **No right of way at junctions.** A forklift turning out of a dock lane or rack aisle sweeps across both lanes of
   the cross aisle. Forklifts driving along the aisle met it there nose to nose, each waiting for the other, until one
   drove through the other (the old `ghostAfter` escape). `forkliftSystem.ts` had no notion of the junction at all.
2. **Standing forklifts blocked their lane for ever.** A forklift queued for a dock, broken down, uncrewed or idle in
   a lane held up everyone behind it; the only way past was to drive through it ("stuck" → ghost after 3.2 s).
3. **Spots on top of each other.** A bought forklift spawned in an occupied bay (two forklifts inside one another);
   idle forklifts parked with their tail in the aisle (`parkSteps` measured from the aisle centre); two forklifts
   could plan the same queue or exit spot.

Why the old tests missed it: `tests/forklifts.test.ts` allowed up to 40 drive-throughs in a busy fleet and only
checked that queued forklifts stood clear of lane *mouths*, not that traffic through junctions and past standing
forklifts behaved.

## 3. Fixes

| File | Change |
| --- | --- |
| `src/game/systems/junctions.ts` (new) | Junction boxes: one per lane mouth (touching mouths share one), two cells (one per aisle lane). A forklift takes the cells its route needs before its body reaches the box and lets go once the body is out. Straight passes along one lane in the same direction share; everything else takes turns, first come first served. A forklift stops short of a box it cannot have, or that has no room beyond it. Turning on the spot and backing out of a parking bay use the same right of way. |
| `src/game/systems/overtaking.ts` (new) | A forklift held up behind one standing still in its lane pulls into the oncoming lane, passes and pulls back in, when that lane is clear well ahead and every junction on the way can be had. Also works coming out of a side lane. |
| `src/game/systems/forkliftSystem.ts` | Uses both; "driving away" judged against the lane direction; a forklift heading for a spot another stands on picks another spot; a forklift that someone waits behind pulls forward and re-plans (`replan` step) instead of turning round into it; idle forklifts with no bay left plug in at a charger; jam break-through only in a true ring of waiting forklifts (3.2 s), after 12.8 s behind one that cannot move, or by a 24 s no-progress watchdog, never for ever. Dev-only trace hook `trafficTrace` for the recorder. |
| `src/game/systems/taskSystem.ts` | Dispatch holds a job back while its lane has one forklift inside and one already waiting; forklifts stay unavailable while driving out of a junction, breaking a jam or overlapping another; queue spots other forklifts stand on are not chosen; parking drives all the way into the bay. |
| `src/game/simulation/commands/operations.ts` | A bought forklift starts in a free bay, else at a free charger, else on the aisle clear of every mouth; never inside another forklift. |
| `src/game/layout/siteLayout.ts` | No parking bay in the cold room's doorway. |
| `src/game/config/balance.ts` | `passAfter`, `watchdog` tuning constants. |
| `src/types/game.ts` | `junctions`, `junctionWait`, `stalledFor` on forklifts (all optional: old saves load unchanged), `replan` step. |

Save compatibility: new fields are optional and default to "none"; no migration needed (`tests/traffic.test.ts`
saves mid-traffic and restores identically). Controls, UI and packaging untouched.

## 4. Verification

Commands (all exit 0 after the change): `npm.cmd run typecheck`, `npm.cmd run lint`, `npm.cmd test` (220 tests),
`npm.cmd run sim:test` (19/19), `npm.cmd run sim:soak` (0 stuck reports), `npm.cmd run sim:career`, `npm.cmd run build`.

New tests: `tests/junctions.test.ts` (boxes cover every mouth; straight passes vs turns; sharing rules; a forklift
stops short of a held junction and goes when it is handed on; passing a standing forklift without touching it or
driving through), `tests/traffic.test.ts` (invariants under load; queued forklifts never stand in a junction;
no two forklifts at rest inside one another; drive-throughs ≤ 20 per 5 busy hours and only in a ring; bought
forklifts never overlap; parking fully into the bay; save/restore mid-traffic), `tests/invariants.ts` (shared
checker, also used by the recorder). `tests/forklifts.test.ts` tightened from 40 to 20 drive-throughs.

### Before / after (`sim:traffic all`, 10 game hours per seed, baseline 4 seeds, after 3 seeds)

| Scenario | Drive-throughs per 10 h | Longest stall | Waiting p95 | Moves per hour | Body overlaps per seed |
| --- | --- | --- | --- | --- | --- |
| Southfield, 2 forklifts | 5 → 0.3 | 14 s → 15 s | 11.5 → 10.5 s | 20.4 → 19.0 | 325 → 95 |
| Southfield, 4 forklifts | 55 → 21 | 43 → 41 s | 15.9 → 12.1 s | 20.8 → 20.9 | 5000 → 1440 |
| Southfield + cold room, 3 | 19 → 2 | 92 → 92 s | 13.9 → 11.2 s | 24.9 → 24.2 | 2130 → 460 |
| Southfield fully upgraded, 8 | 269 → 287 | 71 → 64 s | 24.5 → 17.4 s | 28.5 → 26.7 | 35.7k → 14.2k |
| Eastport, 3 | 27 → 6 | 74 → 19 s | 15.0 → 11.1 s | 26.0 → 25.7 | 2070 → 540 |
| Regional, 4 | 64 → 43 | 41 → 91 s | 17.9 → 12.2 s | 31.8 → 29.6 | 5950 → 2380 |
| Regional, 10 forklifts | 491 → 600 | 98 → 62 s | 28.0 → 16.6 s | 40.1 → 36.2 | 80.7k → 32.6k |

The 90 s stalls that remain are forklifts queued behind a lane whose forklift broke down inside it (the breakdown
event lasts 90 s unless repaired). Throughput is 0–10 % lower because forklifts now wait at junctions instead of
driving through each other; the career run still ends richer than before ($15,026 vs $5,639, reputation 100).
With 8–10 forklifts on one aisle the site is simply over capacity: drive-throughs there are about the same as
before, but stalls, waiting and overlaps are much lower.

Determinism: unchanged (seeded RNG in state; the save/restore test ticks a copy in lockstep).

## 5. Remaining issues and honest limits

- **Over-capacity fleets (8+):** congestion is inherent to a two-lane aisle with junctions every 4–6 m. The next
  lever is dispatch back-pressure (more than the one-waiting-per-lane rule added here) or a holding area. Not a
  correctness bug.
- **Breakdowns inside a lane** shut it for 90 s; a player can repair for $600. Design, not a bug, but worth a hint.
- **Visual:** a jam break-through still makes two forklifts overlap for about two seconds (bounded, logged by the
  recorder); the watchdog fires about once per game hour on the busiest sites.
- Not run in this stage: `desktop:win` packaging and hands-on play in the packaged build.

## 6. Manual QA on Windows

1. New game at Southfield; buy two forklifts; let it run 30 game minutes at 8×. Forklifts coming out of a dock or
   aisle should wait for the junction, not drive through a forklift crossing it.
2. Let a forklift queue for a busy dock while another finishes behind it: the one behind should pull into the other
   lane and pass, then pull back in.
3. Buy forklifts until the bays are full: new ones appear in a free bay, at a charger or on the aisle, never inside
   another; idle ones plug in at a charger when no bay is free.
4. Idle forklifts park fully inside their bay (tail clear of the aisle).
5. Save during heavy traffic, reload: the fleet carries on from where it was.
6. If a forklift ever stands still for more than 30 s with work to do and nobody broken down near it, note the time,
   site, upgrades and which forklifts are near it, and save the game: `npm run sim:traffic -- <scenario> 1 60 verbose`
   reproduces most jams from a seed, and a save file pins down the rest.

## 7. Follow-up after 1.8.0 (2026-10-18)

The recorder now also measures how deep forklift bodies go into one another (`footprintDepth` in
tests/invariants.ts), the seconds spent driving through another (and coming apart after), the 99th-percentile
wait, shipments an hour, how long jobs wait for a forklift and how many are left waiting, seconds in which one
stopped forklift holds up two or more, where long stalls happen, and the docked-truck waiting share; three
staged scenarios (`npm.cmd run sim:traffic -- staged`: breakdowns by a lane mouth, a forklift held by the player
beside one, a save and reload halfway); `--json=<file>` for side-by-side tables.

What the deep overlaps (bodies more than 0.3 m inside one another, no drive-through involved) were, from the
traces: a follower running inside a leader that slowed or turned in front of it (the follow gap was 2.1 m and the
look-ahead 3.3 m, centre to centre, shorter than two bodies: 2.8 m empty, 3.3 m loaded), a forklift turning out
of a lane whose counterweight swung past the junction box into one waiting at its edge, and one coming out of an
aisle whose forks met one queueing at the end of the opposite dock lane.

Kept (each measured alone, then together, against 1.8.0 on the same seeds):

- **Following by the room between bodies** (forkliftSystem.ts `followSpeed`, `FOLLOW_SIGHT` 6.5 m, `STOP_GAP` 0.3 m).
- **A breakdown in a lane mouth limps out of it** (eventSystem.ts `pullOverSpot`), at limp speed, to the next spot
  clear of every mouth within 7 m; not a forklift holding position for the player, nor one turning across the aisle.

Tried and dropped: pivoting judged by the body's real sweep; stopping further back from a box another turns
through; refusing any move into another body (it turned overlaps into rings of waiting forklifts, broken by
driving through: six times as many). Results, the dropped variants' reasons and the tables are in
docs/next-phase-2026-10.md, section 4 and section 7. With 4 forklifts over 18 seeds: drive-throughs 205 → 167,
deep overlap 584 → 383 s, pallet moves an hour 21.3 → 21.0, invariants 0.

The forklift panel now says why a forklift waits (ui-model/waiting.ts), which answers section 5's "worth a hint"
for breakdowns in a lane: the forklifts behind it say who has broken down, when it is back and that the repair is
on its card.



## 8. Follow-up after 1.9.0 (2026-10-18)

The recorder's `diag` option breaks the deep overlaps down by how they happen and where, and the drive-throughs by
the waits in each ring and where they stood (`npm.cmd run sim:traffic -- =regional-10fl 6 60 diag verbose`); a
scenario list in `=a,b` form picks scenarios exactly; two more staged scenarios cover charger queues
(`staged-chargers`) and too few operators across a shift change (`staged-crew`).

What it showed at Regional with 10 forklifts on 1.9.0: dispatch sent up to eight forklifts to one lane at once
(the sorting area, which every delivery visits twice, had three or more in it or on their way 63% of the time),
because a lane counted only the forklift inside and those already queueing, not those on their way. They queued on
a cross aisle with three stretches long enough to stand clear of the mouths, turned round into each other and shut
in the one they waited for; most drive-throughs were two forklifts each held up behind the other between
junctions, a quarter of them in the stretch by the parking bays and the sorting area's queue.

Kept (each measured on its own with the others switched off, then together):

- **Dispatch admission** (taskSystem.ts `LANE_ADMIT`, `laneClaims`, `holdBack`): no job starts whose pick-up lane
  (or, for a delivery bound for the sorting area, the sorting area) already has two forklifts in it or with it
  ahead in their plans; the job waits in the list with the lane and the reason, and the forklift takes other work.
  A player's own order keeps the old rule.
- **A lane shut by a breakdown** takes no work, and a forklift queueing for it with no pallet aboard hands its job
  back (forkliftSystem.ts, the `acquire` step).
- **A charger bay with a forklift in it is not free**, booked or not (forkliftSystem.ts `bayTaken`).

Tried and dropped: pulling up short of an idle forklift at the end of the aisle (it never applied: the one behind
stops inside a junction box), a queueing forklift moving along for one backing out of a parking bay (fewer deep
overlaps, more drive-throughs and one-blocks-many), and an idle forklift at the end of the aisle turning round to
make way (fewer deep overlaps at 10 forklifts, more drive-throughs and a slower 8-forklift Southfield).

18 seeds × 10 game hours against 1.9.0: Regional with 10 forklifts 8,100 → 3,618 drive-throughs, 17,864 → 9,499 s
deeper than 0.3 m, pallet moves an hour +7.8%; with 4, 504 → 284 and 1,514 → 1,045 s, +2.4%; invariants 0 in all
twelve scenarios. Jobs left waiting at the end of a run rose (they wait in the list rather than on the aisle).
Full tables: docs/master-pass-2026-10.md, section 4.

Still open: two idle forklifts can end up on one spot at the east end of Regional's aisle when every bay and
charger is taken (10 forklifts, 8 places), and rings between junctions still end in a drive-through, rarer than
before. A holding area off the aisle for spare forklifts would answer the first; it needs a layout change and was
not made.