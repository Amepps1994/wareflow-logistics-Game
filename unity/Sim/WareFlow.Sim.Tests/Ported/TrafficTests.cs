using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Tests.Ported.Group2Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/traffic.test.ts: forklift traffic under load: the invariants the fleet must keep however busy the cross aisle
    /// gets. scripts/traffic.ts measures the same things over many seeds and sites.
    /// </summary>
    [Collection(Group2StaticHooks.Name)]
    public class TrafficTests
    {
        /// <summary>Four forklifts working one small site, where the cross aisle gets busy.</summary>
        static SimHarness BusyFleet(int seed = 9)
        {
            var h = Create(seed: seed);
            h.s.economy.cash += 50000;
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            return h;
        }

        [Fact(DisplayName = "a busy fleet keeps every lane lock, pallet, task and charger consistent")]
        public void ABusyFleetKeepsEveryLaneLockPalletTaskAndChargerConsistent()
        {
            var h = BusyFleet();
            var bad = new List<string>();
            h.Run(1200, () =>
            {
                if (h.s.tick % 30 == 0) foreach (var v in Invariants.CheckInvariants(h.s)) if (bad.Count < 10) bad.Add($"{Js.Fixed(h.s.time, 0)}s {v}");
                AutoResolve(h);
                return false;
            });
            Assert.Empty(bad);
        }

        [Fact(DisplayName = "forklifts wait for a lane outside the junctions, never standing in one")]
        public void ForkliftsWaitForALaneOutsideTheJunctionsNeverStandingInOne()
        {
            var h = BusyFleet();
            var L = h.L();
            var inBox = new List<string>();
            int waits = 0;
            h.Run(1200, () =>
            {
                foreach (var f in h.s.forklifts.Values)
                {
                    var st = f.stepIndex < f.steps.Count ? f.steps[f.stepIndex] : null;
                    if (string.IsNullOrEmpty(f.waitingFor) || !(st is StepAcquire acq) || acq.hold == true || Math.Abs(f.z - INTERIOR.crossZ) > 1.3) continue;
                    waits++;
                    if (f.speed < 0.05 && f.blockedFor > 1.5 && Junctions.InAnyBox(L, f) && inBox.Count < 5) inBox.Add($"{f.id} waits for {f.waitingFor} at ({Js.Fixed(f.x, 1)}, {Js.Fixed(f.z, 1)}) heading {Js.Fixed(f.heading, 2)}");
                }
                AutoResolve(h);
                return false;
            });
            Assert.True(waits > 0, "some forklift had to queue");
            Assert.Empty(inBox);
        }

        [Fact(DisplayName = "forklifts never end up standing inside one another")]
        public void ForkliftsNeverEndUpStandingInsideOneAnother()
        {
            var h = BusyFleet();
            var stacked = new List<string>();
            var since = new Dictionary<string, double>();
            h.Run(1800, () =>
            {
                var all = h.s.forklifts.Values;
                for (int a = 0; a < all.Count; a++)
                {
                    for (int b = a + 1; b < all.Count; b++)
                    {
                        var fa = all[a];
                        var fb = all[b];
                        string key = $"{fa.id}+{fb.id}";
                        // two bodies at rest on the same spot for more than a moment (one pulling up behind another
                        // on its spot picks another spot within a second; a jam broken by driving through is over in two)
                        bool onTop = fa.speed < 0.05 && fb.speed < 0.05 && h.s.time >= fa.ghostUntil && h.s.time >= fb.ghostUntil && JsMath.Hypot(fa.x - fb.x, fa.z - fb.z) < 1.0;
                        if (!onTop) since.Remove(key);
                        else
                        {
                            if (!since.ContainsKey(key)) since[key] = h.s.time;
                            if (h.s.time - since[key] > 2 && stacked.Count < 5 && !stacked.Any(x => x.Contains(key))) stacked.Add($"{Js.Fixed(h.s.time, 0)}s {key} at ({Js.Fixed(fa.x, 1)}, {Js.Fixed(fa.z, 1)})");
                        }
                    }
                }
                AutoResolve(h);
                return false;
            });
            Assert.Empty(stacked);
        }

        [Fact(DisplayName = "jams are broken by driving through another forklift only rarely, and only in a ring of forklifts")]
        public void JamsAreBrokenByDrivingThroughAnotherForkliftOnlyRarely()
        {
            var h = BusyFleet();
            var ghosts = new List<string>();
            ForkliftSystem.trafficTraceGhost = (f, o, why) => ghosts.Add($"{Js.Fixed(h.s.time, 0)}s {f.id} through {o.id}: {why.Split(" [")[0]}");
            try
            {
                h.Run(1800, () =>
                {
                    AutoResolve(h);
                    return false;
                });
            }
            finally
            {
                ForkliftSystem.trafficTraceGhost = null;
            }
            // 15 for this seed with junction right-of-way and overtaking (about 100 before forklifts queued clear of lane mouths)
            Assert.True(ghosts.Count <= 20, $"{ghosts.Count} forklifts drove through another:\n{string.Join("\n", ghosts)}");
            foreach (var g in ghosts) Assert.True(Regex.IsMatch(g, "deadlock|stuck"), g);
        }

        [Fact(DisplayName = "a newly bought forklift never appears inside another one")]
        public void ANewlyBoughtForkliftNeverAppearsInsideAnotherOne()
        {
            var h = Create();
            Quiet(h.s);
            h.s.economy.cash += 1e6;
            for (int i = 0; i < 6; i++) Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            var all = h.s.forklifts.Values;
            Assert.Equal(8, all.Count);
            for (int a = 0; a < all.Count; a++)
                for (int b = a + 1; b < all.Count; b++)
                    Assert.True(!Invariants.FootprintsOverlap(all[a], all[b]), $"{all[a].id} and {all[b].id} overlap");
            foreach (var f in all.Skip(2)) Assert.True(!string.IsNullOrEmpty(f.parkedAt) || !string.IsNullOrEmpty(f.chargerId) || Math.Abs(f.z - INTERIOR.crossZ) < 1.3, $"{f.id} is parked, plugged in or on the cross aisle");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "an idle forklift pulls all the way into its parking bay")]
        public void AnIdleForkliftPullsAllTheWayIntoItsParkingBay()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(400, () => h.s.forklifts.Values.All(f => string.IsNullOrEmpty(f.taskId) && f.steps.Count == 0 && !string.IsNullOrEmpty(f.parkedAt)));
            var L = h.L();
            foreach (var f in h.s.forklifts.Values)
            {
                var spot = L.parkSpots.Find(p => "P:" + Js.S(p.x) == f.parkedAt);
                Assert.True(spot != null, $"{f.id} is parked ({f.parkedAt})");
                Assert.True(Math.Abs(f.z - spot.z) < 0.15 && Math.Abs(f.x - spot.x) < 0.15, $"{f.id} is in its bay: ({Js.Fixed(f.x, 2)}, {Js.Fixed(f.z, 2)}) vs ({Js.S(spot.x)}, {Js.S(spot.z)})");
            }
        }

        [Fact(DisplayName = "a save in the thick of traffic restores and the game carries on identically")]
        public void ASaveInTheThickOfTrafficRestoresAndTheGameCarriesOnIdentically()
        {
            var h = BusyFleet();
            h.Run(150, () =>
            {
                AutoResolve(h);
                return false;
            });
            Assert.True(h.s.forklifts.Values.Any(f => (f.junctions?.Count ?? 0) > 0 || f.junctionWait != null), "some forklift holds or waits for a junction");
            var file = SaveFile(h.s);
            var back = SaveSystem.RestoreSave(file);
            var copy = new Simulation(back.state);
            for (int i = 0; i < 600; i++)
            {
                h.sim.Tick();
                copy.Tick();
            }
            h.sim.DrainEffects();
            copy.DrainEffects();
            Assert.Equal(Stringify(h.s.forklifts), Stringify(copy.state.forklifts));
            Assert.Equal(Stringify(h.s.locks), Stringify(copy.state.locks));
            Assert.Equal(Stringify(h.s.tasks), Stringify(copy.state.tasks));
        }
    }
}
