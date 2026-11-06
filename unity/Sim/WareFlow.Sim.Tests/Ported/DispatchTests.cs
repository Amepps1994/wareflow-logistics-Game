using System;
using System.Collections.Generic;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/dispatch.test.ts: forklift dispatch. Spare forklifts spread over the dock doors instead of queueing at one
    /// lane, and a truck standing at its door is never starved.
    /// </summary>
    public class DispatchTests
    {
        static int Get(Dictionary<string, int> d, string k) => k != null && d.TryGetValue(k, out var v) ? v : 0;

        [Fact(DisplayName = "work at a door ranks lower from the second forklift serving it")]
        public void WorkAtADoorRanksLowerFromTheSecondForkliftServingIt()
        {
            Num(TaskSystem.LanePenalty(0), 0);
            Num(TaskSystem.LanePenalty(1), 0);
            Ok(TaskSystem.LanePenalty(2) > 0);
            Num(TaskSystem.LanePenalty(3), TaskSystem.LanePenalty(2) * 2);
        }

        bool AllCrewed(SimHarness h) => h.s.forklifts.Values.All(f => !string.IsNullOrEmpty(f.driverId) && h.s.staff[f.driverId]?.status == StaffStatus.working);

        [Fact(DisplayName = "with two trucks unloading, no door gets a third forklift while the other has work")]
        public void WithTwoTrucksUnloadingNoDoorGetsAThirdForkliftWhileTheOtherHasWork()
        {
            var h = Create(tutorial: true, seed: 11);
            Quiet(h.s);
            h.cmd.SkipTutorial();
            h.s.economy.cash += 60000;
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            // operators walk in and board the new forklifts
            Ok(h.Run(400, () => AllCrewed(h)), "all four forklifts crewed");
            var second = h.cmd.Debug.SpawnTruck(TruckDirection.inbound);
            Ok(second.ok);
            var a = h.s.trucks["TRK-2481"];
            var b = h.s.trucks.Find(t => t.direction == TruckDirection.inbound && t.id != a.id);
            // the yard autopilot (on once the tutorial is skipped) gives them doors
            Ok(h.Run(400, () => a.status == TruckStatus.unloading && b.status == TruckStatus.unloading), "both trucks unloading");
            string da = a.assignedDock;
            string db = b.assignedDock;
            NotEq(da, db);
            // every dispatch decision: a job that starts at a door already served by two forklifts
            // must not leave queued work at the other door (served by fewer than two) behind
            int crowded = 0;
            int both = 0;
            var prevActive = new HashSet<string>();
            var prevPending = new Dictionary<string, int>();
            h.Run(150, () =>
            {
                AutoResolve(h);
                var active = new Dictionary<string, int>();
                var pending = new Dictionary<string, int>();
                var nowActive = new HashSet<string>();
                foreach (var k in h.s.tasks.Values)
                {
                    string lane = TaskSystem.LaneOf(h.s, k);
                    if (string.IsNullOrEmpty(lane)) continue;
                    if (k.status == TaskStatus.active)
                    {
                        active[lane] = Get(active, lane) + 1;
                        nowActive.Add(k.id);
                    }
                    if (k.status == TaskStatus.pending && k.type == TaskType.unload) pending[lane] = Get(pending, lane) + 1;
                }
                foreach (var id in nowActive)
                {
                    if (prevActive.Contains(id)) continue;
                    string lane = TaskSystem.LaneOf(h.s, h.s.tasks[id]);
                    string other = lane == da ? db : da;
                    if (Get(active, lane) >= 3 && Get(prevPending, other) > 0 && Get(active, other) < 2) crowded++;
                }
                if (Get(active, da) > 0 && Get(active, db) > 0) both++;
                prevActive = nowActive;
                prevPending = pending;
                return false;
            });
            Eq(crowded, 0, "a third forklift queued at one door while the other door waited");
            Ok(both > 0, "both doors were worked at the same time");
        }

        [Theory(DisplayName = "a door with N forklifts on its work takes no more (the forklifts-per-door setting), however much is waiting there")]
        [InlineData(2)]
        [InlineData(1)]
        public void ADoorWithItsForkliftsOnItsWorkTakesNoMoreHoweverMuchIsWaitingThere(int per)
        {
            var h = Create(tutorial: true, seed: 11);
            Quiet(h.s);
            h.cmd.SkipTutorial();
            h.s.economy.cash += 60000;
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            Ok(h.cmd.SetForkliftsPerDoor(per).ok);
            Ok(h.Run(400, () => AllCrewed(h)), "all four forklifts crewed");
            var a = h.s.trucks["TRK-2481"];
            Ok(h.Run(400, () => a.status == TruckStatus.unloading), "the delivery is at a door");
            // its eight pallets are the only work: four forklifts used to be sent for them and three stood on the cross aisle
            // by the door, where there is no room to wait, until they drove through each other
            int most = 0;
            h.Run(400, () =>
            {
                AutoResolve(h);
                int n = 0;
                foreach (var k in h.s.tasks.Values) if (k.status == TaskStatus.active && TaskSystem.LaneOf(h.s, k) == a.assignedDock) n++;
                most = Math.Max(most, n);
                return a.cargo.Count == 0;
            });
            Eq(most, per, $"at most {per} on the door's work at once (saw {most})");
            Eq(a.cargo.Count, 0, "the truck was still unloaded");
        }

        [Fact(DisplayName = "a docked truck’s jobs gain priority the longer it waits at the door")]
        public void ADockedTrucksJobsGainPriorityTheLongerItWaitsAtTheDoor()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            h.Run(60, () => h.s.trucks["TRK-2481"]?.checkedIn == true);
            h.cmd.AssignDock("TRK-2481", "D2");
            h.Run(200, () => h.s.trucks["TRK-2481"]?.status == TruckStatus.unloading);
            var t = h.s.trucks["TRK-2481"];
            var task = h.s.tasks.Find(k => k.truckId == t.id && k.status == TaskStatus.pending);
            Ok(task != null, "an unload job is queued");
            t.dockedAt = h.s.time;
            double fresh = TaskSystem.EffectivePriority(h.Ctx(), task);
            t.dockedAt = h.s.time - 10 * SIM_SECONDS_PER_GAME_MINUTE;
            double tenMin = TaskSystem.EffectivePriority(h.Ctx(), task);
            t.dockedAt = h.s.time - 600 * SIM_SECONDS_PER_GAME_MINUTE;
            double longWait = TaskSystem.EffectivePriority(h.Ctx(), task);
            Ok(Math.Abs(tenMin - fresh - 10 * TaskSystem.DOCKED_AGING_PER_MINUTE) < 1e-9);
            Num(longWait - fresh, TaskSystem.DOCKED_AGING_MAX);
        }
    }
}
