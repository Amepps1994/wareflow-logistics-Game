# Second sorting entry (X1): decision package (post-1.16.1, M6)

**Status: RESEARCHED / EXPERIMENT ONLY, NOT SHIPPED.** Nothing here is in the game. Andrew approved *research* into
splitting the sorting lane (21 October); shipping it as an upgrade needs his new, explicit approval.

## What was run

- The X1 patch exists: local branch `x1-sort-split`, commit `2d2dd0f` (a switch, `SORT_SPLIT.on`, off in the game).
  Its simulation code is the same as 1.16.1's apart from the patch (`git diff 09095ba c909af1` touches no simulation
  file), so it was run as it stands, in a detached throwaway worktree (`.worktrees\v116-x1-research`), the branch left
  untouched.
- The 36-run suite with the split on, against this pass's final base runs (identical to 1.16.1's), and per-zone
  traces of the suite's own runs (`.cache/x1-trace.ts` in that worktree: the same loop as `scripts/peaks.ts`, the
  traffic meter's zones summed every six game hours, the fleet's distance, idle time with no bay): Regional 10 over
  40 game hours (seeds 20481 and 7), and the two grow seeds the split cost most over 120 hours (2026 and 7).

## The suite (36 runs, gates passed; 0 invariant, orphan or economy faults; reloads identical)

| Site | Δ net (median, worst seed) | Δ on time | Δ reputation | collapses | more net |
| --- | --- | --- | --- | --- | --- |
| grow (12) | −3,955 (−16,185) | −1.8 | −2.1 | 1 → 1 | 5/12 |
| grow-reload (6) | −5,889 (−9,652) | −0.0 | −1.9 | 0 → 0 | 2/6 |
| grown (6) | 0 (0) | 0.0 | 0.0 | 2 → 2 | 0/6 |
| Regional 10 (6) | +993 (−15,022) | −0.9 | −0.6 | 6 → 6 | 4/6 |
| Regional 4 (6) | +3,940 (−393) | +0.9 | +4.9 | 2 → 0 | 5/6 |

The same figures as the 1.16.0 pass's (report D5): the experiment reproduces exactly on today's code. Other medians:
Regional 10 dwell p95 88.6 → 79.4 game minutes, penalties $33.8k → $29.4k a run; Regional 4 dwell p95 47.3 → 44.8;
grow shipments 547.5 → 526 a run.

## Where the congestion went (new)

| Run (40 or 120 game h) | split | sorting lane jobs held | cross aisle: held % W / M / E, forklift-min queued W / M / E | jobs done | net |
| --- | --- | --- | --- | --- | --- |
| Regional 10, seed 20481 | off | 551 job-min | 66 / 71 / 74 %, 40 / 60 / 60 | 760 | $26,224 |
| | on | 69 + 54 (east half) | 82 / 87 / 86 %, 71 / 97 / 78 | 665 | $20,803 |
| Regional 10, seed 7 | off | 609 | 67 / 74 / 79 %, 39 / 58 / 75 | 796 | $34,582 |
| | on | 81 + 65 | 72 / 81 / 83 %, 43 / 82 / 106 | 846 | $39,590 |
| grow, seed 2026 | off | 152 | 39 / 47 / 32 %, 31 / 85 / 24 | 1,672 | $64,118 |
| | on | 22 + 4 | 35 / 34 / 22 %, 19 / 34 / 7 | 1,349 | $47,933 |
| grow, seed 7 | off | 252 | 42 / 52 / 35 %, 42 / 109 / 28 | 1,802 | $68,221 |
| | on | 31 + 17 | 40 / 47 / 30 %, 39 / 102 / 23 | 1,668 | $58,569 |

- **Regional 10:** the split does what it is for: jobs held back by the sorting lane fall by three quarters (551 →
  123, 609 → 146 job-minutes). The queueing moves into the cross aisle: every stretch is held more of the time
  (+5 to +16 points) and forklift-minutes queued there rise by 40–80 %. On seed 7 a rack aisle (A4) becomes a new hot
  spot. One seed earned $5.0k more, the other $5.4k less. The 1.14 far-east lane failed the same way, less mildly.
- **Grow (the Southfield van unit):** it has the sorting area from the start of the career (the 1.16.0 report's guess
  that it buys it late was wrong). With the split, the site did less work: 19 % and 7 % fewer completed jobs, the
  fleet drove 19 % and 7 % less, net −$16.2k and −$9.7k, while on time stayed high (seed 2026 rose to 100 %) and
  congestion fell everywhere. That is a site taking on or getting less work, not one jammed by the layout. Not
  diagnosed further: the next step is to compare, run by run, the offers the career player accepts and the orders
  booked, with the split on and off.
- **The lost parking bay** (6 → 5 bays at Southfield, 5 → 4 at Regional: the east entry takes one) did not show as
  more time idle on the floor with no bay (44 → 33 and 51 → 45 forklift-minutes at grow; Regional 10 192 → 315 on one
  seed, 123 → 128 on the other). Not the explanation at grow.

## If Andrew wants it: what building it would take

An optional upgrade, never a change to existing layouts at load:

- **Offered** once a site has the sorting area and four or more doors (Regional, grown Southfield), with its price and
  the measured trade-off on the card: less waiting for the sorting lane, more on the cross aisle.
- **Layout:** the east half of the sorting lane gets its own entry from the cross aisle at x −7.6 (`SORT_SPLIT.spurX`);
  one parking bay goes; floor paint, barriers and the entry drawn by the renderer; picking and the dock signals checked.
- **Build moment:** a pending build that waits until no forklift is in the sorting area or at the bay being removed,
  never moving a unit or cargo by force; a save taken while pending reloads pending.
- **Save:** a site field (`sortSplit: true`) with a migration that leaves every existing save unsplit; tests for a
  forklift parked in the bay, a forklift holding the sorting lock, pallets in both halves and on the conveyor, a save
  during the purchase, a save with the sorting area full, a pre-1.11 save, and a reload right after the purchase.
- **Gates before release:** the 36-run suite again, the traces above at every site, no ordinary site worse than the
  gates allow, and the Southfield shortfall explained.

## Decision request

"Approve building Second Sorting Entry as an optional upgrade for sites with the sorting area and four or more doors,
with a save migration that leaves existing warehouses unchanged? Measured: Regional 4 collapses 2 → 0 and +$3.9k a
run; Regional 10 sorting-lane waits −75 %, dwell p95 −9 minutes, net +$1.0k median, but the cross aisle 5–16 points
busier; the Southfield career −$4.0k a run and 21 fewer shipments, not yet explained." A tested experiment is not a
release-ready feature: the upgrade, its renderer, the migration and the Southfield diagnosis are all still to build.
