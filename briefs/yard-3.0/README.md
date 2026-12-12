# WareFlow 3.0: the yard's right of way (YARD-LOCK3), and the roadmap for 3.0

An independent investigation of WareFlow 2.10.0's truck conflicts, a replacement for the way the yard settles them, and
an audit of what 3.0 should do next. Done on Andrew's PC in `.worktrees\yard-3.0`, branch
`claude/project-thread-4s97md`, off main `0bb4e10` (2.10.0). Pushed for review on Andrew's yes (12 December); nothing is merged, tagged or published.

Every claim below carries one of these marks:

- **VERIFIED**: measured on this PC or held by a test that fails without the change;
- **CODE-READ**: found by reading the code, not reproduced;
- **HYPOTHESIS**: a likely explanation not yet tested;
- **NOT RUN**: a check that was not done, and why.

## 1. Outcome

- **YARD-LOCK3 is fixed at its cause.** 3.0 gives the yard a right of way: a truck gives way to one under way, a ring
  of trucks each waiting on the next is broken by one of them backing up along its own route, and no truck ever drives
  into another. The saved lock plays through with no truck passing through another (VERIFIED, `TheLockNeverForms`).
  No yard locked in 558 challenge play-outs or in four 50-day careers on 3.0; 2.10.0 locked twice, the saved run and an
  unseen seed (Peak rush, round-7 player, seed 9001), which 3.0 plays to three stars.
- **Trucks no longer drive through each other, and throughput holds.** 360 challenge play-outs, the same runs on every
  build: passes 33,103 → 441 (−98.7 %), game hours trucks spend deep inside one another 110.0 → 4.3 (−96 %),
  shipments −0.1 % (95 % CI ±1.0 %), reputation −0.3 ± 1.6, stars −0.01 ± 0.04. On 198 runs on seeds nothing was tuned
  on: passes 26,102 → 358, reputation +1.4 ± 2.3, shipments −0.7 % ± 1.4 %, runs ending under reputation 50: 8 → 3
  (VERIFIED, section 5).
- **The two reverted fixes did not change how the yard works.** Over the same 360 runs they cut passes by 4.4 % and
  2.9 % and left 12 and 13 runs under reputation 50 against 6 (VERIFIED, section 5.2).
- **The price is waiting, not time.** Trucks stand where they used to pass: stands of 10 game minutes or more go from
  961 to 1,444, while time on site stays 39.4 against 39.6 game minutes a truck (VERIFIED).
- **The peaks gates fail, and they fail for 2.10.0 too when only its player's timing moves.** On 24 seeds 3.0 is level
  with 2.10.0 on all three scenarios that failed (section 5.4). On Andrew's yes (12 December) the 3.0 baseline replaces
  `tests/fixtures/peaks/baseline-hub.json`; it reproduces exactly at the branch tip.
- **Found on the way:** a truck backing up showed none of the signs of reversing in the game view; fixed (c80e8c2).
- **Deterministic and save-compatible.** Every rule reads only the saved state; a save taken mid back-up reloads and
  plays on byte-identical (VERIFIED, `ABackUpPlaysOnTheSameAfterAReload`), and the peaks reloads are identical. 2.10.0
  saves load in 3.0; a 3.0 save opened in 2.10.0 drops four optional truck fields and plays on (VERIFIED).
- **Pushed for review, not merged.** Branch `claude/project-thread-4s97md`, pushed with a pull request into main on
  Andrew's yes (12 December); merging waits on his word.
- **The 3.0 roadmap** is in section 6 and on the roadmap page (`roadmap-3.0.html`): P0 ship the yard, save forward
  compatibility, a Unity player build in CI.

## 2. What happens in 2.10.0

### 2.1 The yard has no right of way; trucks settle conflicts by driving through each other

A truck in 2.10.0 looks only along its own path: `TruckSystem.ObstacleAhead` samples 1.2 m of bumper every 1.1 m ahead
of the lead axle and stops for any body there (CODE-READ). Nothing tells two trucks whose paths cross which of them goes
first, so two trucks pulling out across each other stop nose to side, and nothing tells a truck pulling out of a door or
a staging bay that a truck is already coming. The deadlock breaker settles all of these: a truck held 9 s by a truck
outside its own queue drives through it for 4 s (`TRUCK.ghostAfter`, `ghostUntil`).

That is not a rare repair, it is how the yard runs (VERIFIED, section 5.2): in the 360 challenge play-outs trucks drove through each other 33,103 times, about 92 times a run, and the 198 runs on unseen seeds add 26,102. The time trucks spend deep inside one another adds up to 110 game hours over the 360.

Of 585 passes traced in four play-outs (Cold start, Pharma, Peak rush, The Big One), 302 were a truck arriving from the
road driving through one pulling away from the barrier (170) or standing in a staging bay (132), and 121 a truck leaving
through one in a staging bay or on its way to a door (VERIFIED). The gate, where the lanes in and out meet the road, and
the staging bays beside the dock lane are where it happens.

### 2.2 YARD-LOCK3

The saved run (Make it pay, the growing player, seed 3, day 3 10:49; picture 01): TRK-2941 pulls past Dock 2 to back on,
TRK-2929 pulls out of its staging bay for the north door, TRK-2937 pulls out of Dock 1. Each is in the way of both others. The breaker lets
one through the next for 4 s, which only puts it inside the third; its ghost runs out with the other still inside it, so
the three stand for good, and the site goes bankrupt with the gate and the road held (VERIFIED in the 2.10 audit and
again here, `Yard30/YardRightOfWayTests`).

![The 2.10.0 lock](01-lock-2.10-10-49.png)

*Picture 01. The 2.10.0 lock at day 3 10:49 (the yard from above, the dock lane across the middle, Dock 1 to 4 below).
Orange TRK-2937 has pulled out of its door into the lane; pink TRK-2941 stands in the lane to back onto Dock 2; green
TRK-2929 stands across both, its route (dashed) running under the orange one. Each body overlaps or blocks the next.*

### 2.3 Why the two reverted fixes did not hold

Both fixes made the pass wider: a truck held again within 11 s of its last pass drives through every vehicle in its way
for 6 s (3ee8f01), then the same keeping its place in the line (8b909a4). Both free the saved run. Neither changes how
the yard settles conflicts: trucks still meet nose to side and still drive through each other, as often as before
(section 5.2). What they change is which truck gets through when, and a busy site's play-out tips into a different day
from there (the 2.10 audit found the changed runs went the same for hours and then apart, with no lock in them).
Measured over the same 360 runs (VERIFIED, section 5.2): passes 31,653 (fix A) and 32,151 (fix B) against 33,103; game hours deep inside another truck 107.5 and 103.2 against 110.0; runs ending under reputation 50, 12 and 13 against 6; reputation −0.76 ± 1.09 and −0.88 ± 0.96. A wider pass is still a pass.

### 2.4 Three more causes found on the way (VERIFIED)

- **The straightening pull moved standing trucks.** In the last 9 m of a route `TruckSystem.AdvanceChain` pulls the
  trailing axles onto the line behind the lead every tick, moving or not. A truck standing at the gate pulled its trailer
  sideways into the truck beside it while both cabs stood still.
- **The body outline was round-ended.** Every distance between trucks used a line with round ends of half the truck's
  width, so a truck's end reached 1.3 m past its bumper. A semi backing onto a classic door stopped for the truck in the
  staging bay behind it with 0.93 m to spare, stood a minute and was let through it (The pharma contract, round 8 player,
  seed 1: 130 passes in 2.10.0).
- **A back-up that cannot happen must not restart the lock's clock.** An earlier 3.0 build chose a truck to back up
  whose way back was taken by the truck right behind it; it gave up at once, the lock's clock started over, and 3 s later
  the same choice came again. A long career's gate stood five game hours with 33 trucks on the road (seed 20481, day 5).
  This is in no released build; it is why section 4's last rule exists, and `ALockNoBackUpUndoesStillEnds` replays it.

## 3. Approaches considered

| Approach | Verdict | Why |
| --- | --- | --- |
| Change the breaker's timers | excluded by the brief | it changes when trucks pass through each other, not whether |
| Make the pass wider (3ee8f01, 8b909a4) | measured, rejected (section 5.2) | the lock goes; the overlaps stay, and the play-outs move without a gain |
| Book the yard ahead (each truck reserves the stretch of lane it is about to use, as in multi-robot path planning) | rejected for now | the routes are continuous lines with a swinging trailer, not cells; a booking has to be redone whenever a truck is held, and fixed routes can still lock without re-routing. It is the larger rebuild if 3.x ever adds more lanes |
| Route round the blocker | rejected | the yard is a one-way lane, two gate lanes and the doors: there is rarely a way round |
| **Right of way, as drivers keep it (chosen)** | **built** | local rules over the existing routes; four optional save fields; every rule reads the saved state, so it is deterministic and a reloaded career plays on the same |

## 4. What changed (3.0)

All in `Sim/Systems/YardRightOfWay.cs` (new) and `Sim/Systems/TruckSystem.Drive`, in three commits (a707023, 6ffa8cb,
5fc4cc0), with a test (98ab1b3), the re-recorded recordings (2d31f32) and the game view's reversing signs (c80e8c2).

| Rule | What it does |
| --- | --- |
| **Give way** | A truck about to cross or join the way another is taking holds short when the other has the right of way: a truck pulling out (from a door, a staging bay, the barrier, the start of a reverse) gives way to one under way; one already standing in the other's way goes first, to clear it; otherwise the first to reach the crossing goes first, ties by id. Nobody gives way to a truck that is itself waiting on them, so giving way cannot lock the yard |
| **A lock is a ring** | Who waits for whom is followed (`blockedBy`); only a ring of trucks each held by the next is a lock. A line at the barrier or behind a reversing truck is waited out |
| **Back up** | In a lock, the truck with the shortest way back that clears the one behind it reverses along its own route (at most 12 m, only while the way behind is clear, beeping), then lets that one go first. A truck backs up once for a given truck within a minute |
| **Never drive into another truck** | Before every move a truck checks its next body against every other, as rectangles square at the bumpers, and stops if it would come within 5 cm of one and closer than it is (sliding along a side is allowed; two already inside each other are left to part). The straightening pull is held back the same way |
| **The gate's corner** | One truck at the barrier and one in the turn. While the one at the barrier has nowhere to go (staging full, its door taken), the next waits on the road instead of halfway round the corner, across the way out. A truck leaving turns west, not across the mouth of the entry lane, while a truck there would be in its sweep |
| **Last resorts, bounded** | A lock nobody can back out of passes as before after 45 s, a truck parked in the way after 60 s, a line that never moves after 90 s. So a career can never lock, and every pass that is left is counted |
| **Cost** | Bodies are cached per truck and rebuilt only when it moves; a standing lock is looked at twice a second; the back-up search reuses its lists (section 5.7) |
| **Saves** | Four optional fields on a truck (`yielding`, `backTo`, `backFor`, `backSince`), left out of a save when empty. A 2.10 save loads and plays on; a 3.0 save opened in 2.10 drops them and plays on |

![3.0 at 10:48](02-right-of-way-3.0-10-48.png)

*Picture 02. The same run in 3.0, from the saved state at 10:43, at 10:48. Green TRK-2929 has pulled out of its staging
bay for the north door and orange TRK-2937 is pulling out of Dock 1; pink TRK-2941 holds short in the lane, giving way to
both, which are under way. Nothing overlaps.*

![3.0 at 10:49](03-right-of-way-3.0-10-49.png)

*Picture 03. At 10:49 both have passed and TRK-2941 backs onto Dock 2 with the lane clear; TRK-2929 is on its way round
to the north door and TRK-2937 out of the site. No lock forms and nobody passes through anybody (VERIFIED,
`TheLockNeverForms`).*

## 5. Validation

### 5.1 Method

- **Builds.** 2.10.0 (`0bb4e10`), fix A (`3ee8f01` + `8bd1eb1`), fix B (`8b909a4`) and 3.0 (this branch), each built
  into the same debugging tool, which plays a challenge with a scripted player and measures the yard every tick: passes
  (a truck that drives through another), time two trucks' outlines overlap (with 2.10.0's round-ended outlines, and as
  boxes), deep overlap (more than a body's half width), stands, time on site, locks (a gate that never clears).
- **Play-outs.** The 360: all fifteen challenges × four scripted players (idle, the career player `grow`, the round-7 and
  round-8 players) × six seeds (20481, 7, 99, 1, 2, 3). The unseen 198: fifteen challenges × the round-7 and round-8
  players × seeds 31, 64, 256, 1009, 4242 and 9001, plus Shoestring with the round-7 player on 18 more seeds. No rule
  or constant was tuned on the unseen seeds.
- **Noise.** One changed tick sends a busy site down a different day. Every comparison is paired by run, with a 95 %
  interval, and where a result looked bad it was checked against a timing control: 2.10.0 with the scripted player's
  decisions moved 7 ticks later, nothing else changed.
- **Units.** Times in game minutes or game hours (one game hour is 360 simulated seconds); the rules' own timers (9 s,
  45 s) are seconds of play at normal speed.

### 5.2 The 360 play-outs, all four builds (VERIFIED)

| Build | Game overs | Under reputation 50 / 20 | Mean reputation | Mean stars | Mean shipments | Passes | Overlap, round-ended outlines (game h) | Deep overlap (game h) | Longest stand (game h) | Stands of 10 game min+ | Time on site (game min) |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 2.10.0 | 1 | 6 / 1 | 85.5 | 2.23 | 335 | 33,103 | 194.9 | 110.0 | 11.0 (the lock) | 961 | 39.6 |
| fix A | 0 | 12 / 4 | 84.8 | 2.24 | 336 | 31,653 | 183.5 | 107.5 | 1.2 | 1,054 | 39.8 |
| fix B | 1 | 13 / 3 | 84.6 | 2.24 | 336 | 32,151 | 181.5 | 103.2 | 1.2 | 1,119 | 39.8 |
| 3.0 | 2 | 10 / 3 | 85.2 | 2.22 | 334 | 441 | 56.7 | 4.3 | 2.9 | 1,444 | 39.4 |

| Against 2.10.0 | Reputation (mean, 95 % CI) | Runs better / worse / same | Shipments a run (95 % CI) | Stars (95 % CI) |
| --- | --- | --- | --- | --- |
| fix A | −0.76 ± 1.09 | 50 / 55 / 255 | +1.2 ± 1.4 (+0.4 %) | +0.01 ± 0.03 |
| fix B | −0.88 ± 0.96 | 36 / 43 / 281 | +1.0 ± 1.5 (+0.3 %) | +0.01 ± 0.02 |
| 3.0 | −0.31 ± 1.62 | 165 / 178 / 17 | −0.4 ± 3.3 (−0.1 %) | −0.01 ± 0.04 |

By player, 2.10.0 against 3.0:

| Player | Runs | Reputation 2.10.0 → 3.0 | Difference (95 % CI) | Shipments (95 % CI) | Stars 2.10.0 → 3.0 | Passes 2.10.0 → 3.0 | Game overs |
| --- | --- | --- | --- | --- | --- | --- | --- |
| grow | 90 | 88.4 → 90.5 | +2.1 ± 3.4 | +3.9 ± 6.7 | 2.63 → 2.69 | 9,827 → 107 | 1 → 0 |
| grow7 | 90 | 89.0 → 87.2 | -1.9 ± 3.2 | -2.5 ± 8.2 | 2.78 → 2.69 | 11,248 → 168 | 0 → 2 |
| grow8 | 90 | 86.2 → 85.1 | -1.1 ± 4.4 | -2.9 ± 7.7 | 2.69 → 2.62 | 11,556 → 161 | 0 → 0 |
| idle | 90 | 78.5 → 78.1 | -0.4 ± 1.1 | -0.1 ± 1.4 | 0.82 → 0.89 | 472 → 5 | 0 → 0 |

By challenge:

| Challenge | Runs | Reputation 2.10.0 → 3.0 | Difference (95 % CI) | Shipments (95 % CI) | Stars 2.10.0 → 3.0 | Passes 2.10.0 → 3.0 | Game overs |
| --- | --- | --- | --- | --- | --- | --- | --- |
| audit-day | 24 | 90.1 → 88.1 | -2.0 ± 4.5 | +2.7 ± 5.1 | 1.38 → 1.38 | 1,906 → 11 | 0 → 0 |
| cold-start | 24 | 81.4 → 85.9 | +4.5 ± 7.3 | -3.2 ± 11.3 | 2.25 → 2.25 | 2,572 → 88 | 0 → 0 |
| dangerous-goods | 24 | 85.7 → 88.7 | +3.1 ± 5.8 | -5.1 ± 9.7 | 2.33 → 2.25 | 1,215 → 38 | 0 → 0 |
| empty-shelves | 24 | 80.7 → 84.8 | +4.1 ± 4.7 | -3.5 ± 7.4 | 1.92 → 1.75 | 2,066 → 53 | 0 → 0 |
| express-lane | 24 | 84.3 → 79.8 | -4.4 ± 10.2 | +2.5 ± 13.7 | 2.00 → 1.96 | 3,132 → 3 | 0 → 0 |
| flagship | 24 | 79.3 → 81.8 | +2.4 ± 5.5 | -4.0 ± 7.1 | 2.38 → 2.25 | 757 → 24 | 0 → 0 |
| full-house | 24 | 81.0 → 83.0 | +2.0 ± 10.8 | -1.9 ± 11.7 | 2.17 → 2.25 | 3,523 → 0 | 0 → 0 |
| make-it-pay | 24 | 90.8 → 90.6 | -0.2 ± 4.9 | +15.5 ± 21.0 | 2.42 → 2.42 | 3,077 → 10 | 1 → 0 |
| national-account | 24 | 85.0 → 84.7 | -0.3 ± 4.3 | -3.0 ± 9.7 | 2.38 → 2.46 | 777 → 45 | 0 → 0 |
| peak-rush | 24 | 90.0 → 90.2 | +0.2 ± 2.3 | -2.2 ± 16.4 | 2.21 → 2.42 | 5,882 → 6 | 0 → 0 |
| pharma | 24 | 86.1 → 83.1 | -3.0 ± 3.8 | +0.7 ± 14.1 | 2.50 → 2.54 | 2,409 → 99 | 0 → 0 |
| shoestring | 24 | 78.2 → 69.6 | -8.5 ± 11.5 | -11.2 ± 14.0 | 2.33 → 2.33 | 2,234 → 10 | 0 → 2 |
| spot-market | 24 | 91.9 → 90.4 | -1.5 ± 2.3 | +9.5 ± 18.6 | 2.38 → 2.38 | 1,134 → 2 | 0 → 0 |
| the-big-one | 24 | 87.7 → 86.5 | -1.3 ± 2.3 | -2.6 ± 8.0 | 2.50 → 2.42 | 1,269 → 49 | 0 → 0 |
| turnaround | 24 | 90.7 → 91.2 | +0.5 ± 2.1 | +0.0 ± 12.7 | 2.33 → 2.29 | 1,150 → 3 | 0 → 0 |

Every per-challenge interval includes zero. The runs under reputation 50 differ by build: 3.0 rescues five of 2.10.0's
six (Cold start round 8 seed 2 17.6 → 93.7, Dangerous goods grow seed 1 29.7 → 95.6, Express lane grow seed 99 48.2 →
93.1, Flagship grow seed 99 38.0 → 69.5, Full house round 8 seed 1 29.4 → 82.0) and has nine of its own, three of them
on Express lane, where the reverted fixes also lost runs. The two 3.0 game overs are Shoestring with the round-7
player, seeds 1 and 99 (2.10.0 has seed 99 at reputation 29.9).

The 441 passes left are the bounded last resorts. Traced in one Pharma run: a gate-lane follower into its leader, a
leaving truck against one heading for a door, a truck heading for a door through a parked one in the north yard, a
leaving truck against an arriving one in the gate lane.

### 5.3 The 198 unseen runs (VERIFIED)

| | 2.10.0 | 3.0 |
| --- | --- | --- |
| Passes | 26,102 | 358 |
| Overlap measured as boxes (game h) | 125.8 | 5.8 |
| Overlap with round-ended outlines (game h) | 200.0 | 43.5 |
| Yard locks | 1 (Peak rush, round 7, seed 9001) | 0 |
| Game overs | 1 (the same run) | 0 |
| Runs under reputation 50 / 20 | 8 / 1 | 3 / 1 |
| Mean reputation | 87.6 | 89.0 (+1.43 ± 2.34; 103 better, 91 worse) |
| Mean shipments | 422 | 420 (−2.8 ± 5.8, −0.7 %) |
| Mean stars | 2.79 | 2.75 (−0.04 ± 0.06) |
| Stands of 10 game min+ | 789 | 1,001 |
| Time on site (game min) | 41.6 | 41.5 |

| Challenge | Runs | Reputation 2.10.0 → 3.0 | Difference (95 % CI) | Shipments (95 % CI) | Stars 2.10.0 → 3.0 | Passes 2.10.0 → 3.0 | Game overs |
| --- | --- | --- | --- | --- | --- | --- | --- |
| audit-day | 12 | 87.8 → 90.6 | +2.7 ± 7.7 | +3.8 ± 17.3 | 1.42 → 1.17 | 1,358 → 6 | 0 → 0 |
| cold-start | 12 | 89.5 → 90.0 | +0.4 ± 3.0 | -11.5 ± 15.1 | 3.00 → 3.00 | 1,731 → 110 | 0 → 0 |
| dangerous-goods | 12 | 90.3 → 91.8 | +1.5 ± 2.8 | +6.8 ± 9.3 | 2.92 → 2.92 | 904 → 31 | 0 → 0 |
| empty-shelves | 12 | 87.1 → 86.1 | -1.1 ± 6.4 | -8.3 ± 7.8 | 2.33 → 2.17 | 1,271 → 44 | 0 → 0 |
| express-lane | 12 | 87.1 → 89.1 | +2.1 ± 6.9 | +6.2 ± 19.3 | 2.50 → 2.42 | 2,082 → 1 | 0 → 0 |
| flagship | 12 | 85.4 → 82.6 | -2.8 ± 5.5 | -4.3 ± 5.8 | 3.00 → 2.92 | 473 → 9 | 0 → 0 |
| full-house | 12 | 74.1 → 90.3 | +16.1 ± 13.1 | -9.7 ± 13.4 | 2.75 → 2.92 | 2,578 → 0 | 0 → 0 |
| make-it-pay | 12 | 93.8 → 91.5 | -2.3 ± 5.3 | +0.9 ± 27.3 | 3.00 → 3.00 | 957 → 7 | 0 → 0 |
| national-account | 12 | 92.2 → 90.3 | -1.9 ± 4.3 | +7.3 ± 21.4 | 3.00 → 2.92 | 452 → 29 | 0 → 0 |
| peak-rush | 12 | 85.7 → 89.6 | +3.9 ± 13.0 | +3.8 ± 28.2 | 2.83 → 2.83 | 6,156 → 10 | 1 → 0 |
| pharma | 12 | 87.3 → 91.0 | +3.7 ± 6.9 | +2.8 ± 12.2 | 2.92 → 3.00 | 1,644 → 56 | 0 → 0 |
| shoestring | 30 | 83.9 → 87.8 | +4.0 ± 9.7 | -21.3 ± 20.7 | 2.93 → 2.90 | 3,836 → 22 | 0 → 0 |
| spot-market | 12 | 94.3 → 87.0 | -7.3 ± 10.4 | +1.8 ± 38.2 | 3.00 → 2.83 | 924 → 3 | 0 → 0 |
| the-big-one | 12 | 88.6 → 86.1 | -2.5 ± 8.3 | -4.6 ± 10.4 | 3.00 → 3.00 | 856 → 25 | 0 → 0 |
| turnaround | 12 | 92.1 → 93.2 | +1.1 ± 7.2 | +12.0 ± 38.1 | 3.00 → 3.00 | 880 → 5 | 0 → 0 |

The lock on seed 9001 is a second YARD-LOCK3: 2.10.0's gate jams, trucks pass 2,749 times, the longest stand is 7 game
hours and the run ends in a game over at reputation 46.8 with 564 shipments; 3.0 makes 670 shipments, three stars,
reputation 81.6, with 4 passes.

### 5.4 The peaks suite (VERIFIED)

Against the 2.10.0 baseline (`tests/fixtures/peaks/baseline-hub.json`, which 2.10.0 reproduces exactly), 3.0 fails
seven gates: grown median reputation 84.8 (baseline 91.3) and on time 86.6 % (91.1 %), regional10 reputation 67.7
(80.6), on time 72.3 % (81.3 %) and dock dwell p95 66.1 game min (60.2), regional4 dwell p95 50.6 (46.9), grow-reload
dwell p95 31.3 (28.1). No collapse, invariant, orphan or economy fault; every reload identical.

The gates compare medians of six seeds to within 3 points. To see whether that can tell a rule change from chance,
2.10.0 was run again with only its player's decisions moved 7 ticks later, and all three scenarios were run on 24 seeds:

| Reputation | 2.10.0 | 2.10.0, player 7 ticks later | 3.0 |
| --- | --- | --- | --- |
| regional10, median of the 6 gate seeds | 80.6 | 73.5 | 67.7 |
| grown, median of the 6 gate seeds | 91.3 | 85.8 | 84.8 |
| regional10, 24 seeds, paired difference with 2.10.0 | | −1.8 ± 7.2 (mean change 13.1 a seed) | −1.5 ± 7.4 (13.7) |
| grown, 24 seeds | | −6.1 ± 8.1 (10.3) | −2.3 ± 2.4 (4.7) |
| regional4, 24 seeds | | +0.6 ± 2.2 (4.6) | −0.8 ± 2.6 (4.8) |

The timing control fails the same gates. In regional10 the trucks' yard times are the same in both builds (in p50 12
and out p50 6.8-7 game minutes on every seed) and the gate queue is shorter in 3.0; what moves is which forklift breaks
down where and which loads run late, as it does under the control. The 3.0 baseline is recorded in
`peaks-baseline-3.0.json` here (recorded twice, identical, and a third time at the branch tip, identical again) and, on
Andrew's yes, replaces `tests/fixtures/peaks/baseline-hub.json`.

### 5.5 Long careers (VERIFIED)

`wareflow-sim career 1200 <seed> 0.85 120 unit decide hybrid network`: 50 game days, two sites, the career player.

| Seed | 2.10.0 | 3.0 |
| --- | --- | --- |
| 20481 | level 10, $4.08M, reputation 93.2 | level 10, $4.06M, reputation 86.0 |
| 3 | level 10, $4.14M, 87.1 | level 9, $3.19M, 84.6 |
| 7 | level 10, $4.20M, 88.1 | game over at level 8 (day 32) |
| 99 | game over at level 7 (after day 31) | level 10, $4.57M, 45.6 |

No yard stuck at any point in either build; no quiet spells. The 3.0 seed-7 career was replayed to day 32 and saved
(`hub-stall-career-seed7-day32.json.gz`): its home hub had every sort lane full, 52 cages on the conveyor, seven
forklifts idle with no job, three inbound trucks held at the doors and fifteen at the truck stop, and an empty yard
road. It fits the carried HUB-DOOR-HOLD (HYPOTHESIS; HUB-STALL in the roadmap). An earlier 3.0 build did lock a
career's gate (seed 20481, day 5); that is why the last rule exists, and `ALockNoBackUpUndoesStillEnds` replays it.

### 5.6 Shoestring (VERIFIED)

On the first 12 seeds with the round-7 player 3.0 looked worse (mean reputation 66.8 against 84.5, two game overs),
further than the timing control moved (86.1). On 30 seeds it is level: +0.4 ± 11.7, median 0, 14 runs better and 14
worse; under reputation 50: 3.0 3, 2.10.0 5. Seed 1 shows how these runs split: both builds play the same to day 2
23:00, then 2.10.0 buys an $8k upgrade where 3.0 signs a ninth contract, staging fills and the site goes under.

### 5.7 Cost (VERIFIED)

- Whole tick on a saved Peak rush yard with 15 trucks, best of 7, two rounds each: 2.10.0 53.4 and 55.4 µs, 3.0 55.8
  and 56.3 µs (within this PC's noise); garbage 74.8 → 65.4 KB a tick.
- Per system on a saved busy site (The Big One, round 8): the truck system's garbage 2.9 → 0.8 KB a tick. Of the yard's
  own time, the look ahead (unchanged from 2.10.0) is the largest part (YARD-PERF).

### 5.8 Tests and gates (VERIFIED)

- Full suite on `2d31f32`: 1,501 passed, 0 failed, 25 skipped (31 min). The yard tests (`Yard30`, 4) again on `c80e8c2`.
- `ALockNoBackUpUndoesStillEnds` fails on `6ffa8cb` (the commit before the rule) and passes after it.
- `TheUnseenDockLaneLockClears` plays the unseen seed-9001 run from 2.10.0's save at day 15 00:00 (fixture
  `saves/v2.10.0-yard-lock-pr9001.json`): in 3.0 the two leaving trucks are off the site within the game hour with no
  pass and no overlap; played on by the 2.10.0 build, both still stand in each other's way at 02:00.
- The C# game's own recordings re-recorded (11 of 12 moved; invariants identical).
- Acceptance 19/19 and `soak 30 --gate` passed.
- The Unity project imported and compiled headless with Unity 6000.6.12f1 (79 s; `WareFlow.Game.dll`, no errors). The
  four settings files Unity rewrote (key order and line endings) were reverted.

## 6. The 3.0 roadmap

Ranked by priority, then by value for the effort. P0 blocks 3.0; P1 is what players feel most; P2 depth and polish; P3
later. SIM marks a change that moves the recordings or the peaks baseline. The same table, filterable, with the
evidence behind it, is the roadmap page (`roadmap-3.0.html`).

| ID | Priority | Area | What | Evidence | Effort |
| --- | --- | --- | --- | --- | --- |
| YARD-ROW | P0 | Yard | Ship the yard's right of way (this branch). Trucks give way, back up out of a lock and never drive into each other; YARD-LOCK3 cannot form. The 3.0 peaks baseline is swapped in with it (PEAKS-GATE says why the 6-seed gates fail); add YARD-UI below so a player can see why a truck stands. | VERIFIED 360 play-outs: passes 33,103 → 441, trucks deep inside each other 110 → 4.3 game hours, reputation −0.3 ± 1.6, shipments −0.1 % (±1.0 %); 198 unseen runs: passes 26,102 → 358, runs under reputation 50: 8 → 3; no lock in either; 1,501 tests pass | S, SIM |
| SAVE-FWD | P0 | Release | Save forward compatibility, carried from 2.10. An older build still drops a newer build's fields at its next save: nothing in the sim keeps unknown fields (`[JsonExtensionData]` is used nowhere). 3.0's four new truck fields are harmless to lose, as a truck just decides again, but the next new field may not be. Land it before Steam betas let players move between versions. | VERIFIED 2.10 audit (readiness #1, #2); CODE-READ no use of `JsonExtensionData` in `Sim/` | M |
| PLAYER-CI | P0 | Release | Build and smoke-test the Unity player in CI. The CI tests the headless sim (every pull request; nightly the whole suite and the peaks suite) but nothing builds the game itself, and `windows.yml` still builds the 1.x Electron app. A Windows player build on pull requests that touch `unity/`, with a scripted start, a saved career loaded, 60 s played and a clean quit, catches a broken scene or asset before a release does. | CODE-READ `.github/workflows`: unity-sim.yml, windows.yml; VERIFIED a headless import and compile of the project took 79 s here | M |
| YARD-UI | P1 | Yard | Say why a truck stands. Its panel reads "Heading to Dock 2" while it gives way or backs up. Show "Giving way to TRK-…" and "Backing up for TRK-…" (both are in the save already), and count giving-way minutes among the day report's traffic causes. Do it with YARD-ROW. | CODE-READ `Describe.TruckActivity` has no such line; only the yard tractor says "Giving way" | S |
| PEAKS-GATE | P1 | Release | The peaks gates cannot tell a change from chance. They judge 6-seed medians to 3 points, and 2.10.0 itself fails them when only the scripted player's timing is nudged by 7 ticks (regional10 reputation 80.6 → 73.5, grown 91.3 → 85.8), as 3.0 does. On 24 seeds, paired by seed, neither differs from 2.10.0. Judge on 24 seeds with a paired test, and report a timing-nudged run beside every change as the yardstick for noise. | VERIFIED peaks suite on both builds; 24 seeds × regional10, grown, regional4 × 2.10.0, 2.10.0 nudged, 3.0 | S |
| HUB-STALL | P1 | Simulation | A hub can stall for good late in a career. The 50-day 3.0 career that went bankrupt (seed 7) stood at day 32 with every sort lane full, 52 cages on the conveyor, seven forklifts idle with no job, three inbound trucks held at the doors and fifteen at the truck stop; on-time had fallen to 32 %. Its yard was clear. It fits the carried HUB-DOOR-HOLD (a conveyor door held while its room is full); the save is in the brief for the next thread. | VERIFIED the career's day-32 save (`briefs/yard-3.0/hub-stall-career-seed7-day32.json.gz`); HYPOTHESIS the cause | M, SIM |
| CAREER-FAIL | P1 | Economy | A long career can still be lost late, with no warning that helps. One of four 50-day scripted careers on 2.10.0 (seed 99, two sites) went bankrupt at level 7 after day 31: on-time fell to 61 % on both sites, clients 8 → 2, and running costs stayed above revenue from day 21. Show the player the trend (a site losing money for days), and a way out: sell forklifts, mothball a site. | VERIFIED `wareflow-sim career 1200 99 … hybrid network` on 2.10.0; 3.0: one of four (seed 7) at level 8, its hub stalled (HUB-STALL) | M, SIM |
| REP-SCALE | P1 | Economy | Reputation still crashes at scale. Five-day snapshots of 2.10.0 careers: 12 and 21 (seed 20481, days 31 and 41), 38 (seed 7, day 46), 44 (seed 99, day 31), each a fall from 80-90 within days. Several clients leaving together each cost 6 points. | VERIFIED 4 careers × 50 days on 2.10.0 | M, SIM |
| SIM-GC | P1 | Performance | The sim makes 22-27 KB of garbage a tick on a busy site and 75 KB on a 15-truck peak yard (65 KB in 3.0). On the busy site: forklifts 7.3 KB, staff 4.3, conveyors 3.9, trucks 2.9 (0.8 in 3.0), the tick's context 1.7. At top speed that is megabytes a second for Mono's collector. Reuse lists in those systems the way the yard now does. | VERIFIED per-system probe on a saved busy site (The Big One, round 8 player); whole-tick on a Peak rush save | M |
| IL2CPP | P1 | Performance | The Windows player runs on Mono: only Android is set to IL2CPP and the build script does not switch it. IL2CPP usually runs code like the sim's much faster. Bench top speed on a level-8 site both ways before deciding. | CODE-READ `ProjectSettings.asset` scriptingBackend, `BuildTools.cs`; HYPOTHESIS the gain | M |
| TRAFFIC-MESH | P1 | Graphics | Carried from 2.10: road traffic builds a lorry's mesh the first time its look appears (8-34 ms that frame), the largest frame spike left. Build the looks ahead, a few a frame. | VERIFIED 2.10 audit; not measured again | S |
| HUD-REDRAW | P1 | Performance | Carried from 2.10: the HUD panel redraws in full every 0.4 s on a busy site (6.7-7.5 ms). Skip sections whose content has not changed. | VERIFIED 2.10 audit; not measured again | M |
| PLAYTEST | P1 | Release | Nobody has played 2.x by hand since the audit; every gameplay number is from scripted players. Play one parcel hub career and one classic career to level 5 on the 3.0 candidate, watching the yard at the gate. | NOT RUN (needs Andrew at the PC) | S |
| REND-GRD | P2 | Graphics | Try Unity's GPU Resident Drawer. It is off (`m_GPUResidentDrawerMode: 0`) though the PC renderers already use Forward+, which it needs, and every pallet on site is a GameObject of its own (`WorldPallets`), which it can draw instanced. Bench the Intel GPU and the 5070 Ti before keeping it. | CODE-READ PC_RPAsset, PC_Renderer*; NOT RUN the gain | S |
| YARD-PERF | P2 | Performance | The yard checks every pair of trucks: a truck's look ahead takes 28 µs a tick on a busy yard, more than the rest of the right of way together. A grid of who is where keeps the cost flat as sites grow. | VERIFIED sub-probes in `TruckSystem.Drive` | S |
| YARD-GATE | P2 | Yard | The gate is the yard's narrowest point at peak. The longest waits in Peak rush, in both builds, are trucks on the road behind a truck at the barrier that has nowhere to go; road waiting costs about 90 reputation points a run either way. A second entry lane, or a holding loop inside the fence, is the real remedy. | VERIFIED stand logs and reputation by cause, Peak rush, 6 seeds, both builds | M, SIM |
| ECON-RUNAWAY-2 | P2 | Economy | Carried, and still true on 2.10.0: cash $2.15-2.48M at level 8 (day 31), $3.4-3.7M on day 46, $4.08M after 50 days (seed 20481). Decide together with CAREER-FAIL: the same careers run away on three seeds and go under on the fourth. | VERIFIED 4 careers × 50 days on 2.10.0. Andrew: how hard the late game squeezes | S, SIM |
| CHAL-STARS | P2 | Gameplay | Stars do not sort good play from bad: with the growing players on 2.10.0 seven of fifteen challenges gave three stars every time; Audit day none, and doing nothing scored more there (1.83 stars) than growing (1.30). | VERIFIED 450 growing-player and 90 idle play-outs on 2.10.0 | XS |
| SHOESTRING | P2 | Gameplay | Shoestring turns on a single decision: one run in six with the round-7 player ends under reputation 50 in either build (2.10.0 5 of 30 seeds, 3.0 3 of 30). Seed 1: both builds play the same to day 2 23:00, then 2.10.0 buys an $8k upgrade where 3.0 signs a ninth contract; staging fills, cash goes, game over. Show the capacity forecast when a contract is signed on a tight budget. | VERIFIED 30 seeds × round 7 player on both builds; HYPOTHESIS the forecast helps a person | S, SIM |
| ECON-REAL | P2 | Economy | Carried: the real business books looked lean in one 8-day career. Measure 4 seeds over 20+ days before tuning. | one seed only | S |
| HUB-FLOW | P2 | Simulation | With HUB-STALL, the other carried hub items: sorter accidents take whole sort shifts off with no fallback (HUB-SORTERS); a conveyor door stays held while its room is full (HUB-DOOR-HOLD); cages only a special room takes stay in the chutes once that room is full (from 2.9). | HYPOTHESIS / CODE-READ (2.10 audit, 2.9 notes); not re-run | M, SIM |
| STAFF-TIME | P2 | Simulation | Carried staff items: take breaks while the forklift charges (CHARGE-BREAK), let a low forklift take the charger of an idle one at 90 % (CHARGER-BUMP), and size checkers to the docked trucks (CHECKERS, half their paid hours idle). | VERIFIED 2.10 audit; throughput within noise, run 12 seeds first | S, SIM |
| UNITY-LTS | P2 | Release | Move to the Unity 6.7 LTS line when it is out, on a branch with the bench. | 2.10 audit | M |
| STEAM | P2 | Release | The Steam decisions waiting since 2.3 (store page, depots, Steamworks achievements). The SteamPipe scripts and the Steam player build exist; SAVE-FWD and PLAYER-CI should come first. | Andrew | S |
| YARD-PLAN | P3 | Yard | If 3.x adds a second gate or more lanes: a yard planner that books stretches of lane ahead of each truck (reservations, as in warehouse robot fleets), instead of local right of way. Not needed for today's yard. | design note (section 3 of the report) | L, SIM |
| REC-TOOL | P3 | Release | One command that re-records the C# game's recordings and says what moved. This change moved 11 of the 12 recordings; doing it by hand means editing twelve test files and back. | VERIFIED this branch | S |
| TOOLS-UAC | P3 | Release | Carried: tool updates that need an administrator. | Andrew at the PC | XS |

## 7. Not verified

- NOT RUN: a truck backing up, seen in the game. The reversing lamps, alarm, mirrors and springs compile; nobody has
  watched one. No player build and no graphics or Intel bench of this branch (the sim's cost is level and nothing else
  that draws changed).
- NOT RUN: play by hand. Every gameplay figure comes from scripted players.
- The acceptance suite ran on the code before `c80e8c2`, which changes no sim result.
- HYPOTHESIS: why the seed-7 hub stalled; what IL2CPP and the GPU Resident Drawer would gain.
- CODE-READ: SAVE-FWD, PLAYER-CI, IL2CPP, REND-GRD and YARD-UI.

## 8. Rollback

All of it is commits on a local branch; main is untouched. To take the code out after a merge, revert the branch's code
commits (`c80e8c2 2d31f32 98ab1b3 5fc4cc0 6ffa8cb a707023` and the test that follows the brief). Saves made with 3.0 open in 2.10.0 and play on (the four
truck fields are dropped and the trucks decide again).

## 9. In this folder

| File | What it is |
| --- | --- |
| `README.md` | this report |
| `roadmap-3.0.html` | the roadmap page |
| `01-lock-2.10-10-49.png`, `02-right-of-way-3.0-10-48.png`, `03-right-of-way-3.0-10-49.png` | the pictures above, drawn by the debugging tool from the saved run |
| `peaks-baseline-3.0.json` | the peaks baseline recorded on 3.0 (now also `tests/fixtures/peaks/baseline-hub.json`) |
| `hub-stall-career-seed7-day32.json.gz` | the 3.0 career whose hub stalled, saved at day 32 (played by the scripted career player, not a person) |
