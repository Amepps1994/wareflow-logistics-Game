# WareFlow 2.6.1: testing 2.6.0, and what was fixed

November 2026, after 2.6.0 was published. Andrew asked for the open recommended items to be brought in, then for the
published 2.6.0 to be tested thoroughly, its bugs found and fixed, and the result released.

## Open items

There were no open pull requests or issues on either repository, and every remote branch but the 1.x DirectX 12 one
had reached main. The choices earlier rounds left open with a recommendation were all "keep" (corporation tax at 25 %,
the 1.5 % shrinkage allowance, the free recount after an ignored mismatch card, the real business's margins and growth
pace, and Real business as the New game default), so nothing changed for them. What needs Andrew's own hands is listed
at the end.

## How 2.6.0 was tested

- **The gates on the release tree (main eb18f6a):** 1,329 tests passed (25 skipped, 0 failed), acceptance 19 of 19, the
  peaks suite equal to its baseline run for run; the released player: smoke 0 errors, save check 5 of 5.
- **Old careers:** careers saved by 2.1.0, 2.3.0, 2.4.0 and 2.5.0 (made with each release's own headless player: the
  parcel hub and the classic building, one and two sites, classic and real books, up to day 11), and a copy of
  Andrew's own 2.1.0 save. Each was loaded into 2.6 and run on for 36 to 72 game hours with every view the HUD reads
  built every game hour, the invariants checked every second and the career saved and read back every six hours: no
  exception, no broken invariant, no save that failed to load. The same saves run on 2.5.0's code differed only by the
  chance of which card answers were given.
- **Saves are lossless:** each career run twice side by side, once straight and once saved and read back every three
  game hours (108 reloads in all, with audits booked, racking knocked, pallets made short and the real books switched
  on along the way): the two stayed identical but for the pallet references loading tidies away.
- **Round 5's features played out:** ISO 9001, BRCGS and TAPA audits booked again and again on six careers (216
  audits), cycle counts on and off, amber, red and collapsed racking, short pallets, the real books' switch; the nine
  challenges played out by the idle and the career player on four seeds each (the same bands as at 2.6's release); 30-day
  real-business careers by the career player on six seeds.
- **The game itself:** four old careers loaded in the editor and played at 8x for a quarter of an hour of real time each
  (10 to 14 game hours: the HUD's tabs, rain, night, site switching), and the car park looked at across a new game. No
  exception from the game in any run (the one logged is Unity's own search index in a copied Library).

## What was found and fixed

1. **A forklift left on the cross aisle stopped the yard for hours.** A driver going home with nobody to take over (at
   the end of a shift short of operators, or let go during it) got off as soon as the forklift's job was done, a moment
   before its idle parking began. Nobody aboard it could move it for the rest of the shift. A forklift queueing for a
   door lane behind it picked another queue spot, drove back past it and turned round again every few seconds, for
   hours, on a flat battery, and nothing else moved. **Now the driver parks it in a free bay first.**
2. **A rest day or a course sent people home in the middle of their shift.** Both were meant as "their next shift off"
   but started at once: an Expert given a rest day four hours into a shift walked off the floor, forklift and all, and
   missed the next shift too. **Now the time off starts with the shift it takes**, and **rest days are staggered** so
   that three operators of one crew given rest days one after another no longer all take the same shift off and leave
   no forklift crewed. The panels say when a booked rest day or course is.

   With 1 and 2, four of six 30-day real-business careers that all stalled and went bust in 2.5 and 2.6 now run clean.
   The two that still stall do so with no operator on a shift at all after a sick call (whose card offers agency cover),
   or with lorries locked together in the yard (see Left as it is).
3. **A supplier's short delivery read as stock lost.** At a site that sorts, the sort scan's count of a pallet short of
   its advice note was added to the day's shrinkage, which the TAPA auditor reads as a major finding and ISO 9001's as a
   minor one, though the scan notes it against the supplier as a dock checker's count at the door does. **Now only stock
   lost at the site counts.** (Two C# recordings re-recorded: four values of `metrics.shrinkToday`, nothing else.)
4. **The last career's staff cars stayed in the car park** after a game was loaded or a new one started on the same
   site, and drove away from under the new career's people. **Now each career's car park is made afresh** (pictures 1-3).
5. **"Fully researched" said ten projects are the most a company can finish;** it can finish eleven.

## Left as it is

- **TAPA audits and inventory mismatches:** an ignored mismatch card is recounted by the system for free (round 5), and
  the recount's missing units are shrinkage, which TAPA grades as a major finding. About one TAPA audit in three at a
  busy site meets one; it was the same in 2.6.0's release checks and is realistic for a security standard.
- **Lorries locked together in the yard:** at a busy hub, now and then a group of lorries leaving and lorries heading
  for doors block each other in a ring that the last-resort breaker (one lorry passes through the one in its way) does
  not untangle. It happens in 2.5 too; the peaks suite counts these runs as collapses. A broader breaker was tried and
  moved the stalls rather than ending them, so it is left for a traffic pass of its own.
- **No operator on a shift after a sick call and a rest day:** the sick call's card offers agency temps; refused, the
  shift runs without operators.

## Pictures

Taken in the editor (HudShot), the HUD as a player sees it.

1. ![The car park at 14:59 in a career](pictures/01-cars-old-career-1459.jpg) A new parcel-hub career at 14:59 on day 1: the
   day and evening crews' cars in the car park.
2. ![A new game before the fix](pictures/02-cars-new-game-before-fix.jpg) Before the fix: a new game started from it
   (08:01 on day 1): the last career's cars are still there, the same colours and models, and the orange one is pulling
   out to drive away.
3. ![A new game after the fix](pictures/03-cars-new-game-after-fix.jpg) After the fix, the same steps: the new career's own
   day crew's cars, parked.
4. ![Andrew's 2.1 career in 2.6](pictures/04-andrew-2.1-career-company-tab.jpg) Andrew's 2.1.0 career (a copy) loaded in
   2.6 and played on at 8x to 19:07: the Company tab's trade league and research, an inventory mismatch card.
5. ![A 2.5 real-business career's accounts](pictures/05-2.5-real-business-accounts.jpg) A career saved by 2.5.0 on the real
   books (day 11, level 4) loaded in 2.6: the Company tab's accounts.
6. ![Its Stock tab](pictures/06-2.5-career-stock-control.jpg) The same career's Stock tab: 2.6's stock control (record
   accuracy, goods in, cycle counts) on a career from before it.
7. ![Evening play](pictures/07-2.5-career-evening-play.jpg) The same career played on to 21:48 in the editor.
8. ![The first day report](pictures/08-andrew-2.1-career-day-report.jpg) Andrew's career at 05:53 on day 2 with the day 1
   report: its new "Stock and racking" line.

## For Andrew's own hands

- The 13 new company achievements still need their ids in Steamworks; the Steam app itself (App ID, store art) is still
  to be made.
- Nobody has yet played an audit, the audit-day, pharma or dangerous-goods challenges end to end by hand.
