using System;
using System.Collections.Generic;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Tests.Ported.Harness;
using static WareFlow.Sim.Tests.Ported.Invariants;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/standby.test.ts: spare forklifts with nowhere to park (forkliftSystem's standBySteps). With every parking
    /// bay and charger taken, a forklift that comes to rest on another one on the cross aisle stands by at the nearest
    /// legal spot instead; one alone stays where it is; a bay is never claimed by two.
    /// </summary>
    public class StandbyTests
    {
        sealed class Crowd
        {
            public Simulation sim;
            public GameState s;
            public SiteLayout L;
            public Forklift a;
            public Forklift b;
            public double X;
        }

        static void Still(Forklift f, double x, double z, double heading)
        {
            f.x = x;
            f.z = z;
            f.prevX = x;
            f.prevZ = z;
            f.heading = heading;
            f.prevHeading = heading;
            f.speed = 0;
            f.steps = new List<ForkliftStep>();
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.taskId = null;
            f.locks = new List<string>();
            f.waitingFor = null;
            f.battery = 95;
            f.manual = false;
            f.holdX = null;
        }

        /// <summary>Regional with ten forklifts, quiet, every bay and charger taken by a forklift standing in it, and two left over.</summary>
        static Crowd CrowdedRegional()
        {
            var sim = new Simulation(Group5Helpers.OpenSite("regional", 1000, 400000, 4));
            var cmd = new GameCommands(sim);
            for (int k = 0; k < 6; k++) Assert.True(cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            var s = sim.state;
            // the day shift's operators aboard, then no new work: the jobs in hand finish and the forklifts stand idle
            Quiet(s);
            for (int i = 0; i < JsMath.Round(1800 / TICK); i++)
            {
                sim.Tick();
                if (i % 60 == 0) sim.DrainEffects();
                if (s.time > 60 && s.tasks.Count == 0 && s.forklifts.Values.All(f => string.IsNullOrEmpty(f.carried) && f.locks.Count == 0 && f.steps.Count == 0)) break;
            }
            Assert.True(s.tasks.Count == 0, "the set-up: the work in hand is done");
            var L = GetLayout(s);
            // the two left over have drivers (one without would stay where it is, as a parked forklift does)
            var fl = s.forklifts.Values.Sorted((x, y) =>
            {
                double d = (StaffSystem.Crewed(s, x) ? 1 : 0) - (StaffSystem.Crewed(s, y) ? 1 : 0);
                return d != 0 ? d : (string.CompareOrdinal(x.id, y.id) < 0 ? -1 : 1);
            });
            Assert.True(StaffSystem.Crewed(s, fl[fl.Count - 1]) && StaffSystem.Crewed(s, fl[fl.Count - 2]), "the set-up: two crewed forklifts");
            int k2 = 0;
            foreach (var p in L.parkSpots)
            {
                var f = fl[k2++];
                Still(f, p.x, p.z, -Math.PI / 2);
                f.parked = Math.Abs(p.z - INTERIOR.crossZ);
                f.parkedAt = $"P:{Js.S(p.x)}";
                f.chargerId = null;
            }
            foreach (var c in L.chargers)
            {
                var f = fl[k2++];
                Still(f, c.x, c.z, c.heading);
                f.parked = 0;
                f.parkedAt = null;
                f.chargerId = c.id;
                s.chargers[c.id].forkliftId = f.id;
            }
            var a = fl[fl.Count - 2];
            var b = fl[fl.Count - 1];
            Assert.True(k2 == fl.Count - 2, "the set-up: ten forklifts, eight places");
            // both came to rest at the first spot clear of the mouths going east, the dead end of the aisle (as in the traffic
            // check): past the cold room's door at the hub's longer aisle, by the east wall of the classic building
            double z = INTERIOR.crossZ + FORKLIFT.laneOffset;
            double X = L.hub ? 30.0 : -2.6;
            Still(a, X, z, 0);
            Still(b, X - 0.05, z, 0);
            foreach (var f in new[] { a, b })
            {
                f.parked = 0;
                f.parkedAt = null;
                f.chargerId = null;
                f.idleSince = s.time;
            }
            return new Crowd { sim = sim, s = s, L = L, a = a, b = b, X = X };
        }

        [Fact(DisplayName = "a forklift standing on another, with no bay or charger free, stands by at a legal spot of its own")]
        public void AForkliftStandingOnAnotherWithNoBayOrChargerFreeStandsByAtALegalSpotOfItsOwn()
        {
            var c = CrowdedRegional();
            var (sim, s, L, a, b, X) = (c.sim, c.s, c.L, c.a, c.b, c.X);
            Assert.True(FootprintsOverlap(a, b), "the set-up: the two stand inside each other");
            var steps = ForkliftSystem.StandBySteps(SimContext.Make(s, sim.effects, TICK), a, s.forklifts.Values);
            Assert.True(steps != null && steps.Count > 0, "it has somewhere to go");
            // and in play: a few seconds later they stand apart, at places a forklift may wait, and nothing else moved
            for (int i = 0; i < JsMath.Round(20 / TICK); i++) sim.Tick();
            Assert.True(!FootprintsOverlap(a, b), "no longer inside each other");
            var moved = new[] { a, b }.FindFirst(f => Math.Abs(f.x - X) > 0.5);
            Assert.True(moved != null && TaskSystem.CanHoldHere(L, moved), "the one that moved waits square to the aisle, clear of the lane mouths");
            Assert.True(moved.steps.Count == 0 || moved.taskId == null, "it moved to stand by, not on a job");
            foreach (var f in s.forklifts.Values)
                foreach (var o in s.forklifts.Values)
                    if (f != o) Assert.True(!FootprintsOverlap(f, o) || (f != a && f != b && o != a && o != b), $"{f.id} and {o.id} apart");
            Assert.Equal(new List<string>(), CheckInvariants(s));
            // a bay is booked by one forklift at most
            var booked = s.forklifts.Values.Map(f => f.parkedAt).Filter(p => !string.IsNullOrEmpty(p));
            Assert.Equal(booked.Count, new HashSet<string>(booked).Count);
        }

        [Fact(DisplayName = "a forklift alone where its job left it stays there; a reload does not move it")]
        public void AForkliftAloneWhereItsJobLeftItStaysThereAReloadDoesNotMoveIt()
        {
            var c = CrowdedRegional();
            var (sim, s, a, b, X) = (c.sim, c.s, c.a, c.b, c.X);
            // the other one is away on the far side of the building
            b.x = -33.8;
            b.prevX = -33.8;
            Assert.Null(ForkliftSystem.StandBySteps(SimContext.Make(s, sim.effects, TICK), a, s.forklifts.Values));
            for (int i = 0; i < JsMath.Round(5 / TICK); i++) sim.Tick();
            Assert.True(Math.Abs(a.x - X) < 0.05 && a.steps.Count == 0, "it stays put");
            var loaded = Group5Helpers.SaveAndLoad(s);
            Assert.NotNull(loaded);
            var again = loaded.state.forklifts[a.id];
            Assert.Equal(a.x, again.x);
            Assert.Equal(a.z, again.z);
        }

        [Fact(DisplayName = "a forklift left idle inside a lane, holding it, with no bay or charger free, drives out and lets the lane go")]
        public void AForkliftLeftIdleInsideALaneHoldingItWithNoBayOrChargerFreeDrivesOutAndLetsTheLaneGo()
        {
            var c = CrowdedRegional();
            var (sim, s, L, a, b) = (c.sim, c.s, c.L, c.a, c.b);
            b.x = -33.8;
            b.prevX = -33.8;
            // its job was handed back while it stood in aisle 3 (as a forklift waiting there for a shut lane does)
            var node = L.nodes.Values.Filter(n => n.zone == "aisle:A3").Sorted((p, q) => p.z - q.z)[0];
            a.x = node.x;
            a.z = node.z;
            a.prevX = node.x;
            a.prevZ = node.z;
            a.heading = -Math.PI / 2;
            a.prevHeading = -Math.PI / 2;
            a.locks = new List<string> { "aisle:A3" };
            s.locks["aisle:A3"] = a.id;
            var steps = ForkliftSystem.StandBySteps(SimContext.Make(s, sim.effects, TICK), a, s.forklifts.Values);
            Assert.True(steps != null && steps.Count > 0, "it has somewhere to go");
            for (int i = 0; i < JsMath.Round(40 / TICK); i++) sim.Tick();
            Assert.True(!s.locks.ContainsKey("aisle:A3"), "the aisle is free again");
            Assert.Equal(new List<string>(), a.locks);
            Assert.True(TaskSystem.CanHoldHere(L, a), "it stands by on the cross aisle, clear of the lane mouths");
            Assert.Equal(new List<string>(), CheckInvariants(s));
        }
    }
}
