using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Tests.Ported.Group2Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/following.test.ts: following and breaking down on the cross aisle: a forklift keeps room between its body and
    /// the one in front (the gap used to be measured centre to centre and was shorter than two bodies, so a loaded
    /// follower ran inside the one ahead), and one that breaks down in a lane mouth limps out of it before it stops.
    /// </summary>
    public class FollowingTests
    {
        static readonly double EAST_LANE = INTERIOR.crossZ + FORKLIFT.laneOffset;

        /// <summary>Both forklifts idle on the open floor, nothing else going on, no autopilot.</summary>
        static SimHarness IdleFleet()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(240, () => h.s.forklifts.Values.All(f => string.IsNullOrEmpty(f.taskId) && f.steps.Count == 0) && h.s.trucks["TRK-2206"] == null);
            foreach (var k in h.s.tasks.Values) h.s.tasks.Remove(k.id);
            foreach (var p in h.s.pallets.Values) p.taskId = null;
            h.cmd.SetAutopilot(false);
            return h;
        }

        static void Drive(Forklift f, params Vec2[] path)
        {
            f.steps = new List<ForkliftStep> { new StepDrive { path = path.ToList() } };
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.parkedAt = null;
            f.parked = 0;
            f.x = path[0].x;
            f.z = path[0].z;
            f.heading = JsMath.Atan2(path[1].z - path[0].z, path[1].x - path[0].x);
            f.speed = 0;
        }

        /// <summary>Room between f's front and o's body along the eastbound lane (m).</summary>
        static double RoomAhead(Forklift f, Forklift o) => o.x - f.x - Junctions.BodyReach(f).front - Junctions.BodyBack(o, 1, 0);

        static Vec2? PullOverSpot(SiteLayout L, Forklift f) => EventSystem.PullOverSpot(L, f.x, f.z, f.heading);

        [Fact(DisplayName = "a loaded forklift catching up a slow one in its lane follows with room between the bodies, never inside it")]
        public void ALoadedForkliftCatchingUpASlowOneInItsLaneFollowsWithRoomBetweenTheBodies()
        {
            var h = IdleFleet();
            var lead = h.s.forklifts["FL-02"];
            var f = h.s.forklifts["FL-01"];
            // the one in front limps along on a flat battery (a little over half speed), the one behind carries a pallet
            Drive(lead, new Vec2(-20, EAST_LANE), new Vec2(2, EAST_LANE));
            lead.battery = FORKLIFT.criticalBattery - 1;
            Drive(f, new Vec2(-30, EAST_LANE), new Vec2(8, EAST_LANE));
            f.carried = h.s.pallets.Keys[0];
            double least = double.PositiveInfinity;
            int touched = 0;
            // while the one in front is on that drive (once it ends, it goes off to park)
            h.Run(30, () =>
            {
                if (Invariants.FootprintsOverlap(f, lead)) touched++;
                least = Math.Min(least, RoomAhead(f, lead));
                return lead.x > 1.5;
            });
            Assert.True(touched == 0, "never inside the one in front");
            Assert.True(least > 0.1, $"kept room between the bodies (least {Js.Fixed(least, 2)} m)");
            Assert.True(least < 1.2, $"it caught up and followed close behind (least {Js.Fixed(least, 2)} m)");
            Assert.True(f.ghostUntil == 0, "without driving through");
            f.carried = null;
        }

        [Fact(DisplayName = "a forklift that breaks down in a lane mouth on the cross aisle limps to the next clear spot and stops there")]
        public void AForkliftThatBreaksDownInALaneMouthLimpsToTheNextClearSpotAndStopsThere()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var mouth = NavGraph.Mouths(L).Find(m => m.zone == "dock:D3");
            Drive(f, new Vec2(mouth.x - 4, EAST_LANE), new Vec2(mouth.x + 12, EAST_LANE));
            Assert.True(h.Run(10, () => f.x > mouth.x - 0.5), "driving through the mouth");
            var spot = PullOverSpot(L, f);
            Assert.True(spot != null, "its body is in the mouth");
            EventSystem.BreakDown(h.Ctx(), f, 90);
            Assert.Equal(true, f.pullOver);
            Assert.True(h.Run(12, () => f.pullOver != true), "the limp is over");
            Assert.True(f.status == ForkliftStatus.broken, "still broken down");
            Assert.True(Math.Abs(f.x - spot.Value.x) < 0.1 && Math.Abs(f.z - EAST_LANE) < 0.1, $"where it was meant to stop ({Js.Fixed(f.x, 2)} vs {Js.Fixed(spot.Value.x, 2)})");
            Assert.True(PullOverSpot(L, f) == null, "clear of every mouth");
            double ax = f.x, az = f.z;
            h.Run(20);
            Assert.True(JsMath.Hypot(f.x - ax, f.z - az) < 1e-6, "and stays there");
            Assert.True(h.Run(90, () => f.status != ForkliftStatus.broken), "back in service when the fault clears");
            Assert.Equal(false, f.pullOver);
        }

        [Fact(DisplayName = "a forklift that breaks down clear of the mouths, or across the aisle mid-turn, stops where it is")]
        public void AForkliftThatBreaksDownClearOfTheMouthsOrAcrossTheAisleMidTurnStopsWhereItIs()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            // on the open stretch east of the docks
            f.x = -2;
            f.z = EAST_LANE;
            f.heading = 0;
            f.speed = 2;
            Assert.Null(PullOverSpot(L, f));
            // turning out of a lane, across both lanes of the aisle
            var mouth = NavGraph.Mouths(L).Find(m => m.zone == "dock:D2");
            f.x = mouth.x;
            f.z = INTERIOR.crossZ;
            f.heading = Math.PI / 2;
            Assert.True(PullOverSpot(L, f) == null, "not lined up with the aisle");
            EventSystem.BreakDown(h.Ctx(), f, 90);
            Assert.True(f.pullOver != true && f.steps.Count == 0);
            double ax = f.x, az = f.z;
            h.Run(5);
            Assert.True(JsMath.Hypot(f.x - ax, f.z - az) < 1e-6);
        }

        [Fact(DisplayName = "a save made while a broken-down forklift limps out of a mouth loads and runs on exactly as the original")]
        public void ASaveMadeWhileABrokenDownForkliftLimpsOutOfAMouthLoadsAndRunsOnExactlyAsTheOriginal()
        {
            var h = IdleFleet();
            var L = h.L();
            var f = h.s.forklifts["FL-01"];
            var mouth = NavGraph.Mouths(L).Find(m => m.zone == "dock:D3");
            Drive(f, new Vec2(mouth.x - 4, EAST_LANE), new Vec2(mouth.x + 12, EAST_LANE));
            Assert.True(h.Run(10, () => f.x > mouth.x - 0.5));
            EventSystem.BreakDown(h.Ctx(), f, 90);
            h.Run(0.5);
            Assert.True(f.pullOver == true && f.steps.Count > 0, "mid-limp");
            var loaded = SaveSystem.RestoreSave(SaveFile(h.s));
            Assert.NotNull(loaded);
            var copy = new Simulation(loaded.state);
            for (int i = 0; i < 30 * 15; i++)
            {
                h.sim.Tick();
                copy.Tick();
            }
            var a = h.s.forklifts["FL-01"];
            var b = copy.state.forklifts["FL-01"];
            Assert.Equal(new object[] { a.x, a.z, a.heading, a.pullOver, a.status }, new object[] { b.x, b.z, b.heading, b.pullOver, b.status });
        }
    }
}
