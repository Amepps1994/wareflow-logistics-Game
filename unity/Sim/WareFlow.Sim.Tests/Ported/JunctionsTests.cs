using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Systems.Junctions;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Tests.Ported.Invariants;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/junctions.test.ts: junction boxes where the side lanes meet the cross aisle, and passing a forklift standing in the lane.</summary>
    public class JunctionsTests
    {
        static readonly double EAST_LANE = INTERIOR.crossZ + FORKLIFT.laneOffset;
        static readonly double WEST_LANE = INTERIOR.crossZ - FORKLIFT.laneOffset;

        static List<Vec2> P(params double[] xz)
        {
            var o = new List<Vec2>();
            for (int i = 0; i < xz.Length; i += 2) o.Add(new Vec2(xz[i], xz[i + 1]));
            return o;
        }

        [Fact(DisplayName = "every lane mouth lies in a junction box, and lanes whose mouths touch share one")]
        public void EveryLaneMouthLiesInAJunctionBoxAndLanesWhoseMouthsTouchShareOne()
        {
            var cases = new[]
            {
                new Dictionary<UpgradeId, int>(),
                new Dictionary<UpgradeId, int> { [UpgradeId.extraDock] = 2, [UpgradeId.expandedStorage] = 3, [UpgradeId.coldRoom] = 1, [UpgradeId.fastCharger] = 1 },
            };
            foreach (var upgrades in cases)
            {
                var L = GetLayout(new SizedSite("southfield", upgrades, null));
                var boxes = JunctionBoxes(L);
                foreach (var m in NavGraph.Mouths(L))
                {
                    var b = boxes.Find(x => x.x0 <= m.x - FORKLIFT.mouthHalf + 1e-6 && x.x1 >= m.x + FORKLIFT.mouthHalf - 1e-6);
                    Assert.True(b != null, $"{m.zone} at x={Js.S(m.x)} has a box");
                }
                // Dock 2 and aisle A2 meet the cross aisle at the same spot
                var a2 = NavGraph.Mouths(L).Find(m => m.zone == "aisle:A2");
                var d2 = NavGraph.Mouths(L).Find(m => m.zone == "dock:D2");
                Assert.Same(boxes.Find(b => b.x0 <= a2.x && b.x1 >= a2.x), boxes.Find(b => b.x0 <= d2.x && b.x1 >= d2.x));
                for (int i = 1; i < boxes.Count; i++) Assert.True(boxes[i].x0 > boxes[i - 1].x1, "boxes do not overlap");
            }
        }

        [Fact(DisplayName = "driving straight along one lane takes that lane; turning into a side lane takes the whole junction")]
        public void DrivingStraightAlongOneLaneTakesThatLaneTurningIntoASideLaneTakesTheWholeJunction()
        {
            var L = GetLayout(new SizedSite("southfield", new Dictionary<UpgradeId, int>(), null));
            var box = JunctionBoxes(L).Find(b => b.x0 < -30.4 && b.x1 > -30.4); // A2 and D2
            var straight = Passages(L, P(-36, EAST_LANE, -24, EAST_LANE), 20);
            var p = straight.Find(q => q.box == box);
            Assert.True(p != null, "the eastbound lane crosses the junction");
            Assert.Equal(CELL_SOUTH, p.cells);
            Assert.Equal(1, p.dir);
            var west = Passages(L, P(-24, WEST_LANE, -36, WEST_LANE), 20).Find(q => q.box == box);
            Assert.Equal(CELL_NORTH, west.cells);
            Assert.Equal(-1, west.dir);
            // out of aisle A2 (north of the cross aisle) and away east
            var turn = Passages(L, P(-30.4, -28, -30.4, EAST_LANE, -24, EAST_LANE), 20).Find(q => q.box == box);
            Assert.Equal(CELL_BOTH, turn.cells);
            Assert.Equal(0, turn.dir);
        }

        [Fact(DisplayName = "forklifts going the same way share a junction; opposite ways and turns take turns")]
        public void ForkliftsGoingTheSameWayShareAJunctionOppositeWaysAndTurnsTakeTurns()
        {
            var h = Create();
            var L = h.L();
            var box = JunctionBoxes(L).Find(b => b.x0 < -30.4 && b.x1 > -30.4);
            var f = h.s.forklifts["FL-01"];
            var o = h.s.forklifts["FL-02"];
            o.x = -30.4;
            o.z = EAST_LANE;
            o.heading = 0;
            o.speed = 2;
            o.junctions = new List<JunctionHold> { new JunctionHold { box = box.id, cells = CELL_SOUTH, dir = 1, entered = true, at = 0 } };
            f.x = -40;
            f.z = EAST_LANE;
            f.heading = 0;
            f.speed = 2;
            var path = P(-40, EAST_LANE, -20, EAST_LANE);
            List<Passage> Want(int cells, int dir) => new List<Passage> { new Passage { box = box, cells = cells, dir = dir, dIn = 7, dOut = 10 } };
            Assert.True(BoxBlocker(h.s, f, Want(CELL_SOUTH, 1), path) == null, "following along the same lane");
            Assert.True(BoxBlocker(h.s, f, Want(CELL_NORTH, -1), path) == null, "the other lane is free");
            Assert.True(BoxBlocker(h.s, f, Want(CELL_BOTH, 0), path) == o.id, "a turn waits");
            o.junctions = new List<JunctionHold> { new JunctionHold { box = box.id, cells = CELL_BOTH, dir = 0, entered = true, at = 0 } };
            Assert.True(BoxBlocker(h.s, f, Want(CELL_SOUTH, 1), path) == o.id, "a turning forklift has the whole junction");
        }

        /// <summary>Both forklifts idle on the open floor, nothing else going on, no autopilot.</summary>
        static SimHarness IdleFleet()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(240, () => h.s.forklifts.Values.All(f => f.taskId == null && f.steps.Count == 0) && h.s.trucks["TRK-2206"] == null);
            foreach (var k in h.s.tasks.Values) h.s.tasks.Remove(k.id);
            foreach (var p in h.s.pallets.Values) p.taskId = null;
            h.cmd.SetAutopilot(false);
            return h;
        }

        static void Drive(Forklift f, List<Vec2> path)
        {
            f.steps = new List<ForkliftStep> { new StepDrive { path = path } };
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.parkedAt = null;
            f.parked = 0;
            f.x = path[0].x;
            f.z = path[0].z;
            f.speed = 0;
        }

        [Fact(DisplayName = "a forklift stops short of a junction another holds, and goes once it is handed on")]
        public void AForkliftStopsShortOfAJunctionAnotherHoldsAndGoesOnceItIsHandedOn()
        {
            var h = IdleFleet();
            var L = h.L();
            var box = JunctionBoxes(L).Find(b => b.x0 < -30.4 && b.x1 > -30.4);
            var holder = h.s.forklifts["FL-02"];
            var f = h.s.forklifts["FL-01"];
            // FL-02 stands broken down in the middle of the junction with the right of way through it
            holder.x = -30.4;
            holder.z = INTERIOR.crossZ;
            holder.heading = Math.PI / 2;
            holder.speed = 0;
            holder.steps = new List<ForkliftStep>();
            holder.brokenUntil = h.s.time + 1000;
            holder.parkedAt = null;
            holder.parked = 0;
            holder.junctions = new List<JunctionHold> { new JunctionHold { box = box.id, cells = CELL_BOTH, dir = 0, entered = true, at = h.s.time } };
            f.heading = 0;
            Drive(f, P(-42, EAST_LANE, -20, EAST_LANE));
            h.Run(6);
            Assert.True(f.speed < 0.05, "it has stopped");
            // (by the reach of its body as the junctions model it: empty forks are shorter than a loaded pair)
            Assert.True(f.x + BodyReach(f).front < box.x0 + 0.05, $"its forks stay out of the junction (x={Js.Fixed(f.x, 2)})");
            Assert.Equal(holder.id, f.blockedBy);
            Assert.False(BodyInBox(f, box));
            // the breakdown is repaired and the forklift drives off into the aisle: the junction is handed on
            holder.brokenUntil = 0;
            Drive(holder, P(-30.4, INTERIOR.crossZ, -30.4, -34));
            Assert.True(h.Run(12, () => f.x > -24), $"FL-01 got through (x={Js.Fixed(f.x, 1)})");
            Assert.True(f.ghostUntil == 0, "without driving through anyone");
        }

        [Fact(DisplayName = "held up behind a forklift standing in its lane, a forklift pulls out, passes and pulls back in")]
        public void HeldUpBehindAForkliftStandingInItsLaneAForkliftPullsOutPassesAndPullsBackIn()
        {
            var h = IdleFleet();
            var stuck = h.s.forklifts["FL-02"];
            var f = h.s.forklifts["FL-01"];
            // a broken-down forklift in the eastbound lane on the open stretch east of the docks
            stuck.x = -10;
            stuck.z = EAST_LANE;
            stuck.heading = 0;
            stuck.speed = 0;
            stuck.steps = new List<ForkliftStep>();
            stuck.brokenUntil = h.s.time + 1000;
            stuck.parkedAt = null;
            stuck.parked = 0;
            f.heading = 0;
            Drive(f, P(-19, EAST_LANE, -1, EAST_LANE));
            int touched = 0;
            bool outInOtherLane = false;
            Assert.True(h.Run(20, () =>
            {
                if (FootprintsOverlap(f, stuck)) touched++;
                if (f.z < INTERIOR.crossZ - 0.3) outInOtherLane = true;
                return f.x > -6;
            }), $"FL-01 got past (x={Js.Fixed(f.x, 1)})");
            Assert.True(outInOtherLane, "it used the other lane");
            Assert.True(f.ghostUntil == 0, "without driving through");
            Assert.True(touched == 0, "without touching the other forklift");
            Assert.True(h.Run(10, () => f.steps.Count == 0), "and finished its drive");
            Assert.True(Math.Abs(f.z - EAST_LANE) < 0.2, "back in its own lane");
        }
    }
}
