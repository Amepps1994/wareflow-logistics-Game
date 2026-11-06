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
            if (s.staff == null || s.staffing == null) return (s.forklifts.Count * ECONOMY.forkliftPerHour + Warehouse.FacilityPerHour(s, ECONOMY.facilityPerHour)) * 8;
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
            // a bigger building costs more to run; accountants in the office negotiate some of it away
            double perSecond = (forklifts * ECONOMY.forkliftPerHour + Warehouse.FacilityPerHour(s, ECONOMY.facilityPerHour)) / GAME_HOUR;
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
                var last = e.ledger.Last();
                if (last != null && last.kind == LedgerKind.cost && last.label == "Facility, equipment & energy" && s.time - last.t < 60)
                {
                    last.amount -= amount;
                    last.t = s.time;
                }
                else Helpers.AddLedger(ctx, LedgerKind.cost, -amount, "Facility, equipment & energy");
            }

            if (s.tick % 30 == 3)
            {
                // Detention: carriers bill for time on site beyond the free window. A collection's truck waits its turn on
                // purpose (it has no deadline), so it bills none.
                foreach (var t in s.trucks.Values)
                {
                    if (!Helpers.IsOnSite(t) || !Format.IsSet(t.gateInAt) || s.shipments[t.shipmentId]?.collection == true) continue;
                    double dwell = Format.GameMinutes(s.time - t.gateInAt);
                    double over = dwell - ECONOMY.detentionFreeMinutes;
                    if (over <= 0) continue;
                    double owed = Math.Floor(over * ECONOMY.detentionPerMinute * ctx.mods.detention);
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
                });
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

            if (!s.gameOver && e.cash < CREDIT_LIMIT)
            {
                s.gameOver = true;
                Helpers.Notify(ctx, NotificationSeverity.critical, "Credit line exhausted", "WareFlow can no longer pay its bills. Start a new game to try again.");
            }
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
                s.progress.level = next.level;
                RefreshActiveSkus(s);
            }
            if (ActiveSkusFor(s).Count != s.activeSkus.Count) RefreshActiveSkus(s);
            TutorialSystem(ctx);
        }

        /// <summary>Time the guided shift gives the player, from the step that asks for it, to send its express order on its way.</summary>
        const double TUTORIAL_OUTBOUND_SLACK = 45 * SIM_SECONDS_PER_GAME_MINUTE;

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
                d[DelayCause.assign] = 0;
            }
            if (string.IsNullOrEmpty(@out.assignedDock) && Format.IsSet(@out.waitStartAt)) @out.waitStartAt = s.time;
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
            ContractSystem.RestartStarterFlows(ctx);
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
        /// 6, 8 and 9 advance from the HUD, step 7 when an upgrade is bought; the rest from the state here.
        /// </summary>
        public static void TutorialSystem(SimContext ctx)
        {
            var s = ctx.s;
            var tut = s.tutorial;
            if (!tut.active) return;
            // until the loading step the player is kept on the delivery and the stock list, so the express order's clock waits
            if (tut.step < Tutorial.TUTORIAL_STEP.load) HoldTutorialOutbound(s);
            var truck = s.trucks[Tutorial.TUTORIAL_TRUCK];
            // the player turned the delivery away before docking it: there is nothing to unload, so on to the stock list
            if ((tut.step == Tutorial.TUTORIAL_STEP.arrival || tut.step == Tutorial.TUTORIAL_STEP.dock) && truck == null)
            {
                tut.step = Tutorial.TUTORIAL_STEP.stock;
                Helpers.Notify(ctx, NotificationSeverity.info, "Delivery turned away", $"Nothing to unload this time. Have a look at your stock, then send {Tutorial.TUTORIAL_OUTBOUND_TRUCK}'s order out.", null, true);
            }
            if (tut.step == Tutorial.TUTORIAL_STEP.dock && truck != null && !string.IsNullOrEmpty(truck.assignedDock))
            {
                tut.step = Tutorial.TUTORIAL_STEP.unload;
                truck.tutorial = false;
            }
            if (tut.step == Tutorial.TUTORIAL_STEP.unload)
            {
                var sh = s.shipments.Find(x => x.truckId == Tutorial.TUTORIAL_TRUCK || x.id == truck?.shipmentId);
                if (truck == null || sh?.status == ShipmentStatus.delivered)
                {
                    tut.step = Tutorial.TUTORIAL_STEP.stock;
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
                    tut.step = Tutorial.TUTORIAL_STEP.staff;
                    Helpers.Notify(ctx, NotificationSeverity.success, "Order on its way", "Loaded and through the gate: the client pays once it is delivered, and more if it arrives on time.", null, false);
                }
            }
            if (tut.step >= Tutorial.TUTORIAL_STEP.done) FinishTutorial(ctx);
        }
    }
}
