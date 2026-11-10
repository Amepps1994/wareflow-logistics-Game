# WareFlow gameplay depth, round 3: running a site, not just watching it

Built on branch `claude/project-thread-l7pard` off main `bb5b5c8` (2.3.0), on Andrew's PC in `.worktrees\depth-3`. Nothing is
pushed. Three sibling threads run beside it (graphics, realism, new game elements); this one deepens systems the game
already has, so it adds no new tab, no progression and no scenario.

Every change is its own commit with its own tests (`unity/Sim/WareFlow.Sim.Tests/Depth3/`). Every new save field is
optional and missing until used, so 2.3.0 careers, 2.x saves and 1.x exports load and play as before. Nothing new draws
from the game's random stream; a career that never touches the new choices plays exactly as 2.3.0 does.

## The research behind it

Real warehouses (3PL rate cards, labour planning, yard and energy practice) and the management games best known for
depth point the same way: depth comes from running costs the player chooses to spend, from clients whose demands change,
and from space and people as limited resources, with every lever costing something somewhere else.

- **Labour.** Wages are a warehouse's largest cost. Pay against the local market drives retention, absence and the
  quality of hires; piece-rate incentives raise output and, by the safety literature, fatigue-related errors and
  incidents. Cross-training buffers absences (Two Point Hospital's training room teaches staff new traits for a fee).
- **Equipment.** Short-term forklift hire is the standard way to cover a peak or a new contract without capital.
- **Clients.** 3PL accounts grow mid-contract (volume flex), and warehouses rank their accounts; dead stock occupies
  space and is sent back.
- **Energy.** Sites buy power flat or on time-of-use rates and schedule battery charging round the evening peak.
- **Design.** Frostpunk's binding laws and Two Point Hospital's staff traits show choices that commit the player and
  are paid for elsewhere; tycoon reviews warn against contract complexity, so each lever here is one card or one switch.

## What was built

| Commit | Feature | Where | What the player gets | Moves the game? |
| --- | --- | --- | --- | --- |
| 4ba1e0c | Pay and the pallet bonus | Staff tab → Pay and bonus | Below market (−10% wages, welfare −10, more sick calls), market (as built), above (+10%, welfare +8, fewer sick calls, hires with 8 h experience); a cut strains every Expert a step per level. A per-shift pallet bonus: $1.50 a pallet, the crew 6% faster, near misses come sooner | No (market, no bonus) |
| 5da5a80 | Courses | Person panel → Courses | One course per person teaches a second strength that stacks on their trait (Eco driving, Pallet handling, Fast counting, Gate systems, Scanning, Time management); away from a training centre it costs their next shift; eases an Expert's strain | No |
| fc2bde9 | Forklift hire | Upgrades → Fleet; the forklift's panel | $420 a day, billed ahead; an operator called in; handed back when free, no refund; serviced by the hire company; up to 3, within the fleet's room | No |
| 3f8f4ce, e46a7ca | Clients who ask for more | Contracts tab → the client's card | From day 5, a well-served client may ask for 25-40% more for the rest of the term, with the busiest hour now and with it; take it on, ask 8% more a pallet (agreed as often as a counter-offer), or let it pass | No (unless taken on) |
| 83450e2 | Energy and charging | Upgrades → Warehouse | Flat rate (as built) or time-of-use (55% overnight, 170% 16:00-20:00), once a day; charging as needed, night top-up to 80%, or that and off the chargers at the evening peak unless below 12% | No (flat, as needed) |
| 1797cfc | Key accounts | Contracts tab → the client's card | A key account's work goes ahead of other clients' (+14 in dispatch; express is +10); one, plus one per account manager, up to 3 | No |
| 9c21a8c | Slow stock | Stock tab → Slow stock | A running client's product sitting a day unordered in the racks can be sent back, a truckload at a time, at the $20 handling fee, two pallets kept | No |
| 835cb99, c961859 | Pictures and touch-ups | | HudShot steps depth:... for the batch pictures; the HUD touched up from them (a hired forklift's panel shows its hire in place of Service) | No |
| c835c5b | All the choices together | | Depth3/PlayTests: a day and a half with every new choice taken keeps its invariants and its save | No |

## Checks

- Unit tests on main bb5b5c8: 1,153 passed, 0 failed, 25 skipped (1,178). At the tip c835c5b: 1,194 passed, 0
  failed, 25 skipped (1,219), with 41 new tests in `Depth3/`. No recording of the 1.x game or of the C# game moved
  (the client asks start on day 5 so the 1.11.0 test save, which plays through day 4, keeps its recording).
- Acceptance: 19 of 19.
- Peaks against `tests/fixtures/peaks/baseline-hub.json`: gates pass, and every value is equal: 130 of 130 summary
  values and 144 of 144 per-run values (36 runs: reputation, on time, net and shipments). The bot never takes the new
  choices, so this shows a career that leaves them alone plays exactly as 2.3.0.
- `Depth3/PlayTests`: a day and a half with every choice taken at once (pay above the market, the bonus on all three
  shifts, time-of-use with the peak avoided, a forklift on hire, a key account, an operator on a course) keeps every
  invariant, never goes bankrupt, and its save reads back and saves again as the same career.
- The Unity game code compiled against Unity 6000.6.8f1's assemblies; the Windows player built at the tip (177 MB), its
  smoke check wrote its picture with 0 errors logged, its save check loaded back 5 of 5 points as saved, and the Steam
  scripts' self-test passed 111 of 111.
- HUD pictures taken in the editor's batch mode (below). Not checked: a person playing these choices; a frame-rate
  bench (nothing new is drawn in the world).

## Pictures

`pictures/` holds the HUD as a player sees it (HudShot, a new classic game at 10:29 on day 1, each choice made with the
`depth:...` steps): the Staff tab's Pay and bonus (above the market, the evening shift on the bonus), a forklift
operator's Courses before and after booking one, the Upgrades tab's Hire a forklift card with FL-03 on hire and that
forklift's own panel (Hand back, On hire), Energy and charging on time-of-use with the night top-up, a client card as a
key account with its ask for 30% more open, and the Stock tab's Slow stock.

## Left for later

- The numbers are first passes, built the recommended way, each one constant in its Config file: pay ±10% with welfare
  −10/+8, the bonus at $1.50 a pallet for +6%, hire at $420 a day, time-of-use at 55% and 170%, asks on about two days
  in five from day 5, the key account's +14, slow stock from six pallets a day old.
- Not built: overtime (operators are tied to forklifts, so holding a crew back adds little until hire puts spare
  forklifts on site), cycle counting at night, storage charges per pallet-day (they would change every client's
  economics and need a balance pass of their own).
- Not checked: a person playing the new choices end to end. The peaks bot never takes them, so the peaks gates prove
  only that nothing changed for a player who leaves them alone. Nothing new is drawn in the world (HUD only), so no
  frame-rate bench was run.

## Merging

Almost everything is in new files. Shared files get hooks of one to three lines: StaffSystem (paces through
PolicySystem.CrewPace, trait effects through EffectsOf, pay in wages, welfare and hires), SafetySystem (the near-miss
cooldown, line ~122; the new-elements thread's accident perk is on ~139), WarningSystem (sick-call weight, the charge
threshold), ForkliftSystem (the bonus at a drop, the charging cost), TaskSystem (the key account boost), ContractSystem
(asks cleared at a renewal, returned stock not called off), Maintenance (TakeOffFleet, hired forklifts never wear),
OperationsCommands (the next forklift number), Simulation (two systems), the models (optional fields at the ends of
classes), and one-line calls from HudPages, HudPages2, HudSelectionFloor and HudShotHooks into Game/HudDepth3.cs. No
fixture was re-recorded; Network, EventKind and EventSystem are untouched.
