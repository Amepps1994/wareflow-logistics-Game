# WareFlow round 7: the office and the staff

Built on branch `claude/project-thread-80mleu` off main `76fd3ce` (2.6.1), on Andrew's PC in `.worktrees\office-7`.
Nothing is pushed. Four sibling threads run beside it (graphics and animation, levels and progression, gameplay
features, world realism); this one is "works for the office and staff": the site office (its rooms, desks and what the
people in it visibly do) and the staff side of the game (roles, management, how staff behave and are handled).

Everything new is opt-in or drawn only, and nothing new draws from the game's random stream: a site that does not hire
the new roles or make a shift lead keeps nothing new in its state, and every multiplier the new things touch is exactly
1 without them. So a classic career, every test scenario, the acceptance run and the peaks suite play exactly as on
2.6.1, and no fixture or peaks baseline was re-recorded. Old careers load (checked with careers made by 2.1 to 2.5,
Andrew's own 2.1.0 slot among them).

## What the office and the staff lacked, and what is built

| In a real warehouse | WareFlow 2.6.1 | Built here |
| --- | --- | --- |
| The office has a day: a morning operations meeting on yesterday's numbers, coffee, the printer, lunch, people walking over to each other's desks | Office staff walked in at 06:00 and sat typing until 14:00 | **The office's day**: a morning meeting, coffee, lunch in the kitchenette, the printer, and an errand or two for each role, seen in the world and said on the person's panel |
| A site HR advisor runs absence management, return-to-work talks and recruitment | No one: sick calls, resignations and hiring took their course | **HR advisor**, a new office role |
| A health and safety advisor keeps the risk assessments and walks the walkways (workplace transport is warehousing's biggest risk) | Barriers and training only | **Health and safety advisor**, a new office role |
| Every shift has a working team leader | Shifts ran leaderless outside the day shift's office | **Shift leads**: promote a Skilled or Expert person to lead their shift |
| The office shows what the company has achieved | Certificates and trophies lived only in panels | **Certificates framed behind reception, trophies on the counter** |
| Office rooms that are used | The first floor was rented but had nothing on it; the kitchenette came only with the second level | **The people office**, the kitchenette from the first level, filing cabinets, a noticeboard, a fire point |

## The office's day

Each office worker's day is planned from a hash of who they are and the day, laid out so their errands never overlap,
and where they are at a moment is read from the sim clock. It is drawn only: the simulation still has them at their
desks (so nothing in a save or a recording moves), the world draws them where the plan has them, a click finds them
there, and their panel says what they are doing.

| What | When | Who |
| --- | --- | --- |
| Morning meeting in the meeting room: yesterday's numbers and today's plan | 08:28 to about 08:45 | Everyone in, from the ground floor up (two or more people); the operations manager at the whiteboard |
| A coffee in the kitchenette (counter, kettle, coffee machine or the water cooler) | Twice a shift, around 07:00 to 08:00 and 09:45 to 10:40 | Everyone |
| Lunch, half an hour | From 11:00, staggered in fours: the two stools first, then the counter (at the desk while the office is a corner of the ground floor) | Everyone |
| The printer: delivery notes and loading lists, invoices | Three times (logistics), twice (accounts), once (others) | All but the manager and IT |
| Round to people's desks | Twice a shift | Operations manager |
| The server racks; sorting out someone's computer | Twice (with both floors); once | IT technicians |
| The filing cabinets | Twice | Accountants |
| A client call in the meeting room | Once, mid-morning to early afternoon | Account managers |
| Pinning the rota to the noticeboard; a talk at someone's desk | Once each | HR advisor |
| Checking the fire point; the safety notices | Once each | Health and safety advisor |

People walk round the furniture (the pod's west chairs by the west wall, the IT desk from behind, the meeting room's
far side round the table's end), at an easy indoor pace. The plan is kept until the day, the office's level or the
payroll changes, so the world, the labels and the panels read it at no cost each frame.

## The people office: HR and safety

Two office roles appended to the office's five (one of each), at $30 and $31 an hour for a rookie. They come with the
people office: once both floors are rented the office has nine desks, the two new ones in a glazed room off the
corridor under the manager's office (a visitor's chair across the HR desk, a cabinet, a first-aid box and the safety
board). Until then the Staff tab does not list them (so the views read as on 2.6.1), and hiring one says why.

| Role | Per unit of strength (a rookie 1, an expert 1.6, an organiser a fifth more) | Floor |
| --- | --- | --- |
| HR advisor | Sick calls 30% rarer among the warned incidents; resignations on the real books 25% rarer; a post filled 25% sooner; a shift with nothing wrong eases its Experts from poor welfare (50) up, not only from good (66) | 55%, 65%, 60% |
| Health and safety advisor | The time before someone can be in another near miss 50% longer; 30% fewer near misses end in an accident; safety score +6 | accidents 55%; score +9 at most |

## Shift leads

One Skilled or Expert member of each floor shift can be made its lead (Staff tab → Shift leads, or their panel). A
lead keeps their own post and runs the shift round it, as a working team leader does.

| | |
| --- | --- |
| Pay | +$3 an hour, before the shift premium (+$3.30 evenings, +$3.90 nights) |
| While the lead is on site | Their shift's floor crew works 3% faster (after skill, trait, welfare, the bonus and the small hours) and its near-miss cooldown is 30% longer |
| Morale | A shift with nothing wrong eases its Experts from poor welfare up, as HR does; the lead is not worn down while leading; being made lead lifts their strain and takes back a notice they handed in |
| Rules | One lead a shift (a new one stands the old down); not the office, not an agency temp, not someone working their notice on the real books |
| Seen | A navy hard hat among the crew's white ones; a "Lead" tag by their name |

## The office fitted out

From the first level: the kitchenette's counter (kettle, coffee machine, microwave), fridge and water cooler; two
filing cabinets; the noticeboard (rota, notices, a safety card) and the fire point (two extinguishers and the sign) on
the kitchenette's corridor wall; the fire exit sign over the door, lit. The printer moved north of the meeting room's
door and the pod's pedestal out of the aisle, so the office's walks are clear. With both floors, the people office.
Behind reception, the certificates the site holds (ISO 9001, BRCGS, TAPA, GDP, ADR, each in its colour) hang framed
on a rail over the glass screen, and up to four of the company's trophies stand on the counter; the office is built
again when one is won or lapses.

## The HUD

* Staff tab: **Shift leads** (each shift's lead with a Stand down button, or a button making its most experienced
  Skilled person lead); the Site office lists HR and safety with what they are doing for the site; a "Lead" tag on
  names.
* Person panel: **Shift lead** (who leads the shift, make them lead or stand them down, with what it does); an office
  worker's activity line says what they are doing ("In the morning meeting", "Talking to Nora at their desk").
* Handbook (People and shifts): leads and the office's roles. Advisor: two first-time tips, "Shift leads" (from day 3,
  with someone to promote) and "The people office" (both floors rented, neither advisor hired), each opening the Staff tab.

## Pictures

All from the editor's HudShot (`o7:` steps in `Game/HudOffice7.cs`), classic site, both floors rented and every desk
filled, three certificates and three trophies given for the reception pictures. The "before" pictures are 2.6.1 with
the same set-up (only its seven desks).

| | Before (2.6.1) | After |
| --- | --- | --- |
| 08:35, the morning meeting | ![](pictures/01-morning-before.jpg) | ![](pictures/01-morning-after.jpg) |
| 11:42, lunch | ![](pictures/02-lunch-before.jpg) | ![](pictures/02-lunch-after.jpg) |
| Reception | ![](pictures/03-reception-before.jpg) | ![](pictures/03-reception-after.jpg) |
| Staff tab, Site office | ![](pictures/04-site-office-before.jpg) | ![](pictures/04-site-office-after.jpg) |

| After only | |
| --- | --- |
| The operations manager running the meeting (panel and label) | ![](pictures/05-meeting-panel.jpg) |
| The people office from the north: the safety board, the first-aid box | ![](pictures/06-people-office.jpg) |
| The HR advisor at a colleague's desk | ![](pictures/07-hr-visit.jpg) |
| The IT technician at the server racks | ![](pictures/08-it-servers.jpg) |
| A corner of the ground floor: a coffee in the kitchenette | ![](pictures/09-small-office-coffee.jpg) |
| Staff tab, Shift leads | ![](pictures/10-shift-leads.jpg) |
| A lead's panel | ![](pictures/11-lead-panel.jpg) |
| A shift lead (a dock checker) on their break in a navy hard hat | ![](pictures/12-lead-hat.jpg) |

## Checks

| Check | Result |
| --- | --- |
| Full suite (c1a43e5, the final code) | 1352 passed, 25 skipped, 0 failed of 1377 (50 min); no recording moved, none re-recorded |
| Full suite (2295148, before the people-office gating) | 1345 passed, 25 skipped, 7 failed of 1377: the C# views recording lists the office's roles, and the two new rows broke it in all seven scenarios; fixed by listing HR and safety only with both floors, after which ViewTests and the office tests pass (60 passed, 1 skipped) |
| `Office7/` tests | 18 passed: roles, desks, effects, rollback-safe saves, leads, the office's day through a whole day (inside the block, never faster than walking, back at the desk between errands), the meeting, advisor tips |
| `wareflow-sim acceptance` | 19/19 |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 36 of 36 runs and all 138 gate and summary values equal to the baseline |
| Old careers (8 saves made by 2.1.0 to 2.5.0, Andrew's 2.1.0 slot among them) | each loaded, the office rented if not yet, HR and safety hired where desks allowed, a lead made on every shift; 30 game hours with every view built each hour, invariants every sim second and 5 saves and reloads: 0 findings |
| Save and reload with the new things on (3 careers, 18 game hours, a reload every 3) | the reloaded run identical to the straight one at all 18 points |
| Game code against Unity 6000.6.8f1 | compiles, 0 errors; HudShot runs log no game errors |
| Windows player (2295148), smoke, save check, Steam self-test | 183.8 MB; 0 errors; 5 of 5; 111 of 111 |
| Frame-rate bench | not run: the bench scene has no office rented, so nothing new is drawn or computed there; with an office the new furniture is a few hundred boxes in the office's two meshes and the office's day is a cached plan per person |

Not done: a person playing a career with leads and the new roles by hand.

## Merge notes for the release thread

* Enums appended at their ends: `OfficeRole` and `StaffRole` gain `hr`, `safety`; `DeskRoom` gains `people`;
  `OFFICE_DESKS` gains indices 7 and 8. `StaffSystem.EmptyOffice` is unchanged (five keys), so new saves read as before
  until someone is hired.
* Sim files touched by a line or a few: `StaffSystem` (four pace calls now `ShiftPace`, two office text entries, the
  activity line), `StaffBreaks` (`ShiftPace`), `PolicySystem` (a per-person `NearMissCooldown`), `SafetySystem`
  (cooldown per person, accident chance, the advisor's score line), `WarningSystem` (sick weight), `BusinessStaff`
  (quit chance, recruiting time), `MoraleSystem` (`Look`), `OfficeEffects` (new fields), `Config/Staff` (tables,
  `MemberWage`), `Config/Office`, `Config/Courses`, `Layout/OfficeDesks`, `Model/People` (`lead`), `UiModel/StaffViews`,
  `UiModel/Handbook`, `UiModel/Advisor`. New: `Config/Leads`, `Systems/LeadSystem`, `Systems/OfficeDay`,
  `Commands/LeadCommands`, `UiModel/LeadViews`.
* Game files: `WorldPeople` (the office branch of `SyncPeopleModels`, a hat colour parameter), `WorldOffice`
  (furniture, the reception's site key), `Picking`, `Footprints`, `HudPages2` (one call, `NameLine`'s tag),
  `HudSelectionFloor` (one call), `HudHandbook` (the Staff tab link), `HudShotHooks` (`o7:`). New: `Game/HudOffice7`.
* `UiModel/Advisor` overlaps the gameplay-7 thread's edits (reported by the realism thread): mine is two ids appended
  to `IDS` and two self-contained `case` blocks at the end of `Make`; keep both sides.
* Tests: `Office7/` (roles, leads, office day, advisor tips); `LayoutTests.OfficeMatches` compares the original seven
  desks with its recording; `Ported/OfficeTests` expects nine desks with both floors.
* Rollback: 2.6.1 cannot read a save that holds an HR or safety advisor (it does not know the roles): let them go and
  wait a day for them to be struck off before going back. `lead` is ignored by 2.6.1.

## Left for later

* The first floor is still empty inside: the cutaway lifts it away with the roof, so furniture there would hang over
  the ground floor. Showing it needs a floor-by-floor cutaway (a rendering job).
* The office's day is drawn only, so a visitor at reception, a meeting the floor joins, or a manager walking the
  warehouse would need the simulation to move people (and re-recorded fixtures); worth doing once the parallel rounds
  have settled.
* Nobody has played a career with leads and the new roles by hand; the numbers (30% fewer sick calls, 3% pace, and so
  on) are first settings, sensible but not tuned in long play.
