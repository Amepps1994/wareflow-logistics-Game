# WareFlow gameplay pass 2: problems you can see coming, and Experts who may leave

Built on branch `claude/project-thread-4n4uey` off main 1f3457f (2.3 work merged: Clear and safe, DLSS, gameplay
depth), on Andrew's PC in `.worktrees\gameplay-2`. Nothing is pushed. The sibling threads cover models, graphics and
general enhancements, so this pass stays in the simulation and the panels that show it.

Every change is its own commit with its own tests (`unity/Sim/WareFlow.Sim.Tests/Gameplay2/`). Every new save field
is optional and missing until used, so 2.x careers and 1.x exports load and play as before.

## What was built

| Commit | Feature | What the player gets | Moves the game? |
| --- | --- | --- | --- |
| e0edcdd | Sell back asks first | The forklift panel's Sell back takes two presses: the first turns it into "Confirm: sell FL-0x for $x" in red, the second within four seconds sells | No |
| 41346ac | Incidents you can see coming (proposal item 11) | From day 4, about one day in two a site is warned ahead of a sick call (75 min before the shift), works at a dock door (an hour ahead) or a power limit on the chargers (an hour ahead), each with a paid way round it and a free default | Yes, from day 4 |
| 1690c63 | Experts who may leave (proposal item 12, the gentle version) | An Expert at a badly run site (welfare under 50, or an accident) is strained a step a shift; at three steps they hand in a day's notice; a rest day or a raise keeps them, from the card or their panel | Only past day 4 with an Expert |
| 07effd7 | The HUD for both | Needs attention lists what is coming; the person panel has a Morale section with the offers as buttons; developer tools and HudShot steps for each | No |
| 34634a7 | Fixes from the first pictures | Sell back's waiting press in solid red; two warnings told in one tick keep their own ids (developer tools only); the sick call's Needs attention line while its card is open | No |

### Incidents you can see coming

| Incident | Warned | What happens | Paid way round | Free choices (default first) |
| --- | --- | --- | --- | --- |
| Sick call | 75 min before a shift | One person (two, half the time, on a crew of six or more) stays home for that shift | Call agency cover: $150 a temp, then the agency rate on site | Run short |
| Works at a dock door | 1 h ahead, 09:00 to 18:00, 45 to 75 min long | No new truck is sent to the door from 20 min before; the door shuts once clear, or after 30 min with the truck still there | Move them to tonight: $600, grows with the site like the incident cards | Let them work |
| Power limit | 1 h ahead, from 16:00 to 19:00, 90 to 150 min long | The chargers run at a third of their rate | Hire a generator: $900, grows with the site | Ride it out; Top up first (until it starts, a free forklift below 70% goes to charge) |

Each site rolls its own day at 04:00 from a hash of its seed and the day, never the game's random stream, so a day
without one leaves nothing in the state. The difficulty's card spacing makes them rarer on Relaxed and more common on
Demanding. A card waits for any other open decision; one that cannot go up 20 minutes before its start is dropped,
and its incident with it.

### Experts who may leave

Four hours into each shift (10:00, 18:00, 02:00), from day 4, each Expert of the crew at work is looked at:

| The site | Strain |
| --- | --- |
| Welfare under 50: four or more parked on the road all day, or a crowded break area with a car on the road, and neither an operations manager nor a breakroom | +1 |
| Welfare under 40 (a crowded break area and a full road) | +1 more |
| An accident on the floor in the last 8 hours | +1 |
| Welfare 66 or more (an operations manager or a breakroom) with nothing else wrong | -1 |
| A site as built (60, or 54 with a couple of cars on the road) | nothing |

At three steps (five after a raise, seven after two) they hand in their notice: they leave once home at the end of
their next shift and the roster takes on a rookie. One notice stands at a time at a site.

## Checks

- Unit tests with the warned incidents (41346ac): 1128 passed, 0 failed, 25 skipped of 1153 (main had 1114 passed);
  no recording of the 1.x game or of the C# game moved, the old saves (1.4.0 to 1.11.0) included.
- Unit tests at the tip (34634a7): 1140 passed, 2 failed, 25 skipped of 1167. The two were old saves (v1.9.0 and v1.10.0, two sites) whose second site has an Expert at poor welfare past day 4, so the morale look strains them a step; re-recorded from C# in 15cce41 (only `StaffMember.strain` moves), they pass: 1142 of 1167, 0 failed.
- The new tests, `Gameplay2/`: 26 (15 for the warned incidents, 11 for the Experts, the developer tools among them).
- Acceptance: 19 of 19.
- Peaks against the 2.3 baseline, gates pass. Only the warned incidents move it, and only the scenarios that reach day 4:

| Scenario | Reputation median (lowest) | On time | Revenue | Shipments |
| --- | --- | --- | --- | --- |
| grow (12 runs) | 89.1 (81.5) → 90.4 (87.3) | 93.8% → 94.6% | -1.5% | 665.5 → 661.5 |
| grow-reload (6) | 89 (81.5) → 89.7 (88) | 92.9% → 95.5% | -1.7% | 687 → 677.5 |
| grown (6) | 89.6 (59) → 91.3 (59) | 92% | -0.9% | 356 → 354 |
| regional4, regional10 | unchanged | | | |

  The tip's numbers equal these (427 of 427 values) and are the new `tests/fixtures/peaks/baseline-hub.json`.
- A 14-day bot career (seed 20481) that never buys a car park or a breakroom: 18 people on the road by day 14, 36
  Experts, 35 of them strained, one notice standing at the end. The bot never answers a card, so every notice it meets
  runs out. A two-site career (seed 7, expand) over 14 days: no stuck spell, no game over, reputation 92.2.
- The Unity game code compiled against Unity 6000.6.8f1's assemblies; the Windows player built (167.6 MB), its smoke
  check wrote its picture with 0 errors logged, and its save check loaded back all 5 points as saved.
- Not checked: a person playing the new cards, and a busy-site frame-rate bench (nothing here draws anything new in
  the world).

## Pictures

`pictures/` holds the HUD as a player sees it (HudShot, a new classic game at 10:30 on day 1, each incident raised
with the developer tools): the three warning cards, Needs attention once they are answered, an Expert's notice card
with their panel's Morale section, and Sell back waiting for its second press.

## Left for later

- A network tender at level 4 (one large client served from two sites) and moving stock between sites (this one needs
  Andrew's approval per its design note).
- The guided shift's real pick and the express truck's door (the second changes the autopilot in every handed-over
  game, so it is Andrew's call).
- How strongly a neglected site should lose its Experts: the numbers above are the gentle version; a harsher one would
  lower the notice to two steps or let several stand at once.
