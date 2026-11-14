# WareFlow round 8: the office and the staff

Built on branch `claude/project-thread-7xqhlx` off main `8f8144c` (2.7.0), on Andrew's PC in `.worktrees\office-8`.
Four sibling threads run beside it (graphics and animation, levels and progression, gameplay features, making the game
feel more real); this one is "works for the office and staff". Round 7 gave the office its HR and safety advisors,
shift leads, the office's own day and its fit-out; this round gives the leads something to run, gives the player a
way to look after the crews before they leave, and brings people from outside into the office.

Everything new is opt-in or drawn only, and nothing new draws from the game's random stream. A site that never turns
briefings on, gives no early rest day and so on keeps nothing new in its state, and every multiplier the new things
touch is exactly 1 without them, so a classic career, the test scenarios, the acceptance run and the peaks suite play
as on 2.7.0. No fixture or peaks baseline was re-recorded. Old careers load (checked with careers made by 2.1 to 2.5,
Andrew's own 2.1.0 slot among them).

## What is built

| In a real warehouse | WareFlow 2.7.0 | Built here |
| --- | --- | --- |
| Each shift starts with a short stand-up briefing (a "toolbox talk" or shift huddle): the plan for the shift and a safety point, run by the team leader at a board | Crews came in and went to their posts | **Start-of-shift briefings**, run by the shift lead at a briefing board in the break area |
| HR keeps an absence and wellbeing board: who is off and when they are back, who is booked off or leaving, who is struggling | Strain showed only on each person's panel, and a rest day could only be given once they had handed in their notice | **Absence and wellbeing board** in the Staff tab, and a **rest day given early**, before the notice |
| People come to the site office: the post and parcels, candidates for interview, the auditor | Only the staff ever went in | **Office visitors**: a courier each morning, interview candidates while a post is recruited for, the auditor on an audit's day |

## Start-of-shift briefings

Staff tab → Shift leads → **Start-of-shift briefings** (off as the game starts). With it on, every floor shift that has
a lead holds a 10-minute briefing before it starts:

| | |
| --- | --- |
| Who | The shift's floor crew; its lead runs it at the board on the break area's east wall, with a tablet |
| When | The last 10 minutes before the shift: the crew is called in 10 minutes earlier than usual |
| Cost | The extra paid minutes on site, and two crews share the car park a little longer (more people on the road at a small car park, which welfare feels) |
| Effect | While the lead is at work, the briefed shift works 2% faster and the time before someone can be in another near miss is 25% longer (on top of the lead's own 3% and 30%) |
| Seen | The crew gathered round the break table and the lockers, turned to the lead at the board; the lead's panel says "Running the evening shift's briefing", the crew's "At the evening shift's briefing with Bianca" |

A shift without a lead holds none and is called at the usual time. The advisor suggests briefings once a shift has a lead.

## Absence and wellbeing board

A new section in the Staff tab under the shift leads, read from the state as it stands (nothing is kept for it):

* **Away now**: off sick, on a rest day, on a course or off after an accident, each with when they are back.
* **Booked off**: rest days and courses still to come.
* **Leaving**: people who have resigned on the real books, and when they go.
* **Experts wearing down**: each strained Expert on the floor with a bar to their limit, why ("people parking on the
  road", "too few seats on break", "an accident on the floor") and a **Rest day** button.
* **Cover and recruiting**: agency temps standing in for sick calls, and posts being recruited for.

A rest day given early is free: their next shift off (staggered with their crew's others, as the notice card's is) and
two steps of strain eased; the crew runs a person short for that shift. Given at a notice, it is the notice card's rest
day. It is not offered to someone holding up, already off or booked off, or working their notice.

## Office visitors

Drawn only, as the office's day is: each visit is planned from a hash of the site, the day and what it is for, and
where the visitor is at a moment is read from the sim clock. They walk in on foot from the visitors' parking on the
road outside the gate.

| Who | When | Where |
| --- | --- | --- |
| A courier (purple polo) with the post and parcels | Each morning the office is rented, between about 09:25 and 12:00 | At the reception counter for 3 minutes |
| A candidate (navy jacket) | While the real books recruit for a post, once both floors are rented, inside the post's recruiting time and while the interviewer is at their desk all through it | Waits on a reception chair, then 25 minutes in the visitor chair across the HR advisor's desk (or the operations manager's without one) |
| The auditor (grey suit) | On an audit's day | Signs in at reception, sits in on the 08:30 morning meeting, then works through the records at the meeting table until the audit ends (on a reception chair while the office is a corner of the ground floor) |

## Pictures

From the editor's HudShot (`o8:` steps in `Game/HudOffice8.cs`), the classic site.

| | |
| --- | --- |
| 13:50, the evening shift's briefing: the lead at the board with the plan, the crew round the table | ![](pictures/01-briefing.jpg) |
| The lead's panel: "Running the evening shift's briefing at the board" | ![](pictures/02-lead-panel.jpg) |
| Staff tab: Shift leads with the briefings switch and the briefing under way | ![](pictures/03-briefings-switch.jpg) |
| Staff tab: the Absence and wellbeing board (one away, one booked off, two Experts strained) | ![](pictures/04-absence-board.jpg) |
| The courier at reception | ![](pictures/05-courier.jpg) |
| A candidate waiting at reception for an interview | ![](pictures/06-candidate-waiting.jpg) |
| The interview across the HR advisor's desk | ![](pictures/07-interview.jpg) |
| The auditor at the meeting table with the records | ![](pictures/08-auditor.jpg) |

## Checks

| Check | Result |
| --- | --- |
| `Office8/` tests | 11 passed: briefings off change nothing, the early call and the briefing at the board, the effects, save and reload, the Staff tab line, the advisor tip; the courier, the candidate (inside the vacancy's life, the HR advisor at their desk all through), the auditor; the board and the early rest day |
| Full suite (a3bd850) | 1429 passed, 25 skipped, 0 failed of 1454 (25 min); no recording moved, none re-recorded |
| `wareflow-sim acceptance` | 19/19 |
| `Office8/`, `Office7/`, view and Handbook tests (c1c51f2, the final code) | 59 passed, 1 skipped |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; all 144 run values of the 36 runs, the 4 gates and the 134 summary values equal to the baseline |
| Old careers (8 saves made by 2.1.0 to 2.5.0, Andrew's 2.1.0 slot among them) | each loaded; the office rented up to both floors where the building allowed, HR and safety hired, a lead on every shift, briefings on, an early rest day given every 8 hours where one could be; 30 game hours with every view built each hour, the visitors and the briefing read every 5 game minutes, invariants every sim second and 5 saves and reloads: 0 findings; briefings held on every save, the courier seen on every save |
| Game code against Unity 6000.6.8f1 | compiles, 0 errors; HudShot runs log no game errors (one `ArgumentOutOfRangeException` at start-up is Unity's own search indexer) |
| Windows player (c1c51f2), smoke, save check, Steam self-test | 184 MB; 0 errors; 5 of 5; 111 of 111 |
| Frame-rate bench | not run: the bench scene has no lead, no briefings and no office, so nothing new is drawn or computed there; with them, the board is one small mesh and the visitors are at most four people with a cached plan |

Not done: a person playing a career with briefings and the board by hand.

## Merge notes for the release thread

* New files: `Config/Briefings`, `Model/Office8` (`Staffing.briefings`), `Systems/BriefingSystem`,
  `Systems/OfficeVisitors`, `Commands/Office8Commands`, `UiModel/Office8Views`, `Game/HudOffice8`, `Game/WorldOffice8`;
  tests in `Office8/`.
* Sim files touched by a line or a few: `StaffSystem` (`Due` calls a briefed crew in early, `BreakSlot` sends the lead
  to the board, `StaffActivity`'s idle line), `StaffBreaks.ShiftPace` (× `BriefingSystem.Pace`),
  `PolicySystem.NearMissCooldown(s, m)` (× `BriefingSystem.NearMissFactor`), `UiModel/Handbook` (people page),
  `UiModel/Advisor` (one id appended to `IDS` and one `case` at the end of `Make`: keep both sides).
* Game files touched by a line or two: `HudPages2.StaffPage` (`AbsenceSection` after `LeadsSection`),
  `HudOffice7.LeadsSection` (`BriefingSwitch` at its foot), `HudShotHooks` (`o8:`), `WorldView.Sync`
  (`SyncOffice8`), `WorldPeople` (`BriefingFacing`, `BriefingPose`), `WorldSiteField.GatherFieldBlobs` (the visitors
  shade the ground as people do).
* Rollback: 2.7.0 ignores `briefings`; a save made during a briefing loads in 2.7.0 with the crew in the break area
  as before (the lead's place at the board is an ordinary break slot). Nothing else new is kept in a save.

## Left for later

* The visitors are drawn only: they are not clickable and the simulation does not know they are there (a candidate
  does not take a chair someone else could use, an auditor does not walk the floor).
* Seated crew at a briefing stay turned to the table; only those standing turn to the lead.
* The numbers (2% and 25% for a briefing, two steps for an early rest day) are first settings, sensible but not tuned
  in long play.
