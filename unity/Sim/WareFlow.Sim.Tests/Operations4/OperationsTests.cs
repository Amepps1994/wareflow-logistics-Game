using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Operations;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Operations4
{
    /// <summary>
    /// The realistic operations pass (Config.Operations): trucks locked onto their doors and let go (DockLock), the
    /// forklift pre-use check (PreUseCheck), staggered rest breaks and the small hours (StaffBreaks), and the cold chain
    /// for frozen goods (ColdChain).
    /// </summary>
    public class OperationsTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        static Ported.SimHarness Game()
        {
            var h = Create();
            Quiet(h.s);
            return h;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Locked onto the door and let go
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "a truck that backs onto a door gets no work until it is chocked and the leveller is down")]
        public void LockedOnFirst()
        {
            var h = Game();
            Truck docked = null;
            // the first truck to back onto a door in the opening hours
            Assert.True(h.Run(2 * HOUR, () =>
            {
                docked = h.s.trucks.Values.FirstOrDefault(t => Helpers.IsDockedStatus(t) && Format.IsSet(t.dockedAt) && h.s.time - t.dockedAt < TICK * 1.5 && t.assignedDock != null);
                return docked != null;
            }), "no truck docked");
            var d = h.s.docks[docked.assignedDock];
            double lockIn = DockLock.LockIn(h.s, d);
            Assert.True(lockIn >= DOCK_LOCK.inChecker * MIN - 1e-9 && lockIn <= DOCK_LOCK.inAlone * MIN + 1e-9);
            Assert.True(DockLock.Securing(h.s, docked));
            Assert.False(DockLock.Open(h.s, docked));
            // nothing for its door while it is secured: no unload or load job, and no pick goes straight onto it (a checker
            // who gets to the door meanwhile makes it the quicker lock-in)
            h.Run(DOCK_LOCK.inChecker * MIN - 2 * TICK);
            Assert.True(DockLock.Securing(h.s, docked));
            Assert.DoesNotContain(h.s.tasks.Values, k => k.truckId == docked.id && (k.type == TaskType.unload || k.type == TaskType.load));
            Assert.Contains("leveller", docked.note);
            // locked on: the door's work opens (an inbound delivery's pallets get their jobs)
            h.Run(DOCK_LOCK.inAlone * MIN);
            Assert.False(DockLock.Securing(h.s, docked));
            if (docked.direction == TruckDirection.inbound && docked.cargo.Count > 0)
                Assert.Contains(h.s.tasks.Values, k => k.truckId == docked.id && k.type == TaskType.unload);
        }

        [Fact(DisplayName = "a truck done at its door stays on it while it is let go, then pulls away")]
        public void LetGoThenLeaves()
        {
            var h = Game();
            Truck done = null;
            double from = 0;
            Assert.True(h.Run(4 * HOUR, () =>
            {
                done = h.s.trucks.Values.FirstOrDefault(t => t.releaseAt != null);
                from = h.s.time;
                return done != null;
            }), "no truck finished at a door");
            var d = h.s.docks[done.assignedDock];
            Assert.NotNull(d);
            double planned = done.releaseAt.Value - from;
            bool loaded = done.direction == TruckDirection.outbound && done.cargo.Count > 0;
            double most = (loaded ? DOCK_LOCK.outLoadedAlone : DOCK_LOCK.outEmpty) * MIN;
            double least = (loaded ? DOCK_LOCK.outLoadedChecker : DOCK_LOCK.outEmpty) * MIN;
            // (set in the tick before `from` was read: a tick short of the whole let-go)
            Assert.InRange(planned, least - 2 * TICK, most + TICK);
            Assert.True(DockLock.Releasing(done));
            // still on its door, the door's status unchanged, a note on what is being done
            h.Run(least - 2 * TICK);
            Assert.True(Helpers.IsDockedStatus(done));
            Assert.Equal(d.id, done.assignedDock);
            Assert.False(string.IsNullOrEmpty(done.note));
            // then it pulls away, and the let-go is over
            h.Run(most + 2);
            Assert.NotEqual(TruckStatus.loading, done.status);
            Assert.NotEqual(TruckStatus.unloading, done.status);
            Assert.Null(done.releaseAt);
        }

        [Fact(DisplayName = "a carrier's booked slot allows for the dock routine: locking on, and letting a loaded truck go")]
        public void BookedSlotsAllowForTheRoutine()
        {
            var h = Game();
            var ctx = h.Ctx();
            string id = ScheduleSystem.ScheduleOutbound(ctx, new OutboundOpts { sku = "BX-M", pallets = 2, etaMinutes = 30, allowanceMinutes = 40 });
            Assert.NotNull(id);
            var sh = h.s.shipments[id];
            Assert.Equal(sh.eta + 40 * MIN + sh.transitTime + Math.Ceiling(DOCK_LOCK.inAlone) * MIN + DOCK_LOCK.outLoadedAlone * MIN, sh.deadline, 6);
            // it pulls out by its leave-by time, so its loading is to be done the let-go sooner
            Assert.Equal(sh.deadline - sh.transitTime - EXIT_ALLOWANCE, Helpers.LeaveBy(sh), 6);
            Assert.Equal(DOCK_LOCK.outLoadedAlone * MIN, DockLock.LetGoAllowance(h.s), 6);
            string inbound = ScheduleSystem.ScheduleInbound(ctx, new InboundOpts { sku = "BX-M", pallets = 2, etaMinutes = 25 });
            var d = h.s.shipments[inbound];
            Assert.True(d.deadline - d.eta > 75 * MIN * 0.5 + DOCK_LOCK.inAlone * MIN - 1e-6);
        }

        [Fact(DisplayName = "the guided first shift keeps its doors as they were: no lock-in, and a truck done at its door leaves at once")]
        public void NotInTheGuidedShift()
        {
            var h = Create(tutorial: true);
            Assert.True(h.s.tutorial.active);
            var d = h.s.docks.Values.First();
            var t = h.s.trucks.Values.First(x => Helpers.IsDockedStatus(x));
            Assert.Equal(0, DockLock.LockIn(h.s, d));
            Assert.Equal(0, DockLock.LockOut(h.s, d, t));
            Assert.Equal(0, DockLock.LetGoAllowance(h.s));
        }

        // -------------------------------------------------------------------------------------------------------------
        // The pre-use check
        // -------------------------------------------------------------------------------------------------------------

        static (Forklift f, StaffMember m) Crewed(Ported.SimHarness h)
        {
            var f = h.s.forklifts.Values.First(x => StaffSystem.Crewed(h.s, x));
            return (f, StaffSystem.DriverOf(h.s, f));
        }

        [Fact(DisplayName = "the first operator of the shift checks the forklift before driving it, once a shift")]
        public void CheckedOnceAShift()
        {
            var h = Game();
            // (round 5: the cycle counts switched off, so no forklift is on a count when the check is begun by hand)
            h.cmd.SetCycleCounts(false);
            h.Run(1);
            var (f, m) = Crewed(h);
            Assert.Null(f.checkedAt);
            PreUseCheck.Begin(h.Ctx(), f, m);
            Assert.True(PreUseCheck.Checking(h.s, f));
            Assert.Equal(h.s.time + PRE_USE.minutes * MIN, f.checkUntil.Value, 6);
            Assert.False(TaskSystem.ForkliftAvailable(h.s, f));
            Assert.Equal(1, h.s.metrics.checksToday);
            Assert.StartsWith("Pre-use check", Describe.ForkliftActivity(h.s, f));
            // a second operator in the same shift does not check it again
            double until = f.checkUntil.Value;
            PreUseCheck.Begin(h.Ctx(), f, m);
            Assert.Equal(until, f.checkUntil.Value, 6);
            Assert.Equal(1, h.s.metrics.checksToday);
            h.Run(PRE_USE.minutes * MIN + 1);
            Assert.False(PreUseCheck.Checking(h.s, f));
            Assert.Null(f.checkUntil);
        }

        [Fact(DisplayName = "at the shift change each forklift is checked by its new operator before its first job")]
        public void CheckedAtTheShiftChange()
        {
            var h = Game();
            // the day shift ends at 14:00, six game hours after the 08:00 start
            h.Run(6 * HOUR + 40 * MIN);
            double start = Staff.ShiftStartedAt(h.s.time);
            foreach (var f in h.s.forklifts.Values.Where(x => StaffSystem.Crewed(h.s, x)))
                Assert.True(f.checkedAt != null && f.checkedAt.Value >= start, $"{f.id} not checked since {start}");
            Assert.True((h.s.metrics.checksToday ?? 0) >= 1);
        }

        [Fact(DisplayName = "a worn forklift may show its worn part at the check: replaced there and then, its wear back to the onset")]
        public void DefectFound()
        {
            var h = Game();
            h.Run(1);
            var (f, m) = Crewed(h);
            f.busyTime = (WEAR.onsetHours + 200) * HOUR;
            double p = PreUseCheck.CatchChance(f);
            Assert.Equal(Math.Min(PRE_USE.maxChance, WEAR.maxPerHour * PRE_USE.shiftHours * PRE_USE.catchShare), p, 9);
            // a stream whose next draw finds it
            h.s.maintenance ??= Maintenance.EmptyMaintenance(h.s.seed);
            int seed = 1;
            for (; seed < 10000; seed++)
            {
                int r = seed;
                if (Rng.Next(ref r) < p) break;
            }
            h.s.maintenance.rng = seed;
            double cash = h.s.economy.cash;
            PreUseCheck.Begin(h.Ctx(), f, m);
            h.Run(PRE_USE.minutes * MIN + 0.5);
            Assert.True(f.brokenUntil > h.s.time);
            Assert.Equal(WEAR.onsetHours, Maintenance.WearHours(f), 6);
            Assert.Equal(0, Maintenance.WearHazard(f) - Math.Max(0, Maintenance.AgeDays(f) - WEAR.ageOnsetDays) * WEAR.perAgeDay, 9);
            Assert.True(h.s.economy.cash <= cash - PRE_USE.repairCost + 1e-6 + 500, "the fitter is paid");
            Assert.Contains(h.s.maintenance.log, e => e.kind == MaintenanceKind.found && e.forkliftId == f.id && e.cost == PRE_USE.repairCost);
            Assert.Equal(1, h.s.metrics.defectsToday);
        }

        [Fact(DisplayName = "a forklift that is not worn shows nothing at its check, and draws nothing from the service's stream")]
        public void NothingOnANewForklift()
        {
            var h = Game();
            h.Run(1);
            var (f, m) = Crewed(h);
            Assert.Equal(0, PreUseCheck.CatchChance(f));
            int? rng = h.s.maintenance?.rng;
            PreUseCheck.Begin(h.Ctx(), f, m);
            h.Run(PRE_USE.minutes * MIN + 0.5);
            Assert.Equal(rng, h.s.maintenance?.rng);
            Assert.Null(h.s.metrics.defectsToday);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Rest breaks and the small hours
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "every floor member of the day shift has one staggered break in the middle of the shift")]
        public void StaggeredBreaks()
        {
            var h = Game();
            var overAllowance = new List<string>();
            bool sawParked = false;
            // from 08:00 to 13:30, a look every quarter of a sim second
            for (int i = 0; i < (int)(5.5 * HOUR / (15 * TICK)); i++)
            {
                h.Run(15 * TICK);
                var crew = h.s.staff.Values.Where(m => m.shift == ShiftId.day && StaffRoles.IsFloor(m.role) && m.status != StaffStatus.offsite).ToList();
                foreach (var g in crew.GroupBy(m => m.role))
                {
                    int away = g.Count(m => StaffSystem.OnBreak(h.s, m));
                    if (away > StaffSystem.BreakAllowance(g.Count())) overAllowance.Add($"{g.Key} {away}/{g.Count()} at {Format.ClockString(h.s.time)}");
                }
                foreach (var f in h.s.forklifts.Values)
                {
                    var away = StaffSystem.OnBreakFrom(h.s, f);
                    if (away == null) continue;
                    sawParked = true;
                    // a forklift parked for a break is no staffing problem, and says why it stands
                    Assert.DoesNotContain(f, StaffSystem.UncrewedForklifts(h.s));
                    Assert.Contains("rest break", Describe.ForkliftActivity(h.s, f));
                }
            }
            Assert.True(overAllowance.Count == 0, string.Join("; ", overAllowance.Take(8)));
            Assert.True(sawParked, "no operator parked for a break");
            double shiftStart = Staff.ShiftStartedAt(h.s.time);
            var floor = h.s.staff.Values.Where(m => m.shift == ShiftId.day && StaffRoles.IsFloor(m.role) && !m.dismissed && m.status != StaffStatus.offsite).ToList();
            Assert.NotEmpty(floor);
            foreach (var m in floor)
            {
                Assert.True(m.restedAt != null, $"{m.id} ({m.role}) had no break");
                double into = (m.restedAt.Value - shiftStart) / HOUR;
                Assert.InRange(into, BREAKS.windowStart, 7);
                Assert.False(StaffSystem.OnBreak(h.s, m) && h.s.time - m.restedAt.Value > BREAKS.minutes * MIN + 1);
            }
            Assert.Equal(floor.Count, h.s.metrics.breaksToday);
            // an operator back from a break takes their forklift without a second walk-round: none before the 14:00 change
            Assert.Null(h.s.metrics.checksToday);
            // the office takes its own lunch at its desks
            Assert.All(h.s.staff.Values.Where(m => StaffRoles.IsOffice(m.role)), m => Assert.Null(m.restedAt));
        }

        [Fact(DisplayName = "no breaks while the guided first shift runs")]
        public void NoBreaksInTheGuidedShift()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            h.Run(2.5 * HOUR);
            if (h.s.tutorial.active) Assert.All(h.s.staff.Values, m => Assert.Null(m.restedAt));
        }

        [Fact(DisplayName = "the small hours: the floor works 6% slower from 2 to 5 in the morning, a night owl and the office as ever")]
        public void SmallHours()
        {
            var h = Game();
            var m = h.s.staff.Values.First(x => x.role == StaffRole.@operator && x.trait != StaffTraitId.nightOwl);
            double day = h.s.time;
            Assert.Equal(1, StaffSystem.SmallHours(h.s, m));
            // 03:00 is 19 game hours after the 08:00 start
            h.s.time = day + 19 * HOUR;
            Assert.Equal(SMALL_HOURS.pace, StaffSystem.SmallHours(h.s, m));
            var owl = new StaffMember { role = StaffRole.@operator, trait = StaffTraitId.nightOwl };
            Assert.Equal(1, StaffSystem.SmallHours(h.s, owl));
            Assert.Equal(1, StaffSystem.SmallHours(h.s, new StaffMember { role = StaffRole.manager }));
            h.s.time = day + 21 * HOUR;
            Assert.Equal(1, StaffSystem.SmallHours(h.s, m));
        }

        // -------------------------------------------------------------------------------------------------------------
        // The cold chain
        // -------------------------------------------------------------------------------------------------------------

        static Pallet StoredPallet(Ported.SimHarness h) =>
            h.s.pallets.Values.First(p => p.loc is PalletInSlot ps && h.L().slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(p.taskId) && string.IsNullOrEmpty(p.shipmentId));

        /// <summary>A quiet game with a cold room (frozen goods are kept only where there is one).</summary>
        static Ported.SimHarness Freezer()
        {
            var h = Game();
            h.s.progress.level = 3;
            h.s.economy.cash += 50000;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.coldRoom).ok);
            Assert.True(ColdChain.Applies(h.L()));
            return h;
        }

        [Fact(DisplayName = "no freezer, no cold chain: frozen goods at a site without a cold room run no clock")]
        public void NoFreezerNoClock()
        {
            var h = Game();
            Assert.False(ColdChain.Applies(h.L()));
            var p = StoredPallet(h);
            p.sku = "PEA-F";
            ColdChain.Out(h.Ctx(), p);
            Assert.Null(p.warmSince);
        }

        [Fact(DisplayName = "a frozen pallet out of the cold chain too long is probed and written off in part, once")]
        public void ColdChainBreach()
        {
            var h = Freezer();
            var p = StoredPallet(h);
            p.sku = "PEA-F";
            Assert.True(ColdChain.Frozen(p));
            ColdChain.Out(h.Ctx(), p);
            Assert.Equal(h.s.time, p.warmSince.Value, 6);
            double first = p.warmSince.Value;
            ColdChain.Out(h.Ctx(), p);
            Assert.Equal(first, p.warmSince.Value, 6);
            double penalties = h.s.economy.penaltiesToday;
            h.Run(COLD_CHAIN.minutes * MIN - 2);
            Assert.Null(p.thawed);
            h.Run(3);
            Assert.True(p.thawed);
            Assert.Equal(1, h.s.metrics.coldBreachesToday);
            Assert.True(h.s.economy.penaltiesToday > penalties);
            Assert.Contains(h.s.notifications, n => n.title.Contains(p.id) && n.title.Contains("freezer"));
            h.Run(5);
            Assert.Equal(1, h.s.metrics.coldBreachesToday);
            // back in a freezer rack (or on its truck) the clock stops
            ColdChain.In(p);
            Assert.Null(p.warmSince);
            Assert.Equal(0, ColdChain.MinutesOut(h.s, p));
        }

        [Fact(DisplayName = "frozen work goes first, more urgently the longer it is out; other goods gain nothing")]
        public void FrozenFirst()
        {
            var h = Freezer();
            var p = StoredPallet(h);
            var k = new Task { id = "T-X", type = TaskType.putaway, palletId = p.id };
            Assert.Equal(0, ColdChain.Urgency(h.s, k));
            p.sku = "PEA-F";
            Assert.Equal(0, ColdChain.Urgency(h.s, k));
            k.type = TaskType.unload;
            Assert.Equal(COLD_CHAIN.unloadBoost, ColdChain.Urgency(h.s, k));
            k.type = TaskType.putaway;
            p.warmSince = h.s.time - 5 * MIN;
            Assert.Equal(COLD_CHAIN.outBoost + 5 * COLD_CHAIN.perMinute, ColdChain.Urgency(h.s, k), 6);
            p.warmSince = h.s.time - 60 * MIN;
            Assert.Equal(COLD_CHAIN.maxBoost, ColdChain.Urgency(h.s, k), 6);
        }

        [Fact(DisplayName = "a frozen order is picked to the door: its picks wait until its truck is on its way in")]
        public void PickedToTheDoor()
        {
            var h = Freezer();
            var p = StoredPallet(h);
            p.sku = "PEA-F";
            var sh = h.s.shipments.Values.First(x => x.type == ShipmentType.outbound && x.truckId != null);
            var t = h.s.trucks[sh.truckId];
            var k = new Task { id = "T-Y", type = TaskType.pick, palletId = p.id, shipmentId = sh.id };
            var was = t.status;
            t.status = TruckStatus.scheduled;
            Assert.True(ColdChain.HoldPick(h.s, k, p));
            t.status = TruckStatus.approaching;
            Assert.False(ColdChain.HoldPick(h.s, k, p));
            t.status = TruckStatus.scheduled;
            k.manual = true;
            Assert.False(ColdChain.HoldPick(h.s, k, p));
            k.manual = false;
            p.sku = "BX-M";
            Assert.False(ColdChain.HoldPick(h.s, k, p));
            t.status = was;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Old careers
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "a save from before the operations pass loads and plays: no new field is needed")]
        public void OldSavesPlay()
        {
            var h = Game();
            h.Run(30);
            string json = Save.SaveSystem.Serialize(Save.SaveSystem.MakeSaveFile(h.s, null, null));
            foreach (var field in new[] { "releaseAt", "checkedAt", "checkUntil", "breakOf", "restedAt", "restUntil", "warmSince", "thawed", "breaksToday", "checksToday", "defectsToday", "coldBreachesToday" })
                Assert.DoesNotContain($"\"{field}\"", json);
        }
    }
}
