using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// EconomySystem (the original `systems/economySystem.ts`): running costs (facility, equipment, energy; wages are paid
    /// by the staff system), detention fees for trucks kept too long, reputation loss for queues backing up onto the
    /// public road, day rollover and bankruptcy. The low-cash warning is the company's, so the network raises it.
    /// </summary>
    public static class EconomySystem
    {
        const double GAME_HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        /// <summary>
        /// What the next shift's wages come to as rostered (the shift's hours at its hourly rate), or eight hours of
        /// running costs in a state from before staffing.
        /// </summary>
        public static double NextShiftWages(GameState s)
        {
            if (s.staff == null || s.staffing == null) return (s.forklifts.Count * Warehouse.ForkliftPerHour(s) + Warehouse.FacilityPerHour(s, ECONOMY.facilityPerHour)) * 8;
            var shift = NextShiftChange(s.time).shift;
            var def = SHIFT_BY_ID[shift];
            double hours = (def.end - def.start + 24) % 24;
            return StaffSystem.ShiftWagePerHour(s, shift) * hours;
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var e = s.economy;
            int forklifts = s.forklifts.Count;
            // the real books (Config/Business) run the building and the forklifts as rent, rates, bills and leases of their
            // own (BusinessSystem): only the chargers' electricity is left to book here
            bool real = Business.On(s);
            // a bigger building costs more to run; accountants in the office negotiate some of it away
            double perSecond = real ? 0 : (forklifts * Warehouse.ForkliftPerHour(s) + Warehouse.FacilityPerHour(s, ECONOMY.facilityPerHour)) / GAME_HOUR;
            double cut = OfficeEffects.Of(s).costCut;
            if (cut > 0 && s.office != null) s.office.costSavedToday += perSecond * cut * dt;
            e.costAccumulator += perSecond * (1 - cut) * dt;
            // book running costs in chunks so the ledger stays readable
            if (e.costAccumulator >= 25)
            {
                double amount = Math.Floor(e.costAccumulator);
                e.costAccumulator -= amount;
                e.cash -= amount;
                e.costsToday += amount;
                e.costsTotal += amount;
                string label = real ? "Electricity: forklift charging" : "Facility, equipment & energy";
                if (real)
                {
                    var lines = BusinessSystem.Biz(s).lines;
                    lines[BizLine.energy] = lines.Get(BizLine.energy) + amount;
                }
                var last = e.ledger.Last();
                if (last != null && last.kind == LedgerKind.cost && last.label == label && s.time - last.t < 60)
                {
                    last.amount -= amount;
                    last.t = s.time;
                }
                else Helpers.AddLedger(ctx, LedgerKind.cost, -amount, label);
            }

            if (s.tick % 30 == 3)
            {
                // Detention: carriers bill for time on site beyond the free window. A collection's truck waits its turn on
                // purpose (it has no deadline), so it bills none; nor, once the guided shift has handed the yard over, do the
                // shift's own two trucks, which it keeps waiting for the player (ProgressionSystem.KeptForThePlayer).
                bool shiftWaits = s.tutorial.handoverAt != null;
                foreach (var t in s.trucks.Values)
                {
                    if (!Helpers.IsOnSite(t) || !Format.IsSet(t.gateInAt) || s.shipments[t.shipmentId]?.collection == true) continue;
                    if (shiftWaits && ProgressionSystem.IsShiftTruck(t)) continue;
                    double dwell = Format.GameMinutes(s.time - t.gateInAt);
                    double over = dwell - ECONOMY.detentionFreeMinutes;
                    if (over <= 0) continue;
                    double owed = Math.Floor(over * ECONOMY.detentionPerMinute * ctx.mods.detention * DIFFICULTY.Of(s.progress).penalties);
                    double due = owed - t.detentionCharged;
                    if (due >= 20)
                    {
                        t.detentionCharged += due;
                        Helpers.Penalize(ctx, due, $"Detention {t.id}");
                    }
                }
                // Queue backing up onto the road hurts reputation (this runs once a sim second: a sixth of a game minute).
                int roadQueue = s.trucks.CountWhere(t =>
                    t.status == TruckStatus.approaching && t.speed < 0.4 && t.pts[0].z > LANES.gateZ + 2 && t.motion != null && t.motion.cum[t.motion.cum.Count - 1] - t.motion.s > 1);
                if (roadQueue > 0)
                {
                    Helpers.AdjustReputation(s, (-ECONOMY.roadQueueRepPerMinute * roadQueue) / SIM_SECONDS_PER_GAME_MINUTE, ReputationCause.road);
                    if (s.time - s.lastQueueAlert > 200)
                    {
                        s.lastQueueAlert = s.time;
                        Helpers.Notify(ctx, NotificationSeverity.warning, "Trucks queuing on the public road", $"{Format.Plural(roadQueue, "truck")} {(roadQueue == 1 ? "is" : "are")} waiting outside the gate. Free up docks or staging bays.", new EntityRef(EntityKind.gate, "gate"));
                    }
                }
            }

            // Day rollover at midnight on the site clock.
            int day = Format.DayOf(s.time);
            if (day > s.day)
            {
                // the real books close the day first (invoices, payroll, bills, a month's rent ahead): into the day's record
                if (Business.On(s)) BusinessSystem.CloseDay(ctx, s.day, day);
                e.days.Add(new DayRecord
                {
                    day = s.day,
                    revenue = e.revenueToday,
                    costs = e.costsToday,
                    penalties = e.penaltiesToday,
                    shipments = s.metrics.completedToday,
                    late = s.metrics.lateToday,
                    delays = new Dictionary<DelayCause, double>(s.metrics.delayToday ?? new Dictionary<DelayCause, double>()),
                    xp = s.metrics.xpToday ?? 0,
                    // the floor's routines that day (Config.Operations), once there were any
                    floor = s.metrics.breaksToday == null && s.metrics.checksToday == null && s.metrics.coldBreachesToday == null ? null : new FloorDay
                    {
                        breaks = s.metrics.breaksToday ?? 0,
                        checks = s.metrics.checksToday ?? 0,
                        defects = s.metrics.defectsToday ?? 0,
                        cold = s.metrics.coldBreachesToday ?? 0,
                    },
                });
                // the day's stock control and racking (round 5: StockSystem), and a fresh day for them
                StockSystem.DayClosed(s, e.days[e.days.Count - 1]);
                if (e.days.Count > 14) e.days.RemoveAt(0);
                e.revenueToday = 0;
                e.costsToday = 0;
                e.penaltiesToday = 0;
                e.feesToday = 0;
                e.wagesPaidToday = 0;
                var m = s.metrics;
                m.completedToday = 0;
                m.lateToday = 0;
                m.delayToday = new Dictionary<DelayCause, double>();
                m.lateByCause = new Dictionary<DelayCause, int>();
                m.repToday = new Dictionary<ReputationCause, double>();
                m.putawayToday = 0;
                m.outboundTrucksToday = 0;
                m.inboundTrucksToday = 0;
                m.shrinkToday = 0;
                m.sortedToday = 0;
                m.forkliftWorkToday = 0;
                m.forkliftWaitToday = 0;
                m.conveyedToday = 0;
                m.crossDockedToday = 0;
                m.perfectToday = 0;
                m.xpToday = 0;
                // kept missing until the cap first holds a loss back
                if (m.repSparedToday != null) m.repSparedToday = 0;
                // (the operations counters too: missing until their first)
                if (m.breaksToday != null) m.breaksToday = 0;
                if (m.checksToday != null) m.checksToday = 0;
                if (m.defectsToday != null) m.defectsToday = 0;
                if (m.coldBreachesToday != null) m.coldBreachesToday = 0;
                m.travelYesterday = m.travelToday;
                m.travelMovesYesterday = m.travelMovesToday;
                m.travelToday = 0;
                m.travelMovesToday = 0;
                s.slotting.movesToday = 0;
                s.slotting.reslotTravelToday = 0;
                s.slotting.day = day;
                if (s.yard?.tractor != null)
                {
                    s.yard.tractor.helpedToday = 0;
                    s.yard.tractor.savedToday = 0;
                    s.yard.tractor.helped = new List<string>();
                }
                if (s.office != null)
                {
                    s.office.disputedToday = 0;
                    s.office.costSavedToday = 0;
                    s.office.recordsFixedToday = 0;
                    s.office.trackingToday = 0;
                    s.office.advisedToday = 0;
                }
                if (s.carPark != null) s.carPark.overflowToday = 0;
                if (s.safety != null) s.safety.nearMissesToday = 0;
                m.dockBusy = 0;
                m.dockTotal = 0;
                m.forkliftBusy = 0;
                m.forkliftTotal = 0;
                m.stockAtDayStart = Helpers.StockOnHand(s, ctx.L);
                m.onTimeAtDayStart = m.onTimeWindow.Count > 0 ? (double)m.onTimeWindow.Count(x => x) / m.onTimeWindow.Count : 1;
                foreach (var d in s.docks.ValuesInPlace) d.trucksToday = 0;
                foreach (var f in s.forklifts.ValuesInPlace)
                {
                    f.movesToday = 0;
                    f.distanceToday = 0;
                }
                foreach (var c in s.chargers.ValuesInPlace)
                {
                    c.sessionsToday = 0;
                    c.energyToday = 0;
                }
                s.day = day;
                Helpers.Record(ctx, NotificationSeverity.info, $"Day {day} begins", "Daily counters have been reset.");
            }

            if (!s.gameOver && e.cash < Helpers.CreditLimit(s))
            {
                // the player's opt-in rescue: once a career, the bank lends enough to carry on
                if (s.rescueLoanOn && s.progress.loan == null)
                {
                    GrantRescueLoan(ctx);
                    return;
                }
                s.gameOver = true;
                string used = s.progress.loan != null ? " The bank's rescue loan was already used once in this career." : "";
                Helpers.Notify(ctx, NotificationSeverity.critical, "Credit line exhausted", $"WareFlow can no longer pay its bills.{used} Start a new game to try again.");
            }
        }

        /// <summary>
        /// The rescue loan (LOAN): enough to clear the overdraft and leave LOAN.cushion (or this site's next shift's wages, if
        /// more) in the account, in whole thousands, owed back with the bank's charge from each day's takings.
        /// </summary>
        public static RescueLoan GrantRescueLoan(SimContext ctx)
        {
            var s = ctx.s;
            var e = s.economy;
            double keep = Math.Max(LOAN.cushion, Math.Ceiling(NextShiftWages(s)));
            double amount = Math.Ceiling((keep - e.cash) / LOAN.step) * LOAN.step;
            double total = JsMath.Round(amount * (1 + LOAN.fee));
            var loan = new RescueLoan { day = s.day, at = s.time, amount = amount, total = total, owed = total, repaidThrough = s.day - 1 };
            s.progress.loan = loan;
            e.cash += amount;
            Helpers.AddLedger(ctx, LedgerKind.loan, amount, "Rescue loan from the bank");
            Helpers.Notify(
                ctx,
                NotificationSeverity.critical,
                "The bank's rescue loan",
                $"Cash fell below the {Format.FmtMoney(Helpers.CreditLimit(s))} credit line, so the bank has lent {Format.FmtMoney(amount)} to keep WareFlow going. {Format.FmtMoney(total)} is owed back, {Js.S(JsMath.Round(LOAN.repayShare * 100))}% of each day's takings until it is repaid. This is the only rescue a career gets: below the line again, it ends.",
                null,
                true,
                NotificationLink.performance);
            return loan;
        }
    }

    /// <summary>
    /// MetricsSystem (the original `systems/metricsSystem.ts`): utilisation accounting and periodic samples for charts.
    /// Pure read helpers for derived KPIs live at the bottom so the UI can use them.
    /// </summary>
    public static class MetricsSystem
    {
        const double GAME_HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var m = s.metrics;
            int online = 0;
            int busy = 0;
            foreach (var d in s.docks.ValuesInPlace)
            {
                if (d.status == DockStatus.offline) continue;
                online++;
                var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                if (t != null && (Helpers.IsDockedStatus(t) || t.status == TruckStatus.docking)) busy++;
            }
            m.dockBusy += busy * dt;
            m.dockTotal += Math.Max(1, online) * dt;
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                m.forkliftTotal += dt;
                if (f.status != ForkliftStatus.idle && f.status != ForkliftStatus.charging && f.status != ForkliftStatus.broken) m.forkliftBusy += dt;
            }
            // throughput window: keep one game hour of move stamps
            if (s.tick % 30 == 0)
            {
                double cutoff = s.time - GAME_HOUR;
                while (m.moveStamps.Count > 0 && m.moveStamps[0] < cutoff) m.moveStamps.RemoveAt(0);
            }
            // chart samples every 10 game minutes
            if (s.time - m.lastSampleAt >= SIM_SECONDS_PER_GAME_MINUTE * 10)
            {
                m.lastSampleAt = s.time;
                m.series.Add(new MetricSample
                {
                    t = s.time,
                    stock = Helpers.StockOnHand(s, ctx.L),
                    onTime = OnTimeRate(s) * 100,
                    dockUtil = DockUtilization(s) * 100,
                    cash = s.economy.cash,
                    throughput = ThroughputPerHour(s),
                    queue = s.trucks.CountWhere(t => Helpers.IsOnSite(t) && (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued)),
                });
                if (m.series.Count > 72) m.series.RemoveAt(0);
            }
        }

        public static double OnTimeRate(GameState s)
        {
            var w = s.metrics.onTimeWindow;
            return w.Count > 0 ? (double)w.Count(x => x) / w.Count : 1;
        }

        public static double DockUtilization(GameState s) => s.metrics.dockTotal > 0 ? s.metrics.dockBusy / s.metrics.dockTotal : 0;

        public static double ForkliftUtilization(GameState s) => s.metrics.forkliftTotal > 0 ? s.metrics.forkliftBusy / s.metrics.forkliftTotal : 0;

        /// <summary>Pallet moves completed in the last game hour.</summary>
        public static int ThroughputPerHour(GameState s)
        {
            double cutoff = s.time - GAME_HOUR;
            int n = 0;
            for (int i = s.metrics.moveStamps.Count - 1; i >= 0; i--)
            {
                if (s.metrics.moveStamps[i] < cutoff) break;
                n++;
            }
            return n;
        }

        public static double Average(IList<double> xs)
        {
            if (xs.Count == 0) return 0;
            double a = 0;
            foreach (var x in xs) a += x;
            return a / xs.Count;
        }

        public static double WarehouseUtilization(GameState s, Layout.SiteLayout L)
        {
            var c = Helpers.StorageCounts(s, L);
            return c.capacity != 0 ? (double)c.used / c.capacity : 0;
        }
    }

    /// <summary>
    /// ProgressionSystem (the original `systems/progressionSystem.ts`): network level-ups (bigger contract offers, new
    /// goods, the next site) and the first-session tutorial checks. The level is the company's, so the network announces
    /// a new one through the site on screen.
    /// </summary>
    public static class ProgressionSystem
    {
        /// <summary>Products the site handles: those of its active client contracts (that it can store).</summary>
        public static List<string> ActiveSkusFor(GameState s) => ContractSystem.ContractSkus(s);

        /// <summary>Refresh the active product list (new products start already alerted, until they recover).</summary>
        public static void RefreshActiveSkus(GameState s) => ContractSystem.RefreshSkus(s);

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tick % 30 != 11) return;
            var next = Levels.LEVELS.FindFirst(l => l.level == s.progress.level + 1);
            if (next != null && s.progress.xp >= next.xp)
            {
                // every level the XP has reached at once: a career saved at the old top level with more XP than level 5
                // asks for comes up to its level in one check (round 7), and the network announces the last
                while (next != null && s.progress.xp >= next.xp)
                {
                    s.progress.level = next.level;
                    next = Levels.LEVELS.FindFirst(l => l.level == s.progress.level + 1);
                }
                RefreshActiveSkus(s);
            }
            if (ActiveSkusFor(s).Count != s.activeSkus.Count) RefreshActiveSkus(s);
            TutorialSystem(ctx);
        }

        /// <summary>Time the guided shift gives the player, from the step that asks for it, to send its express order on its way.</summary>
        const double TUTORIAL_OUTBOUND_SLACK = 45 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>
        /// Time the guided shift leaves its delivery to be unloaded once it has a door, while the shift keeps it waiting for the
        /// player (HoldForThePlayer): its deadline is never sooner than this from now.
        /// </summary>
        const double TUTORIAL_UNLOAD_SLACK = 45 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>
        /// More time each of the shift's own trucks gets once the autopilot is to dock it (HoldForThePlayer, OwnTrucksFree): it
        /// gives it a free door between the clients' trucks (the door its order is staged at only when that one is free), while
        /// the forklifts work theirs. Over 16 seeds the classic building's express order took up to 41 game minutes from its door to the
        /// gate that way, and its delivery up to 33 to unload.
        /// </summary>
        const double TUTORIAL_AUTOPILOT_SLACK = 15 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>
        /// Game minutes a step of the guided shift waits for the player before the yard stops waiting with it. The shift
        /// keeps the yard autopilot off and books no client trucks so the player can learn on its own two; a player who
        /// leaves a step this long has stopped following along, so the shift hands the yard to the autopilot for the rest of
        /// it (HandOverTheYard): the clients' trucks start coming and the autopilot docks them, so the day is not lost.
        /// </summary>
        public const double TUTORIAL_WAIT_YARD = 30;

        /// <summary>
        /// Game minutes a step waits before the autopilot docks the shift's own two trucks too (OwnTrucksFree), so the shift
        /// moves on as it does when the player docks them. Longer than TUTORIAL_WAIT_YARD: a player who comes back in time
        /// still has them to dock. Their carriers bill no detention for the wait once the yard is handed over.
        /// </summary>
        public const double TUTORIAL_WAIT_OWN = 60;

        /// <summary>Move the guided shift to a step, noting when it began (the step's wait for the player counts from then).</summary>
        public static void SetTutorialStep(GameState s, int step)
        {
            if (s.tutorial.step == step) return;
            s.tutorial.step = step;
            s.tutorial.stepAt = s.time;
        }

        /// <summary>
        /// The current step waits for the player, not for the site: the unload runs by itself, and so does the loading once
        /// the order's truck has a door; every other step needs a click, a tab opened or a truck docked.
        /// </summary>
        static bool WaitsForThePlayer(GameState s)
        {
            int step = s.tutorial.step;
            if (step == Tutorial.TUTORIAL_STEP.unload) return false;
            if (step != Tutorial.TUTORIAL_STEP.load) return true;
            var @out = s.trucks[Tutorial.TUTORIAL_OUTBOUND_TRUCK];
            return @out != null && string.IsNullOrEmpty(@out.assignedDock) && (@out.status == TruckStatus.queued || @out.status == TruckStatus.waitingAtGate);
        }

        /// <summary>
        /// Sim seconds the current step has waited for the player: 0 while the site, not the player, has the step's work in
        /// hand (WaitsForThePlayer), and while its start is not known yet (a save from before it was kept, until the next check).
        /// </summary>
        static double StepWaited(GameState s) => s.tutorial.stepAt != null && WaitsForThePlayer(s) ? s.time - s.tutorial.stepAt.Value : 0;

        /// <summary>
        /// The current step has waited TUTORIAL_WAIT_OWN for the player since the shift handed the yard over: the autopilot
        /// may dock the shift's own trucks too. Read off the step's start, so a player who comes back and moves the shift on
        /// has them to dock again.
        /// </summary>
        public static bool OwnTrucksFree(GameState s)
        {
            var tut = s.tutorial;
            return tut.active && tut.handoverAt != null && StepWaited(s) >= Format.SimSecondsFromGameMinutes(TUTORIAL_WAIT_OWN);
        }

        /// <summary>
        /// One of the guided shift's own two trucks, which it brought for the player to dock: the delivery (TRK-2481) and the
        /// express order's truck (TRK-2489).
        /// </summary>
        public static bool IsShiftTruck(Truck t) => t.id == Tutorial.TUTORIAL_TRUCK || t.id == Tutorial.TUTORIAL_OUTBOUND_TRUCK;

        /// <summary>
        /// The guided shift keeps this truck for the player, so the yard autopilot leaves it alone: its delivery until the
        /// player has given it a door (Truck.tutorial, as before), and once the yard is handed over its order's truck too;
        /// both until a step has waited TUTORIAL_WAIT_OWN (OwnTrucksFree). Before a handover this is Truck.tutorial alone.
        /// </summary>
        public static bool KeptForThePlayer(GameState s, Truck t)
        {
            var tut = s.tutorial;
            bool own = t.tutorial || (tut.active && tut.handoverAt != null && t.id == Tutorial.TUTORIAL_OUTBOUND_TRUCK);
            return own && !OwnTrucksFree(s);
        }

        /// <summary>
        /// A step has waited TUTORIAL_WAIT_YARD for the player: the shift hands the yard to the autopilot for the rest of it.
        /// The autopilot comes on, the opening clients' flows start as when the shift ends (staggered, not one burst), and
        /// the shift's own trucks still wait for the player (KeptForThePlayer). Once only: the clients' trucks keep coming
        /// whatever the player does next.
        /// </summary>
        static void HandOverTheYard(SimContext ctx)
        {
            var s = ctx.s;
            var tut = s.tutorial;
            tut.handoverAt = s.time;
            // whose the day's wait for a door was so far: the shift's own trucks', read off their orders as before. That is the
            // value noted since the shift's first check (until a hand-over NoteShiftWait adds every wait the delay system books
            // on their orders, and HoldTutorialOutbound takes the express order's back off both), so nothing is counted twice
            // (NoteShiftWait adds to it from now, while the shift keeps its trucks for the player)
            tut.ownAssignWait = ShiftAssignWaitSoFar(s);
            s.settings.autopilot = true;
            ContractSystem.RestartStarterFlows(ctx);
            // the shift's own trucks still on site with no door: the player can still dock them
            var mine = new List<string>();
            foreach (var id in new[] { Tutorial.TUTORIAL_TRUCK, Tutorial.TUTORIAL_OUTBOUND_TRUCK })
            {
                var t = s.trucks[id];
                if (t != null && Helpers.IsOnSite(t) && string.IsNullOrEmpty(t.assignedDock)) mine.Add(id);
            }
            string wait = Js.S(TUTORIAL_WAIT_YARD);
            Helpers.Notify(
                ctx,
                NotificationSeverity.info,
                "The yard autopilot has taken over",
                mine.Count > 0
                    ? $"The shift waited {wait} minutes for you, so your clients' trucks are on their way and the autopilot docks them. {string.Join(" and ", mine)} {(mine.Count == 1 ? "is" : "are")} still yours to dock; if a step waits {Js.S(TUTORIAL_WAIT_OWN)} minutes, the autopilot docks {(mine.Count == 1 ? "it" : "them")} too."
                    : $"The shift waited {wait} minutes for you, so your clients' trucks are on their way and the autopilot docks them while you finish the shift.",
                null,
                true);
        }

        /// <summary>
        /// The shift's own two trucks' wait for a dock assignment so far, read off their orders: the day's whole wait for a
        /// door until the hand-over, when no client's truck has come yet and no finished order has left the list.
        /// </summary>
        static double ShiftAssignWaitSoFar(GameState s)
        {
            double own = 0;
            foreach (var sh in s.shipments.ValuesInPlace)
                if (sh.delays != null && (sh.truckId == Tutorial.TUTORIAL_TRUCK || sh.truckId == Tutorial.TUTORIAL_OUTBOUND_TRUCK)) own += sh.delays.Get(DelayCause.assign);
            return own;
        }

        /// <summary>The day every guided shift starts on: a new career's first (InitialState.CreateInitialState starts one at 08:00 on it, and nothing else does).</summary>
        const int SHIFT_FIRST_DAY = 1;

        /// <summary>
        /// The day the guided shift's own trucks' wait for a door (TutorialState.ownAssignWait) is that day's: the day it
        /// handed the yard over on, or for a shift that never did, the day it started on (day 1). No day needs keeping: a
        /// shift that hands the yard over ends with that day at the latest (HandedOverShiftOver), and one that never does
        /// reaches day 2 only if a step that waits for the site, not the player (the unload, or the loading once TRK-2489 has
        /// a door), runs 16 game hours, while neither of its trucks waits for a door (the express order's wait on the stock
        /// list is taken back at each check, HoldTutorialOutbound). A save from 2.1.0 or before whose shift held the yard past
        /// midnight hands it over half an hour after it is loaded (its wait is then the hand-over's day's, as before), unless
        /// the player follows each card sooner; its wait is then put down to day 1, when that game's shift held the yard all
        /// day and no client's truck came.
        /// </summary>
        public static int ShiftWaitDay(TutorialState tut) => tut.handoverAt != null ? Format.DayOf(tut.handoverAt.Value) : SHIFT_FIRST_DAY;

        /// <summary>
        /// The delay system has booked `seconds` of a wait for a dock assignment on a truck (DelaySystem.AddDelay). While the
        /// shift runs, one of its own two trucks adds them to the shift's own wait (TutorialState.ownAssignWait): every one
        /// until a hand-over, when the shift holds the yard for the player and no client's truck comes (so the value is its
        /// orders' wait, less the express order's that HoldTutorialOutbound takes back off both); once it has handed the yard
        /// over, only while it keeps that truck for the player (KeptForThePlayer), on the hand-over's day. What the advice for
        /// that day's wait for a door reads (DelayViews.CauseAdvice). Nothing else changes.
        /// </summary>
        public static void NoteShiftWait(GameState s, Truck t, double seconds)
        {
            var tut = s.tutorial;
            if (tut.ownAssignWait == null || !tut.active || !IsShiftTruck(t)) return;
            if (tut.handoverAt != null && (!KeptForThePlayer(s, t) || Format.DayOf(s.time) != Format.DayOf(tut.handoverAt.Value))) return;
            tut.ownAssignWait = tut.ownAssignWait.Value + seconds;
        }

        /// <summary>
        /// The guided shift keeps the player on the inbound delivery and the stock list until both are done, so the express
        /// order's clock starts when the player is free to act on it.
        /// </summary>
        static void HoldTutorialOutbound(GameState s)
        {
            var @out = s.trucks[Tutorial.TUTORIAL_OUTBOUND_TRUCK];
            var sh = @out != null ? s.shipments[@out.shipmentId] : null;
            if (@out == null || sh == null || sh.status == ShipmentStatus.inTransit || sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) return;
            double due = s.time + TUTORIAL_OUTBOUND_SLACK + EXIT_ALLOWANCE + sh.transitTime;
            if (sh.deadline < due) sh.deadline = @out.deadline = due;
            // the wait the shift imposes is not a missed dock assignment, on the order or in today's totals
            var d = sh.delays;
            if (d != null && d.Get(DelayCause.assign) != 0)
            {
                var today = s.metrics.delayToday;
                if (today != null && today.Get(DelayCause.assign) != 0) today[DelayCause.assign] = Math.Max(0, today[DelayCause.assign] - d[DelayCause.assign]);
                // nor in the shift's own wait (NoteShiftWait added what the order booked since the last check: this runs only
                // while the shift runs and before the autopilot may dock TRK-2489, so before a hand-over or while it is kept)
                if (s.tutorial.ownAssignWait != null) s.tutorial.ownAssignWait = Math.Max(0, s.tutorial.ownAssignWait.Value - d[DelayCause.assign]);
                d[DelayCause.assign] = 0;
            }
            if (string.IsNullOrEmpty(@out.assignedDock) && Format.IsSet(@out.waitStartAt)) @out.waitStartAt = s.time;
        }

        /// <summary>
        /// One of the shift's own trucks still waiting for a door: on the road to the gate, at it, or in staging, with none
        /// given yet. Not one pulling out, or leaving. The delays panel names the ones the shift keeps for the player by it
        /// (DelayViews.HandedOverAssignAdvice).
        /// </summary>
        public static bool WaitsForADoor(Truck t) =>
            string.IsNullOrEmpty(t.assignedDock) &&
            (t.status == TruckStatus.scheduled || t.status == TruckStatus.delayed || t.status == TruckStatus.approaching || t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued);

        /// <summary>
        /// One of the shift's own trucks given a door another truck still has: queued for it in staging (at a hub, on the north
        /// dock lane), or at the gate. Once the yard is handed over the autopilot docks the clients' trucks too, so the door a
        /// card names can be busy with one of theirs when the player gives it.
        /// </summary>
        static bool QueuedForItsDoor(GameState s, Truck t)
        {
            if (string.IsNullOrEmpty(t.assignedDock) || (t.status != TruckStatus.queued && t.status != TruckStatus.waitingAtGate)) return false;
            var d = s.docks[t.assignedDock];
            return d != null && d.truckId != t.id;
        }

        /// <summary>
        /// While the guided shift keeps one of its own trucks waiting for the player (KeptForThePlayer) and it has no door, its
        /// order's clock waits too, at every step, as the stock list's does for the express order (HoldTutorialOutbound): the
        /// delivery keeps TUTORIAL_UNLOAD_SLACK to be unloaded, the express order TUTORIAL_OUTBOUND_SLACK to be loaded and on
        /// its way. Once the yard is handed over that holds until the truck is at its door, whoever gives it one (it may queue
        /// behind a client's truck there, QueuedForItsDoor): the autopilot, which takes them after TUTORIAL_WAIT_OWN, gives
        /// them TUTORIAL_AUTOPILOT_SLACK more. Before a hand-over only the delivery is kept (Truck.tutorial), and its deadline
        /// (80 minutes after it is due at the gate) moves only once it is less than TUTORIAL_UNLOAD_SLACK away, 36.5 game
        /// minutes into the shift: a player who docks it sooner, and sends every truck on within half an hour of its step,
        /// plays the original's game.
        /// </summary>
        static void HoldForThePlayer(GameState s)
        {
            foreach (var id in new[] { Tutorial.TUTORIAL_TRUCK, Tutorial.TUTORIAL_OUTBOUND_TRUCK })
            {
                var t = s.trucks[id];
                if (t == null || !(WaitsForADoor(t) || (s.tutorial.handoverAt != null && QueuedForItsDoor(s, t)))) continue;
                // kept for the player; or, once the yard is handed over, left to the autopilot
                bool kept = KeptForThePlayer(s, t);
                if (!kept && s.tutorial.handoverAt == null) continue;
                var sh = s.shipments[t.shipmentId];
                if (sh == null || sh.status == ShipmentStatus.inTransit || sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) continue;
                double slack = (t.direction == TruckDirection.outbound ? TUTORIAL_OUTBOUND_SLACK + EXIT_ALLOWANCE + sh.transitTime : TUTORIAL_UNLOAD_SLACK) + (kept ? 0 : TUTORIAL_AUTOPILOT_SLACK);
                if (sh.deadline < s.time + slack) sh.deadline = t.deadline = s.time + slack;
            }
        }

        /// <summary>The truck has left the site (through the exit, or gone from the map), or was never there.</summary>
        static bool LeftTheSite(GameState s, string id)
        {
            var t = s.trucks[id];
            return t == null || (t.checkedIn && !Helpers.IsOnSite(t));
        }

        /// <summary>
        /// A shift that has handed the yard over ends by itself (EndHandedOverShift) once nothing is left for the player in the
        /// yard: both its trucks have left the site, and the yard card it is on (one before the crew card) has waited
        /// TUTORIAL_WAIT_YARD for the player, since the hand-over too (so a player who came back and follows the cards still
        /// finishes it, and is paid for it, and the shift never ends just after the hand-over has told the player it is
        /// theirs to finish). The crew card and the ones after it have no yard work: a player on them is still following the
        /// shift, however long they read, so it waits for them. At the latest it ends with the day it handed the yard over on
        /// (day 1 in a new career): until it does there are no contract offers, events, goals or daily target. `dayOver` says
        /// which.
        /// </summary>
        static bool HandedOverShiftOver(GameState s, out bool dayOver)
        {
            var tut = s.tutorial;
            dayOver = Format.DayOf(s.time) > Format.DayOf(tut.handoverAt.Value);
            if (dayOver) return true;
            if (tut.step >= Tutorial.TUTORIAL_STEP.staff) return false;
            double wait = Format.SimSecondsFromGameMinutes(TUTORIAL_WAIT_YARD);
            return LeftTheSite(s, Tutorial.TUTORIAL_TRUCK) && LeftTheSite(s, Tutorial.TUTORIAL_OUTBOUND_TRUCK) && StepWaited(s) >= wait && s.time - tut.handoverAt.Value >= wait;
        }

        /// <summary>
        /// End the guided shift without its reward, as Skip does (GameCommands.SkipTutorial): the autopilot takes the yard, the
        /// shift lets go of its trucks, the first random decision waits the normal gap, and the clients' flows start (unless
        /// the shift handed the yard over: they are running already). Harmless when it is not running.
        /// </summary>
        public static void EndTutorialEarly(SimContext ctx)
        {
            var s = ctx.s;
            bool wasActive = s.tutorial.active;
            s.tutorial.active = false;
            s.tutorial.done = true;
            s.settings.autopilot = true;
            foreach (var t in s.trucks.ValuesInPlace) t.tutorial = false;
            // a quiet landing: the first random decision waits the normal gap instead of landing on the skip
            if (wasActive)
            {
                s.scheduler.nextEventAt = Math.Max(s.scheduler.nextEventAt, s.time + EVENTS.minGap);
                // the clients' flows are running already when the shift handed the yard over
                if (s.tutorial.handoverAt == null) ContractSystem.RestartStarterFlows(ctx);
            }
        }

        /// <summary>
        /// A shift that handed the yard over has nothing left for the player (HandedOverShiftOver): it ends as a skip ends it,
        /// without its reward, and the player is told what happened and what is on from now.
        /// </summary>
        static void EndHandedOverShift(SimContext ctx, bool dayOver)
        {
            var s = ctx.s;
            string what = dayOver
                ? $"The {(Format.DayOf(s.tutorial.handoverAt.Value) == 1 ? "first day" : "day")} is over, so the guided shift is over too, without its reward."
                : $"{Tutorial.TUTORIAL_TRUCK} and {Tutorial.TUTORIAL_OUTBOUND_TRUCK} have been and gone, and the shift's card has waited {Js.S(TUTORIAL_WAIT_YARD)} minutes for you, so the guided shift is over, without its reward.";
            EndTutorialEarly(ctx);
            Helpers.Notify(
                ctx,
                NotificationSeverity.info,
                "Guided shift over",
                $"{what} The yard autopilot stays on, and contract offers, events, the daily target and your career goals are on from now.",
                null,
                true,
                NotificationLink.goals);
        }

        /// <summary>End the guided shift: the autopilot takes the yard, the clients' trucks start coming, and a finished one pays.</summary>
        static void FinishTutorial(SimContext ctx)
        {
            var s = ctx.s;
            var tut = s.tutorial;
            tut.step = Tutorial.TUTORIAL_STEP.done;
            tut.active = false;
            tut.done = true;
            s.settings.autopilot = true;
            foreach (var t in s.trucks.ValuesInPlace) t.tutorial = false;
            // a quiet landing: the first random decision waits the normal gap instead of landing on the completion toast
            s.scheduler.nextEventAt = Math.Max(s.scheduler.nextEventAt, s.time + EVENTS.minGap);
            // after a handover the clients' flows are running already
            if (tut.handoverAt == null) ContractSystem.RestartStarterFlows(ctx);
            s.economy.cash += Tutorial.TUTORIAL_REWARD.cash;
            Helpers.AddLedger(ctx, LedgerKind.revenue, Tutorial.TUTORIAL_REWARD.cash, "Mission: first shift");
            s.progress.xp += Tutorial.TUTORIAL_REWARD.xp;
            ctx.fx.Add(new SoundEffect { id = SoundId.cash });
            Helpers.Notify(
                ctx,
                NotificationSeverity.success,
                "Tutorial complete",
                $"First shift done: +${Format.FmtInt(Tutorial.TUTORIAL_REWARD.cash)} and +{Js.S(Tutorial.TUTORIAL_REWARD.xp)} XP. The yard autopilot is on and your clients' trucks are on their way. Your career goals take it from here.",
                null,
                true,
                NotificationLink.goals);
        }

        /// <summary>
        /// Steps (TUTORIAL_STEP): 0 welcome, 1 click the arriving van, 2 assign a dock, 3 watch the unload and put-away, 4 the
        /// stock list, 5 load and send an order, 6 the crew, 7 a first upgrade, 8 contracts, 9 growing, 10 done. Steps 1, 4,
        /// 6, 8 and 9 advance from the HUD, step 7 when an upgrade is bought; the rest from the state here. A step that waits
        /// for the player too long hands the yard over (TUTORIAL_WAIT_YARD), and later its own trucks (TUTORIAL_WAIT_OWN), whose
        /// orders' clocks wait while they do (HoldForThePlayer); a shift that has handed the yard over ends by itself once
        /// nothing is left for the player, or with the day (HandedOverShiftOver).
        /// </summary>
        public static void TutorialSystem(SimContext ctx)
        {
            var s = ctx.s;
            var tut = s.tutorial;
            if (!tut.active) return;
            // a save from before the steps' start was kept: its wait is unknown, so it counts from now (the load)
            if (tut.stepAt == null) tut.stepAt = s.time;
            // the shift's own trucks' wait for a door, noted from its first check (its orders' wait so far: the day's whole
            // wait for a door then, in a new career); a save from before it was kept, its orders' wait so far
            if (tut.ownAssignWait == null) tut.ownAssignWait = ShiftAssignWaitSoFar(s);
            // until the loading step the player is kept on the delivery and the stock list, so the express order's clock
            // waits; not once the autopilot may dock its truck, which must be able to wait its turn for a door
            if (tut.step < Tutorial.TUTORIAL_STEP.load && !OwnTrucksFree(s)) HoldTutorialOutbound(s);
            // a truck the shift keeps waiting for the player keeps its order's clock waiting, at any step (and once the yard is
            // handed over, until it has a door)
            HoldForThePlayer(s);
            var truck = s.trucks[Tutorial.TUTORIAL_TRUCK];
            // the delivery has gone before the player docked it: turned away, or docked and unloaded by the autopilot while
            // the shift waited for the player; either way on to the stock list
            if ((tut.step == Tutorial.TUTORIAL_STEP.arrival || tut.step == Tutorial.TUTORIAL_STEP.dock) && truck == null)
            {
                SetTutorialStep(s, Tutorial.TUTORIAL_STEP.stock);
                // a turned-away delivery is cancelled; one the autopilot took is delivered, or gone from the list by now
                var sh = s.shipments.Find(x => x.truckId == Tutorial.TUTORIAL_TRUCK);
                string next = $"Have a look at your stock, then send {Tutorial.TUTORIAL_OUTBOUND_TRUCK}'s order out.";
                if (tut.handoverAt == null || sh?.status == ShipmentStatus.cancelled)
                    Helpers.Notify(ctx, NotificationSeverity.info, "Delivery turned away", $"Nothing to unload this time. {next}", null, true);
                else if (sh?.status == ShipmentStatus.delivered)
                    Helpers.Notify(ctx, NotificationSeverity.info, "Shipment received", $"The yard autopilot docked {Tutorial.TUTORIAL_TRUCK} while the shift waited, and its load is put away. {next}", null, true);
                else Helpers.Notify(ctx, NotificationSeverity.info, "Delivery gone", $"{Tutorial.TUTORIAL_TRUCK} came and went while the shift waited for you. {next}", null, true);
            }
            if (tut.step == Tutorial.TUTORIAL_STEP.dock && truck != null && !string.IsNullOrEmpty(truck.assignedDock))
            {
                SetTutorialStep(s, Tutorial.TUTORIAL_STEP.unload);
                truck.tutorial = false;
            }
            if (tut.step == Tutorial.TUTORIAL_STEP.unload)
            {
                var sh = s.shipments.Find(x => x.truckId == Tutorial.TUTORIAL_TRUCK || x.id == truck?.shipmentId);
                if (truck == null || sh?.status == ShipmentStatus.delivered)
                {
                    SetTutorialStep(s, Tutorial.TUTORIAL_STEP.stock);
                    bool belt = !string.IsNullOrEmpty(truck?.assignedDock) && s.docks[truck.assignedDock]?.conveyor == DockConveyor.fitted;
                    Helpers.Notify(
                        ctx,
                        NotificationSeverity.success,
                        "Shipment received",
                        belt
                            ? "Every cage came off on the conveyor and dropped into the sorting area, where the sorter scans each one before it is put away."
                            : "Every pallet was put away, and the stock count went up as each one landed in the racks.",
                        null,
                        false);
                }
            }
            if (tut.step == Tutorial.TUTORIAL_STEP.load)
            {
                var @out = s.trucks[Tutorial.TUTORIAL_OUTBOUND_TRUCK];
                var sh = @out != null ? s.shipments[@out.shipmentId] : s.shipments.Find(x => x.truckId == Tutorial.TUTORIAL_OUTBOUND_TRUCK);
                bool done = @out == null || sh == null || sh.status == ShipmentStatus.inTransit || sh.status == ShipmentStatus.delivered;
                if (done)
                {
                    SetTutorialStep(s, Tutorial.TUTORIAL_STEP.staff);
                    Helpers.Notify(ctx, NotificationSeverity.success, "Order on its way", "Loaded and through the gate: the client pays once it is delivered, and more if it arrives on time.", null, false);
                }
            }
            if (tut.step >= Tutorial.TUTORIAL_STEP.done) FinishTutorial(ctx);
            // a step the player has left this long: the yard stops waiting with it (the clients' trucks come, the autopilot docks them)
            else if (tut.handoverAt == null && StepWaited(s) >= Format.SimSecondsFromGameMinutes(TUTORIAL_WAIT_YARD)) HandOverTheYard(ctx);
            // handed over, and nothing left for the player in the yard (or the day is over): it ends as a skip ends it
            else if (tut.handoverAt != null && HandedOverShiftOver(s, out bool dayOver)) EndHandedOverShift(ctx, dayOver);
        }
    }
}
