using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using WareFlow.Sim.Tests.Ported;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Fixes9
{
    /// <summary>
    /// A truck blocked for a while may drive through the vehicle in its way (the deadlock breaker), for a few seconds. Before
    /// 2.9, a delivery leaving along the lane in front of the staging bays and a collection pulling out of the first bay for
    /// door 1 met, passed into each other, and then found a second collection, pulling out of the next bay for door 2, across
    /// the way of both. Each time one of them passed through it, its ghost ran out with the two still inside each other, and
    /// the other was in its way again: the three stood so for good, the doors they held reserved and the yard filling up
    /// behind them (a starter-site career in the peaks suite ran out of cash so). Now a truck pays no heed to a vehicle it
    /// already stands well inside.
    /// </summary>
    public class DockLaneJamTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A collection waiting in staging bay `stall` for `dock` (kept off the autopilot: the test sends it).</summary>
        static Truck Waiting(SimHarness h, int stall, Dock dock)
        {
            var s = h.s;
            var sh = s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "BX-M", pallets = 2, etaMinutes = 600 })];
            var t = s.trucks[sh.truckId];
            t.spawned = true;
            t.pts = TruckRoutes.StallChain(Helpers.SpecOf(t), stall);
            t.prevPts = new List<Vec2>(t.pts);
            t.motion = null;
            t.speed = 0;
            t.stall = stall;
            s.stalls[stall] = t.id;
            t.goal = new TruckGoalStall(stall);
            t.checkedIn = true;
            t.gateInAt = s.time;
            t.hold = true;
            t.assignedDock = dock.id;
            TruckSystem.SetTruckStatus(t, TruckStatus.queued, s.time);
            return t;
        }

        /// <summary>A delivery unloaded at the north door `dock`, setting off for the exit.</summary>
        static Truck Leaving(SimHarness h, Dock dock)
        {
            var s = h.s;
            var sh = s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { sku = "BX-M", pallets = 2, etaMinutes = 600 })];
            var t = s.trucks[sh.truckId];
            t.spawned = true;
            t.pts = TruckRoutes.DockedChain(Helpers.SpecOf(t), Site.DockX(dock.id), Site.DockDir(dock.id));
            t.prevPts = new List<Vec2>(t.pts);
            t.motion = null;
            t.speed = 0;
            t.checkedIn = true;
            t.gateInAt = s.time;
            t.assignedDock = dock.id;
            t.goal = new TruckGoalDock(dock.id);
            dock.truckId = t.id;
            dock.status = DockStatus.occupied;
            foreach (var pid in t.cargo) s.pallets.Remove(pid);
            t.cargo.Clear();
            sh.palletIds.Clear();
            sh.status = ShipmentStatus.delivered;
            TruckSystem.SetTruckStatus(t, TruckStatus.unloading, s.time);
            Assert.True(TruckSystem.SendToExit(h.Ctx(), t));
            return t;
        }

        /// <summary>
        /// Put a moving truck where it would be along its route at the first point `at` accepts (its lead there, the rest of
        /// it trailing back along the route), standing still.
        /// </summary>
        static void Place(Truck t, Func<Vec2, bool> at)
        {
            var m = t.motion;
            var spec = Helpers.SpecOf(t);
            double total = m.cum[m.cum.Count - 1];
            double s = 0;
            while (s < total && !at(MathUtil.SampleAt(m.path, m.cum, s).p)) s += 0.05;
            Assert.True(s < total, $"{t.id}'s route reaches the place");
            m.s = s;
            double back = 0;
            for (int i = 0; i < t.pts.Count; i++)
            {
                if (i > 0) back += spec.links[i - 1];
                t.pts[i] = MathUtil.SampleAt(m.path, m.cum, Math.Max(0, s - back)).p;
            }
            t.prevPts = new List<Vec2>(t.pts);
            t.speed = 0;
        }

        static bool AtDoor(Truck t) => t.status == TruckStatus.docking || t.status == TruckStatus.loading || t.status == TruckStatus.waiting;

        [Fact(DisplayName = "three trucks caught in the lane by the staging bays (two passed into each other, a third across the way of both) all get where they are going")]
        public void ThreeTrucksInTheLane()
        {
            var s = ChallengeSystem.Create(Challenges.ALL.First(c => c.id == "flagship"), 99);
            var h = new SimHarness(new Simulation(s));
            Quiet(s);
            s.settings.autopilot = false;
            foreach (var t in s.trucks.Values.Where(t => !t.spawned)) t.spawnAt = s.time + 1e6;
            Assert.DoesNotContain(s.trucks.Values, t => t.spawned);
            var outbound = s.docks.Values.Where(d => d.mode == DockMode.outbound).OrderBy(d => Site.DockX(d.id)).ToList();
            var north = s.docks.Values.Where(d => Site.DockDir(d.id) < 0).OrderBy(d => Site.DockX(d.id)).ToList();
            var first = Waiting(h, 0, outbound[0]);
            var second = Waiting(h, 1, outbound[1]);
            var away = Leaving(h, north[north.Count - 1]);
            Assert.True(TruckSystem.DispatchToDock(h.Ctx(), first));
            Assert.True(TruckSystem.DispatchToDock(h.Ctx(), second));
            // as three stood in a starter-site career that ran out of cash so: the delivery leaving along the lane and the
            // collection from the first bay inside each other, the collection from the second bay with its nose in the lane
            double laneZ = Site.LANES.dock.east;
            bool OnLane(Vec2 p) => Math.Abs(p.z - laneZ) < 0.4;
            Place(away, p => OnLane(p) && p.x >= Site.STALL_XS[1] - 1.3);
            Place(first, p => OnLane(p) && p.x >= Site.STALL_XS[1] - 1.7);
            Place(second, p => p.z <= laneZ + 3.2);
            Assert.True(h.Run(15 * MIN, () => AtDoor(first) && AtDoor(second) && away.pts[0].x > Site.DockX(outbound[1].id)),
                $"all three got on ({first.status} {first.note} by {first.blockedBy}; {second.status} {second.note} by {second.blockedBy}; {away.status} by {away.blockedBy})");
            Assert.Empty(Invariants.CheckInvariants(s));
        }
    }
}