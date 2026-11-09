# Playtest plan

A plan for 10–20 independent players. None has taken place yet; nothing below is a result. Pacing figures
come from the headless simulations, which play far more consistently than people, so they bound the
experience rather than measure it.

> **2.x note (2026-11-09).** The plan holds for the Unity game. The simulation table below is 1.x (`npm.cmd` scripts
> on the TypeScript game); the Unity game's headless tools are `wareflow-sim` (unity/README.md, "The headless tools").
> Leave out tasks 28 and 36 (blind comparisons with 1.x builds), the blind half of task 39 and task 42 (1.x lighting
> experiments). "No telemetry"
> below is true of the game's own code; whether Unity's hardware statistics send anything is still to check
> ([release-checklist.md](release-checklist.md)). Testers report with the survey and Settings → Advanced → Problem
> report.

## What the simulations say about the first hours (PASSED AUTOMATED TEST, not player data)

The site clock runs 10 game minutes per real minute at 1× (`src/game/config/balance.ts`), so one game hour
is 6 real minutes at 1×, 45 s at 8×.

| Check | Command | Result (2026-10-15) |
| --- | --- | --- |
| Guided first shift, start to step 4 | `npm.cmd run sim:test` | 19/19 checks: truck arrives, docks, unloads pallet by pallet, stock rises per pallet, revenue lands, dock frees |
| Career, simple player accepting offers up to 85 % rush-hour load | `npm.cmd run sim:career -- 72 20481 0.85 8` | level 2 at 7.9 game h (≈ 47 min at 1×), level 3 at 21.4 h (≈ 2 h 8 min), level 4 at 51.2 h (≈ 5 h 7 min); 6 clients, on-time 94.6 %, reputation 98.5; cash $8,294 at the end because it kept buying forklifts and docks |
| Long autopilot run with two upgrades | `npm.cmd run sim:soak -- 240 buyForklift,extraDock` | 40 game hours, nothing stuck, on-time 98.2 %, cash $136,310 |
| Forklift traffic, 7 scenarios (4 sites, fleets of 2 to 10) × 6 seeds × 10 game h | `npm.cmd run sim:traffic -- all 6 60` | invariants 0 everywhere; worst stall 68–104 s; "ghosting" (a forklift passing through another to break a jam) 4 to 3,486 times depending on fleet size (southfield 4; regional with 10 forklifts 3,486) |
| Career pacing on the next-phase branch, 3 seeds × 120 game h, small van unit (2026-10-18) | `npm.cmd run sim:career -- 120 <seed> 0.85 24 unit defaults` | level 2 at 30.0–31.1 game h (≈ 3 h at 1×), level 3 at 85.8–94.4 h; the first profitable day is day 1 in all three; the $30,000 for Riverside is in hand at 31, 35 and 53 game hours (on 1.8.0: the same), and the simple player then spends it on growing the warehouse and forklifts; one that pays for every decision's first option (`decide`) has it in 1 of 3 runs |
| Forklift traffic after the 2026-10-18 fixes, 18 seeds × 10 game h, 4 forklifts | `npm.cmd run sim:traffic -- southfield-4fl 18 60` | drive-throughs 205 → 167, seconds with one forklift inside another 1,271 → 1,002 (deeper than 0.3 m: 584 → 383), pallet moves an hour 21.3 → 21.0; see docs/next-phase-2026-10.md |
| Busy-site traffic after the post-1.9 pass, 18 seeds × 10 game h (2026-10-18) | `npm.cmd run sim:traffic -- =regional-10fl 18 60` | Regional with 10 forklifts: drive-throughs 8,100 → 3,618, deep overlap 17,864 → 9,499 s, pallet moves an hour +7.8%; jobs for a full lane now wait in the list (more left waiting at the end of a run); docs/master-pass-2026-10.md |
| Second site at level 2, 3 seeds × 120 game h (2026-10-18) | `npm.cmd run sim:career -- 120 <seed> 0.85 24 unit defaults expand` against `... grow network` | opening it at 30 game h (≈ 3 h at 1×) gives level 3 at 56–58 h instead of 76–81 h, level 4 inside the run, and almost twice the net revenue by 120 h; the first site grows two days later and earns a third less |

Readings for the playtest (to confirm or refute with people, not conclusions):

- The first new client is offered within the first in-game hours and the first goal asks for it, with the
  workload bar explained in context (Contracts tab). Level 2 (which unlocks Riverside) arrives in under an
  hour at 1×.
- A second site costs $30,000 at level 2. The simple career player reaches level 2 at about 30 game hours
  (three hours at 1×) and has the $30,000 within a day of that (31–53 game hours), then spends it on growing
  the warehouse ($24,000) and forklifts; so the choice between growing and a second site is real then. Whether players see
  the choice, and find the route to a second site (the Goals card names its cost and what is missing), is a
  key question.
- Large fleets jam and resolve by ghosting: visible but not progression-blocking (no stalls over two
  minutes, no broken invariants). Players with 8+ forklifts on one site are the ones to watch.
- After level 4 and all sites, the open-ended loop is optimising throughput, on-time share and profit; the
  owner's "2–5 hours before repetition" estimate is untested.
- For the simple career player, opening the second site the moment it can (level 2) beats growing the first warehouse by a wide margin. Whether players see that, take it, and whether it leaves "grow or expand" a real choice is a question for the test, not a reason to rebalance yet.
- At busy sites a job can now wait in the list for a lane that has all the forklifts it takes ("Waiting for aisle 2" on the dock panel, "N jobs wait for a lane" in Needs attention, an amber marker on the forklift in the way). Watch whether players read it as a cause they can act on or as the game being slow.
- The bot found something new to decide at least every 0.8 game hours (under 5 minutes at 1×). Whether those choices feel meaningful, and whether 8× play feels passive, only players can say.

## Who and how

- 10–20 people who haven't seen WareFlow, a mix of management/tycoon players and people who rarely play
  them; Windows 10 and 11, at least two on integrated graphics and two on 1366×768 or 1280×720 screens.
- Through a Steam Playtest (below) once the app exists, or Steam keys to the private `internal` branch.
- Remote, unmoderated, with an optional 30-minute moderated session (screen share, think aloud) for 3–5 of
  them. The moderator watches and doesn't help unless someone is stuck for 3 minutes.
- No telemetry: the game has none and this plan adds none. Feedback is the survey, an optional exported
  save, and what testers choose to tell. Anything else needs the owner's approval and players' consent first.

## Tasks to observe (don't hint)

1. Install from Steam, start the game, make or skip a profile, start a new game; finish the guided first
   shift or knowingly skip it.
2. Dock, unload and store one delivery (say which forklift did what).
3. Before signing a new contract, explain in their own words what the workload bar means.
4. Buy an upgrade and point at its effect in the world or the UI (the card's workload line, the ping).
5. Resolve or explain a late shipment, and a forklift held up in traffic (its panel now says why).
6. Switch between day and night, turn and zoom the camera, fold a decision card, hide the HUD (X).
7. Save, quit, continue, and say what the next business goal is.
8. Explain how to unlock and afford a second site (or do it).
9. At about 30, 90 and 180 minutes, say whether it felt active, repetitive, confusing or rewarding.
10. At a busy site (Regional, or 6+ forklifts), find a job waiting for a lane and say what, if anything, would help;
    click a waiting forklift and say what the amber marker shows.
11. Choose between growing the warehouse and opening a second site, and say why.
12. After the guided shift, look inside the warehouse again without being told how (the roof button with the camera
    controls, the roof key, or zooming in); note how long it takes and what they tried first.
13. At a site with the sorting area, find out why a conveyor door has stopped (every sort lane full) and say whether
    another forklift would help.
14. Recover from a breakdown, or from more forklifts than chargers at a low battery, and say what they did.
15. On a 1366×768 or 1280×720 screen: select a waiting forklift deep in an aisle and say which forklift holds it up,
    from the world and from the panel.
16. Find the Operations view without being told (the warehouse button on the camera bar, or I), say what they see,
    and get back to the whole site; note whether they found it, how long it took and what they tried first.
17. At a busy Regional site, read the Contracts tab's rush-hour capacity: name the likely bottleneck and say what
    would help, and whether another forklift would (the tab says when it would not).
18. Weigh an offer that the tab reads as stretched (75–100 %), decide, then watch the next busy shift and say whether
    what happened matched the forecast.
19. Buy an upgrade the tab points at; the next day, read the day report's "Since your upgrade" line and say whether
    it helped and how sure they are.
20. Say whether the moving parts (forklifts lifting, sorters scanning, charger screens, the conveyor) help them
    follow the work or only decorate it.
21. At the van unit (one order door), compare two offers: one that adds a few deliveries, one that adds many orders.
    Before accepting, say which one would make trucks queue for a door and how they know (the offer card's door line,
    "Order door: wait … → … at the rush"); after the next rush, say whether the wait they saw matched.
22. At a site where trucks wait for a door, open Needs attention and say why they wait: too few doors for that
    direction, a door shut, or a door held by a truck that is itself waiting for stock or a forklift. Then say what
    they would change (a door opened to both, a dock, stock, nothing) and whether the game let them.
23. In the Operations view, without selecting anything, say which doors are free, which have a truck on its way and
    which are taken or shut (the lights on the bollards); then check one in its panel.
24. At a small site with trucks stacking up at the gate, open the Dock schedule without being told how (B, the
    Contracts tab's door waits, a dock, the trucks list or Needs attention), move one booked arrival, and say what it
    cost, what it may now be late for and why some trucks could not be moved; note time to the first move and errors.
25. Press "Spread arrivals" once, then watch the next half hour and say whether fewer trucks waited, and whether they
    would trust it again (it is an estimate; the page says what it leaves out).
26. Turn on the traffic heat map, name the busiest lane and say why it is busy from the Forklift traffic list; say
    whether buying another forklift would help there, and what else might.
27. Look at a checker and a sorter for a minute each and say whether they look busy only when there is work.
28. Blind comparison: shown two screenshots of the same moment (1.14.0 and this build, order shuffled), score each
    1-5 for readability, industrial realism, appeal and clarity, and say what differs.

Added after 1.15.0 (the loading bay, the service and off-peak advice, the Dock schedule's plan, the heat map's
causes). No hints at first; note what they did and how long they hesitated:

29. Find the close Operations view without help and say what is happening at a door with a truck at it (the
    leveller's lip on the trailer floor, the lamp, the shutter up, the checker).
30. Watch a delivery being unloaded for a minute: do the scanning, the forklift's lifting and the open trailer make
    unloading, scanning and sorting easier to follow than before?
31. Say what differs between a dry day, rain and night at the docks, and whether any of it gets in the way of the UI.
32. From the Fleet list (Overview, Forklifts), say which forklift, if any, is most worth servicing tonight and why;
    what it costs and how long it is off the floor.
33. From the Contracts tab, say which client they would ask for off-peak deliveries, what it would cost a day, and
    what it might do to the hours after the rush.
34. Press "Spread arrivals" in the Dock schedule: does it say the deadline stays and that the saving is an estimate?
    Do they trust it, and how far?
35. On the Performance page, open the busiest lane: say whether it is busy but flowing or jammed, and pick something
    from what it offers; would another forklift help there?
36. Blind: shown the 1.15.0 and this build's loading bay at the overview and at the Operations zoom (order
    shuffled), which do they prefer, and why?
37. On a 1280×720 screen: do the new buttons (service booking, off-peak ask, the plan's moves) stay visible,
    labelled and usable from the keyboard?
38. After 45–60 minutes: describe one decision they made themselves (not one the game made), and what came of it.

Added after 1.16.1 (the dark lamp at a door out of order, a service refused at the credit line; and, only for a
build that carries them, the interior's own night light on graphics cards and the bay-lamp light, both on the
`m3-night-light-experiment` branch). No hints at first:

39. At night, with the roof lifted, say what is happening in the racks and at the doors without zooming in. Blind:
    shown the same night moment with and without the interior's night light (order shuffled), which reads better, and
    is either too dark or too washed out?
40. At a door shut for a fault (red bollard signal), say whether anyone is working there and how they can tell (the
    lamp stays dark, the signal is red); then find how to get it repaired.
41. With the company close to its credit line, try to send a forklift for a service now: is the refusal clear, does
    it say why, and does anything get charged?
42. Only with a build that has the bay-lamp light: at night, watch an unload at a door for a minute; does the light
    at the door help them follow the forklift and its load, or get in the way?

Questions to ask at the end (their words, noted as said; the observer's own reading goes in a separate column):

- What is your next business goal, and how would you afford or unlock a new site?
- Why did you upgrade the site you have rather than open a second one (or the other way round)?
- Did the workload estimate on an upgrade or contract match what you then saw?
- Did the Contracts tab's "likely bottleneck" name what you then saw hold the trucks up?
- Did a door wait line make you change a contract decision? Was the wait it named about what you saw?
- Did you use the Operations view, and would you play from it?
- When a job waited a long time or a truck stood at its door, did it feel like something you could do something about?
- When did you feel proud of how the warehouse ran?
- When were you only waiting for time to pass?
- Did the service, off-peak or Dock schedule advice ever tell you something you then saw happen? Did any of it feel
  like a promise that was not kept?

### Invitation (template)

> We're testing a warehouse management game, WareFlow, before its release, and would value an hour or two of your
> time on a Windows 10 or 11 PC. You play it your own way; we'd like to watch (or read your notes) and ask a few
> questions at the end. Nothing is recorded without your say-so, the game sends nothing anywhere, and you will be
> known only by a tester code (P01, P02 …), never by name, in anything we write. You can stop at any time.

Give each tester a code (P01, P02 …) and keep the list that links codes to people apart from the notes, with the
owner only. Before a moderated session, ask (and note) whether they agree to screen sharing and to short quotations
in the notes; without a yes, take neither.

The moderator's sheet for these tasks, with no personal data, is [playtest-observer-notes.md](playtest-observer-notes.md).

For each task note: done / done with help / gave up, time taken, where they hesitated, what they said (a
short quotation where they allow it), and any save they choose to share. No satisfaction score is invented,
nothing is recorded without consent, and the game adds no telemetry for the test.

Testers to include: management-game newcomers, experienced tycoon players, and two or more on older
integrated-GPU laptops (8 GB shared memory if possible: run the memory check in performance-matrix.md
alongside).

After the test, the top three fixes are chosen from what testers actually did and said (most shared
confusion first), not from this plan's readings.

## Steam Playtest setup

From Valve's Playtest documentation (read 2026-10-15):

- A Playtest is a free, separate app attached to the main game, created from the game's **Associated
  Packages & DLC** page. It has no store page of its own: signups appear on the main game's page, so
  wishlists and follows go to the main game. It needs its own depot and a live build, plus library capsules
  and community icons, and goes through a simplified store and build review. Its customer-facing name can't
  be changed after release.
- Signups: **Limited** (default; players request access and you grant batches, optionally by country) or
  **Open** (everyone who asks gets in). Turn the signup section on or off under the main game's store page
  settings (Special Settings); grant access under the Playtest's settings. Players who only had the
  Playtest can't review the main game, and Playtest activity stays out of its reviews and refunds.
- Ending: hide signups first, then set the Playtest to not playable. It can be brought back later.
- Charging for a Playtest isn't allowed; paid access while still in development is **Early Access**, a
  different product decision (not assumed here).

Steps once the main app exists (HUMAN ACTION REQUIRED): create the Playtest app → add its depot (the same
Steam depot; upload with `pwsh unity/Steam/steampipe-scripts.ps1 -App <Playtest App ID> -Depot <its depot> -Upload`)
→ library capsule and icons → submit its review → set Limited signups → show the signup section → grant 10–20
players → collect feedback ([playtest-survey.md](playtest-survey.md)) → triage
([feedback-triage.md](feedback-triage.md)).

## Release gates to review after the playtest

- No unresolved save-loss or progression-blocking bug.
- Launch and quit succeed on every PC in the supported list.
- Most testers finish or knowingly skip the tutorial without help and can describe the core loop.
- No confusion about objectives or the UI that most testers share.
- Performance stable at the stated minimum specification.
- Content additions justified by what testers did and said.
