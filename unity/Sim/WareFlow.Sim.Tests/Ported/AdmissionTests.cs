using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Systems.TaskSystem;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Tests.Ported.Invariants;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/admission.test.ts: dispatch admission. A lane takes work for as many forklifts as it can (the one inside it
    /// and one on its way or queueing at its mouth); further jobs for it wait in the list, saying why, while the spare
    /// forklifts take other work. A lane shut by a forklift broken down inside it takes none, and one queueing for it
    /// without a pallet hands its job back. A charger's bay with a forklift standing in it is not free, booked or not.
    /// </summary>
    public class AdmissionTests
    {
        /// <summary>Three crewed forklifts at Southfield standing idle, no other work, no new work coming in.</summary>
        static SimHarness ThreeIdle()
        {
            var h = Create(tutorial: true, seed: 11);
            Quiet(h.s);
            h.cmd.SkipTutorial();
            h.s.economy.cash += 60000;
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            Assert.True(h.Run(400, () => h.s.forklifts.Values.All(f => !string.IsNullOrEmpty(f.driverId) && h.s.staff[f.driverId]?.status == StaffStatus.working)), "all three forklifts crewed");
            h.cmd.SetAutopilot(false);
            Assert.True(h.Run(600, () => h.s.forklifts.Values.All(f => string.IsNullOrEmpty(f.taskId)) && !h.s.trucks.Values.Any(t => !string.IsNullOrEmpty(t.assignedDock))), "the opening truck done");
            foreach (var k in h.s.tasks.Values) h.s.tasks.Remove(k.id);
            foreach (var p in h.s.pallets.Values) p.taskId = null;
            return h;
        }

        /// <summary>Pallets in the racks of one aisle, and a recount job for each of `n` of them (a forklift drives in and scans it).</summary>
        static List<Task> Recounts(SimHarness h, string aisle, int n)
        {
            var L = h.L();
            bool InAisle(Pallet p) => p.loc is PalletInSlot l && L.nodes[L.slots[l.slotId].node]?.zone == aisle;
            FillRacks(h);
            var pallets = h.s.pallets.Values.Filter(p => InAisle(p) && string.IsNullOrEmpty(p.taskId));
            if (pallets.Count > n) pallets = pallets.GetRange(0, n);
            Assert.True(pallets.Count == n, $"{n} pallets in {aisle}");
            return pallets.Map(p =>
            {
                var at = new EndpointSlot(p.loc is PalletInSlot l ? l.slotId : "");
                return Factories.CreateTask(h.s, TaskType.recount, at, at, new TaskOpts { palletId = p.id, priority = 66 });
            });
        }

        /// <summary>Forklifts in `zone` or with it still to queue for.</summary>
        static int Claiming(SimHarness h, string zone) => h.s.forklifts.Values.Count(f => f.locks.Contains(zone) || PlannedLanes(f).Contains(zone));

        static StepAcquire Acquire(string zone, Vec2 wait) => new StepAcquire { zone = zone, wait = wait };

        [Fact(DisplayName = "a forklift plans the lanes it still has to queue for, once each, and the claims count the one inside too")]
        public void AForkliftPlansTheLanesItStillHasToQueueForOnceEachAndTheClaimsCountTheOneInsideToo()
        {
            var h = Create();
            var f = h.s.forklifts["FL-01"];
            var o = h.s.forklifts["FL-02"];
            f.steps = new List<ForkliftStep>
            {
                new StepDrive { path = new List<Vec2> { new Vec2(0, 0), new Vec2(1, 0) } },
                Acquire("aisle:A1", new Vec2(0, 0)),
                new StepRelease { zone = "aisle:A1" },
                Acquire("dock:D2", new Vec2(0, 0)),
                Acquire("aisle:A1", new Vec2(0, 0)),
            };
            f.stepIndex = 0;
            f.locks = new List<string>();
            Assert.Equal(new List<string> { "aisle:A1", "dock:D2" }, PlannedLanes(f));
            // one it already holds is not ahead of it
            f.locks = new List<string> { "aisle:A1" };
            Assert.Equal(new List<string> { "dock:D2" }, PlannedLanes(f));
            f.locks = new List<string>();
            h.s.locks = new OrderedMap<string> { ["aisle:A1"] = o.id };
            o.locks = new List<string> { "aisle:A1" };
            o.steps = new List<ForkliftStep>();
            var claims = LaneClaims(h.s);
            Assert.True(claims["aisle:A1"] == 2, "the one inside and the one on its way");
            Assert.Equal(1, claims["dock:D2"]);
        }

        [Fact(DisplayName = "three recounts in one aisle: never more than 2 forklifts on it at once, the third job says why it waits, and all three get done")]
        public void ThreeRecountsInOneAisleNeverMoreThanLaneAdmitForkliftsOnItAtOnceTheThirdJobSaysWhyItWaitsAndAllThreeGetDone()
        {
            var h = ThreeIdle();
            var jobs = Recounts(h, "aisle:A1", 3);
            int most = 0;
            string held = null;
            bool done = h.Run(900, () =>
            {
                most = Math.Max(most, Claiming(h, "aisle:A1"));
                foreach (var t in jobs) if (h.s.tasks[t.id]?.heldBy == "aisle:A1" && string.IsNullOrEmpty(held)) held = h.s.tasks[t.id].blockedReason;
                return jobs.All(t => h.s.tasks[t.id] == null);
            });
            Assert.True(done, "all three recounts done");
            Assert.True(most <= LANE_ADMIT, $"at most {LANE_ADMIT} forklifts in or heading for the aisle (saw {most})");
            Assert.True(!string.IsNullOrEmpty(held), "a job was held back while the aisle was full");
            Assert.Matches(new Regex("^Aisle 1 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through$"), held);
            Assert.Equal(new List<string>(), CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a player's own order is not held back by the stricter rule: it goes while the lane has room to queue")]
        public void APlayersOwnOrderIsNotHeldBackByTheStricterRuleItGoesWhileTheLaneHasRoomToQueue()
        {
            var h = ThreeIdle();
            var ab = Recounts(h, "aisle:A1", 2);
            var a = ab[0];
            var b = ab[1];
            Assert.True(h.Run(2, () => new[] { a, b }.All(t => h.s.tasks[t.id]?.status == TaskStatus.active)), "two jobs under way");
            // the aisle has its two (both still on their way): an automatic job would wait, the player's order for the free forklift goes
            var free = h.s.forklifts.Find(f => string.IsNullOrEmpty(f.taskId));
            var auto = Recounts(h, "aisle:A1", 1)[0];
            var mine = Recounts(h, "aisle:A1", 1)[0];
            h.s.tasks[mine.id].manual = true;
            h.s.tasks[mine.id].forkliftId = free.id;
            h.Run(1);
            Assert.True(h.s.tasks[mine.id]?.status == TaskStatus.active, "the player's order started");
            Assert.Null(h.s.tasks[mine.id]?.heldBy);
            Assert.Equal(TaskStatus.pending, h.s.tasks[auto.id]?.status);
            Assert.Equal("aisle:A1", h.s.tasks[auto.id]?.heldBy);
        }

        [Fact(DisplayName = "a lane shut by a breakdown takes no work, and one queueing for it with no pallet aboard hands its job back and is free for other work")]
        public void ALaneShutByABreakdownTakesNoWorkAndOneQueueingForItWithNoPalletAboardHandsItsJobBackAndIsFreeForOtherWork()
        {
            var h = ThreeIdle();
            var two = Recounts(h, "aisle:A1", 2);
            var first = two[0];
            var second = two[1];
            // the first forklift drives into the aisle and the second queues for it
            Forklift inside = null;
            Forklift queued = null;
            Assert.True(h.Run(120, () =>
            {
                inside = h.s.forklifts.Find(f => h.s.locks["aisle:A1"] == f.id && f.taskId == first.id && f.z < -27);
                queued = h.s.forklifts.Find(f => f.taskId == second.id && f.waitingFor == "aisle:A1");
                return inside != null && queued != null;
            }), "one in the aisle, one queueing for it");
            EventSystem.BreakDown(h.Ctx(), inside, 90);
            var third = Recounts(h, "aisle:A1", 3)[2];
            h.Run(3);
            // the queueing one has let its job go and stands free; both jobs wait in the list, saying why
            Assert.True(queued.taskId == null, "the queueing forklift handed its job back");
            Assert.Equal(TaskStatus.pending, h.s.tasks[second.id]?.status);
            foreach (var t in new[] { first, second, third })
            {
                var k = h.s.tasks[t.id];
                Assert.Equal(TaskStatus.pending, k.status);
                Assert.Equal("aisle:A1", k.heldBy);
                Assert.Matches(new Regex($"^Aisle 1 is shut: {Regex.Escape(inside.id)} has broken down in it \\(back in service at \\d\\d:\\d\\d\\)$"), k.blockedReason);
            }
            // once repaired and out of the aisle the jobs go again, and all get done
            Assert.True(h.Run(1200, () => new[] { first, second, third }.All(t => h.s.tasks[t.id] == null)), "all three done after the repair");
            Assert.Equal(new List<string>(), CheckInvariants(h.s));
        }

        static List<string> Held(GameState s) => s.tasks.Values.Map(t => $"{t.id}|{t.heldBy ?? "null"}|{t.blockedReason}");

        [Fact(DisplayName = "a job held back by a full lane loads from a save held back the same way, and the run carries on identically")]
        public void AJobHeldBackByAFullLaneLoadsFromASaveHeldBackTheSameWayAndTheRunCarriesOnIdentically()
        {
            var h = ThreeIdle();
            Recounts(h, "aisle:A1", 3);
            Assert.True(h.Run(60, () => h.s.tasks.Values.Any(t => !string.IsNullOrEmpty(t.heldBy))), "a job held back");
            var loaded = Group5Helpers.SaveAndLoad(h.s);
            Assert.True(loaded != null, "the save loads");
            var copy = new Simulation(loaded.state);
            Assert.Equal(Held(h.s), Held(copy.state));
            for (int i = 0; i < 30 * 120; i++)
            {
                h.sim.Tick();
                copy.Tick();
            }
            Assert.Equal(Stringify(h.s.forklifts), Stringify(copy.state.forklifts));
            Assert.Equal(Stringify(h.s.tasks), Stringify(copy.state.tasks));
        }

        [Fact(DisplayName = "a save from before held jobs (no heldBy on its jobs) loads, and its jobs are judged afresh")]
        public void ASaveFromBeforeHeldJobsNoHeldByOnItsJobsLoadsAndItsJobsAreJudgedAfresh()
        {
            var h = ThreeIdle();
            Recounts(h, "aisle:A1", 3);
            Assert.True(h.Run(60, () => h.s.tasks.Values.Any(t => !string.IsNullOrEmpty(t.heldBy))));
            var file = Group5Helpers.SaveJson(h.s);
            // as 1.9 wrote it: no heldBy, and the old lane rule left no reason on the job
            foreach (var p in ((JObject)file["state"]["tasks"]).Properties())
            {
                var t = (JObject)p.Value;
                t.Remove("heldBy");
                t["blockedReason"] = "";
            }
            var loaded = SaveSystem.RestoreSave(file);
            Assert.True(loaded != null, "the save loads");
            var sim = new Simulation(loaded.state);
            for (int i = 0; i < 12; i++) sim.Tick();
            Assert.True(sim.state.tasks.Values.Any(t => t.heldBy == "aisle:A1" && Regex.IsMatch(t.blockedReason, "Aisle 1 has 2 forklifts")), "held again, with its reason");
        }

        [Fact(DisplayName = "busy Regional traffic with ten forklifts runs the same tick for tick at 1x and at 8x")]
        public void BusyRegionalTrafficWithTenForkliftsRunsTheSameTickForTickAt1xAndAt8x()
        {
            Simulation Make()
            {
                var sim = new Simulation(Group5Helpers.OpenSite("regional", 1000, 400000, 4));
                var cmd = new GameCommands(sim);
                for (int k = 0; k < 6; k++) Assert.True(cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
                return sim;
            }
            var slow = Make();
            var fast = Make();
            slow.speed = 1;
            fast.speed = 8;
            // 120 sim seconds: 60 fps for 120 s at 1x, for 15 s at 8x (four ticks a frame)
            for (int i = 0; i < 60 * 120; i++) slow.Advance(1.0 / 60);
            for (int i = 0; i < 60 * 15; i++) fast.Advance(1.0 / 60);
            Assert.Equal(slow.state.tick, fast.state.tick);
            Assert.True(slow.state.tasks.Values.Any(t => t.status == TaskStatus.active), "the forklifts are at work");
            Assert.Equal(Stringify(slow.state.forklifts), Stringify(fast.state.forklifts));
            Assert.Equal(Stringify(slow.state.tasks), Stringify(fast.state.tasks));
        }

        [Fact(DisplayName = "a charger's bay with a forklift standing in it is not free, booked or not; its own bay is free to that forklift")]
        public void AChargersBayWithAForkliftStandingInItIsNotFreeBookedOrNotItsOwnBayIsFreeToThatForklift()
        {
            var h = Create();
            Quiet(h.s);
            var L = h.L();
            var c = L.chargers[0];
            var f = h.s.forklifts["FL-01"];
            var o = h.s.forklifts["FL-02"];
            foreach (var st in h.s.chargers.Values) st.forkliftId = null;
            foreach (var k in h.s.forklifts.Values) k.chargerId = null;
            // FL-02 stands in the first charger's bay without a booking (its driver went home after a job let the charger go)
            o.x = c.x;
            o.z = c.z;
            o.heading = c.heading;
            o.steps = new List<ForkliftStep>();
            o.parkedAt = null;
            f.steps = new List<ForkliftStep>();
            var ctx = h.Ctx();
            Assert.NotEqual(c.id, ForkliftSystem.FreeCharger(ctx, f));
            Assert.True(!ForkliftSystem.SendToCharger(ctx, f, c.id), "not sent into the occupied bay");
            Assert.Null(h.s.chargers[c.id].forkliftId);
            Assert.True(ForkliftSystem.FreeCharger(ctx, o) == c.id, "the one standing in it may charge there");
        }

        [Fact(DisplayName = "work for a truck at its door goes while its own door's lane has room to queue; other work for that lane waits for the stricter rule")]
        public void WorkForATruckAtItsDoorGoesWhileItsOwnDoorsLaneHasRoomToQueueOtherWorkForThatLaneWaitsForTheStricterRule()
        {
            // 1.10 held a docked truck's own loads back once two forklifts were in or heading for its door's lane on any errand
            // (picks into that door's staging lane for later orders, put-aways out of it): at a grown site's evening peak the
            // trucks stood at their doors, the next ones found no free door, and reputation fell from about 80 to under 40 in an
            // evening (sim:career seeds 1, 42, 555, 777; on 1.9.0 and with this rule all ended at 82-92)
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2206"];
            Assert.True(t.assignedDock == "D1", "the set-up: TRK-2206 loading at Dock 1");
            var load = h.s.tasks.Find(k => k.truckId == t.id && k.type == TaskType.load);
            load.status = TaskStatus.pending;
            load.forkliftId = null;
            foreach (var f in h.s.forklifts.Values)
            {
                f.taskId = null;
                f.steps = new List<ForkliftStep>();
                f.locks = new List<string>();
                f.waitingFor = null;
            }
            h.s.locks = new OrderedMap<string>();
            h.s.lockQueue = new OrderedMap<List<string>>();
            // a pallet in Dock 1's staging lane with no order: its put-away is ordinary work for that lane
            var stage = h.L().docks[0].stageSlots.Find(id => string.IsNullOrEmpty(h.s.slots[id].palletId) && string.IsNullOrEmpty(h.s.slots[id].reservedBy));
            var p = Factories.CreatePallet(h.s, "BX-M", new PalletInSlot(stage));
            h.s.slots[stage].palletId = p.id;
            var away = Factories.CreateTask(h.s, TaskType.putaway, new EndpointSlot(stage), new EndpointStorage(), new TaskOpts { palletId = p.id, priority = 42 });
            var ctx = h.Ctx();
            // two forklifts in or on their way to Dock 1's lane, nobody queueing there yet
            var claims = new Dictionary<string, int> { ["dock:D1"] = LANE_ADMIT };
            Assert.True(LaneHold(ctx, claims, load) == null, "the truck's own load goes");
            Assert.True(LaneHold(ctx, claims, away)?.zone == "dock:D1", "the put-away waits");
            // one forklift inside and another queueing at the mouth: the load waits too (as a player's own order would)
            var fl = h.s.forklifts.Values;
            var a = fl[0];
            var b = fl[1];
            h.s.locks["dock:D1"] = a.id;
            a.locks = new List<string> { "dock:D1" };
            h.s.lockQueue["dock:D1"] = new List<string> { b.id };
            b.waitingFor = "dock:D1";
            Assert.Matches(new Regex("^Dock 1's lane has a forklift in it and another queueing: the job starts when one is through$"), LaneHold(ctx, claims, load)?.why ?? "");
            // a pick going straight onto a docked truck from a full aisle still waits: only its own door's lane is eased
            // ({ ...load, type: 'pick', truckId: t.id, from: a rack slot in aisle 1 })
            var pick = Json.Parse<Task>(Json.Stringify(load));
            pick.type = TaskType.pick;
            pick.truckId = t.id;
            pick.from = new EndpointSlot(h.L().rackSlotIds.Find(id => h.L().nodes[h.L().slots[id].node].zone == "aisle:A1"));
            Assert.Equal("aisle:A1", LaneHold(ctx, new Dictionary<string, int> { ["aisle:A1"] = LANE_ADMIT }, pick)?.zone);
        }

        [Fact(DisplayName = "a truck sent away while its jobs wait for a lane takes them with it: no job, slot booking or hold is left behind")]
        public void ATruckSentAwayWhileItsJobsWaitForALaneTakesThemWithItNoJobSlotBookingOrHoldIsLeftBehind()
        {
            var h = Create();
            Quiet(h.s);
            var t = h.s.trucks["TRK-2206"];
            var load = h.s.tasks.Find(k => k.truckId == t.id && k.type == TaskType.load);
            load.status = TaskStatus.pending;
            load.forkliftId = null;
            foreach (var f in h.s.forklifts.Values)
            {
                f.taskId = null;
                f.steps = new List<ForkliftStep>();
                f.locks = new List<string>();
                f.waitingFor = null;
            }
            // Dock 1's lane: one forklift inside, another queueing at its mouth, so the load is held there
            var fl = h.s.forklifts.Values;
            var a = fl[0];
            var b = fl[1];
            h.s.locks = new OrderedMap<string> { ["dock:D1"] = a.id };
            a.locks = new List<string> { "dock:D1" };
            h.s.lockQueue = new OrderedMap<List<string>> { ["dock:D1"] = new List<string> { b.id } };
            b.waitingFor = "dock:D1";
            b.steps = new List<ForkliftStep> { Acquire("dock:D1", new Vec2(b.x, b.z)) };
            h.Run(0.25);
            Assert.True(h.s.tasks[load.id]?.heldBy == "dock:D1", "the set-up: the load is held for its lane");
            Assert.True(h.cmd.DepartTruck(t.id).ok, "sent away part-loaded");
            h.Run(0.5);
            Assert.True(!h.s.tasks.Values.Any(k => k.truckId == t.id), "none of its jobs is left in the list");
            Assert.True(!h.s.slots.Values.Any(st => !string.IsNullOrEmpty(st.reservedBy) && h.s.tasks[st.reservedBy] == null), "no slot booked for a job that is gone");
            Assert.Equal(new List<string>(), CheckInvariants(h.s));
        }

        [Fact(DisplayName = "equal jobs held for one aisle start oldest first and none waits forever")]
        public void EqualJobsHeldForOneAisleStartOldestFirstAndNoneWaitsForever()
        {
            var h = ThreeIdle();
            // six recounts for aisle 1, made a few seconds apart, with only two forklifts admitted at a time
            var jobs = new List<Task>();
            foreach (var t in Recounts(h, "aisle:A1", 6))
            {
                jobs.Add(t);
                t.createdAt = h.s.time;
                h.Run(2);
            }
            var started = new List<string>();
            bool done = h.Run(1800, () =>
            {
                foreach (var t in jobs) if (h.s.tasks[t.id]?.status == TaskStatus.active && !started.Contains(t.id)) started.Add(t.id);
                return jobs.All(t => h.s.tasks[t.id] == null);
            });
            Assert.True(done, "all six done");
            foreach (var t in jobs) if (!started.Contains(t.id)) started.Add(t.id); // one that started and finished between samples
            var order = jobs.Sorted((x, y) => x.createdAt - y.createdAt).Map(t => t.id);
            Assert.Equal(order, started);
            Assert.Equal(new List<string>(), CheckInvariants(h.s));
        }
    }
}
