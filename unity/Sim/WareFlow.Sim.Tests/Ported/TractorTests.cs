using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Systems.YardSystem;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/tractor.test.ts: the yard tractor YT-1, which helps trucks reverse onto the docks.</summary>
    public class TractorTests
    {
        static void BuyTractor(SimHarness h)
        {
            h.s.progress.level = Math.Max(h.s.progress.level, 2);
            h.s.economy.cash += 20000;
            var r = h.cmd.PurchaseUpgrade(UpgradeId.yardTractor);
            Assert.True(r.ok, r.message);
        }

        /// <summary>`dockGaps(id)` as the original's two-item list, west then east.</summary>
        static List<string> Gaps(string dockId)
        {
            var (west, east) = DockGaps(dockId);
            return new List<string> { west, east };
        }

        /// <summary>Seconds the first truck to reverse onto a dock spends reversing (status 'docking').</summary>
        static (string id, string dock, double secs) FirstReverse(SimHarness h)
        {
            string id = "";
            string dock = "";
            double start = 0;
            h.Run(120, () =>
            {
                var t = id != "" ? h.s.trucks[id] : h.s.trucks.Find(x => x.status == TruckStatus.docking);
                if (t == null) return false;
                if (id == "")
                {
                    id = t.id;
                    dock = t.assignedDock;
                    start = h.s.time;
                }
                return t.status != TruckStatus.docking;
            });
            Assert.True(id != "", "a truck reversed onto a dock");
            return (id, dock, h.s.time - start);
        }

        [Fact(DisplayName = "buying the yard tractor parks YT-1 in its bay")]
        public void BuyingTheYardTractorParksYt1InItsBay()
        {
            var h = Create();
            Assert.Null(h.s.yard.tractor);
            BuyTractor(h);
            var y = h.s.yard.tractor;
            Assert.NotNull(y);
            Assert.Equal("YT-1", y.id);
            Assert.Equal("bay", y.at);
            Assert.True(y.pts[0].x > 2, "the bay is east of the building");
            Assert.True(InYard(y.pts[0]) && InYard(y.pts[1]));
        }

        [Fact(DisplayName = "YT-1 only helps from the gap beside the door")]
        public void Yt1OnlyHelpsFromTheGapBesideTheDoor()
        {
            var h = Create();
            BuyTractor(h);
            var s = h.s;
            Assert.True(!TractorAssisting(s, "D1"), "not from its bay");
            PlaceTractor(s, "G1");
            Assert.True(TractorAssisting(s, "D1") && TractorAssisting(s, "D2"), "G1 lies between Docks 1 and 2");
            Assert.False(TractorAssisting(s, "D3"));
            Assert.Equal(new List<string> { "G2", "G3" }, Gaps("D3"));
            s.yard.tractor.plan = new List<TractorPlanStep> { new TractorDriveTo { to = "G3" } };
            Assert.True(!TractorAssisting(s, "D2"), "not while it is about to drive off");
        }

        [Fact(DisplayName = "a truck reverses onto the dock at least 35% faster with YT-1 beside the door")]
        public void ATruckReversesOntoTheDockAtLeast35PercentFasterWithYt1BesideTheDoor()
        {
            var b = FirstReverse(Create());
            var h = Create();
            BuyTractor(h);
            // the first truck heads for Dock 2 from staging (approaching from the east): wait on the west side
            PlaceTractor(h.s, Gaps(b.dock)[0]);
            var helped = FirstReverse(h);
            Assert.True(helped.id == b.id, "the same truck docks first");
            Assert.True(helped.secs <= b.secs * 0.65, $"reverse took {Js.Fixed(helped.secs, 1)}s with YT-1, {Js.Fixed(b.secs, 1)}s without");
            var y = h.s.yard.tractor;
            Assert.Equal(1, y.helpedToday);
            Assert.True(y.savedToday > 2, $"saved {Js.Fixed(y.savedToday, 1)}s");
        }

        [Fact(DisplayName = "without the upgrade there is no tractor and docking is unchanged")]
        public void WithoutTheUpgradeThereIsNoTractorAndDockingIsUnchanged()
        {
            var a = Create();
            var b = Create();
            a.Run(240);
            b.Run(240);
            Assert.Null(a.s.yard.tractor);
            Assert.Equal(Fingerprint(b.s), Fingerprint(a.s));
        }

        [Fact(DisplayName = "in a busy yard YT-1 never touches a truck, never holds one up for long and keeps to the yard")]
        public void InABusyYardYt1NeverTouchesATruckNeverHoldsOneUpForLongAndKeepsToTheYard()
        {
            var st = Group5Helpers.OpenSite("regional", 20481, 200000, 4);
            st.upgrades[UpgradeId.yardTractor] = 1;
            // a yard busier than any opening day: every client sends 80% more trucks
            foreach (var c in st.contracts.active.Values)
            {
                var terms = c.terms.Copy();
                terms.inPerDay = c.terms.inPerDay * 1.8;
                terms.outPerDay = c.terms.outPerDay * 1.8;
                c.terms = terms;
            }
            var sim = new Simulation(st);
            GameState S() => sim.state;
            double worst = 0;
            double longest = 0;
            int ghosts = 0;
            int outside = 0;
            for (int i = 0; i < 1200 * 30; i++)
            {
                sim.Tick();
                if (i % 60 == 0) sim.DrainEffects();
                foreach (var ev in S().events) if (!ev.resolved) ev.expiresAt = S().time; // defaults, straight away
                var yt = S().yard.tractor;
                if (S().time < yt.ghostUntil) ghosts++;
                if (!InYard(yt.pts[0]) || !InYard(yt.pts[1])) outside++;
                var body = TractorBox(yt);
                foreach (var t in S().trucks.Values)
                {
                    if (!t.spawned || t.pts.Count < 2) continue;
                    if (t.blockedBy == TRACTOR.id) longest = Math.Max(longest, t.blockedFor);
                    if (t.ghostOf == TRACTOR.id && S().time < t.ghostUntil) ghosts++;
                    foreach (var bx in TruckBoxes(t)) worst = Math.Max(worst, -MathUtil.BoxGap(body, bx));
                }
            }
            var y = S().yard.tractor;
            Assert.True(worst <= 0.02, $"bodies overlapped by {Js.Fixed(worst, 2)} m");
            Assert.True(ghosts == 0, "nobody had to pass through anybody");
            Assert.True(longest < TRUCK.ghostAfter, $"a truck waited {Js.Fixed(longest, 1)}s for YT-1");
            Assert.Equal(0, outside);
            Assert.True(y.helpedToday >= 8, $"helped {y.helpedToday} trucks");
        }

        [Fact(DisplayName = "YT-1 goes back to its bay when the yard is quiet")]
        public void Yt1GoesBackToItsBayWhenTheYardIsQuiet()
        {
            var h = Create();
            BuyTractor(h);
            Quiet(h.s);
            foreach (var t in h.s.trucks.Values)
            {
                foreach (var pid in t.cargo) h.s.pallets.Remove(pid);
                h.s.trucks.Remove(t.id);
            }
            foreach (var d in h.s.docks.Values)
            {
                d.truckId = null;
                d.queue = new List<string>();
                d.status = DockStatus.available;
            }
            h.s.stalls = h.s.stalls.Map(_ => (string)null);
            PlaceTractor(h.s, "G2");
            var y = h.s.yard.tractor;
            y.quietSince = h.s.time;
            h.Run(TRACTOR.quietBeforeBay - 2);
            Assert.True(y.at == "G2", "it waits by the docks for a while first");
            Assert.True(h.Run(90, () => y.at == "bay"), "it parked in its bay");
            h.Run(1);
            Assert.Equal(TractorStatus.parked, y.status);
        }

        [Fact(DisplayName = "player orders: send YT-1 to a dock, then back to its bay")]
        public void PlayerOrdersSendYt1ToADockThenBackToItsBay()
        {
            var h = Create();
            BuyTractor(h);
            Quiet(h.s);
            // (no truck docks meanwhile: since 2.10 the outbound truck in staging docks at Dock 3, where its order is staged,
            // and YT-1 sent there helps it, which ends the player's order as a job does)
            h.cmd.SetAutopilot(false);
            Assert.True(h.cmd.SendTractor("D3").ok);
            var y = h.s.yard.tractor;
            Assert.True(h.Run(90, () => !string.IsNullOrEmpty(y.at) && Gaps("D3").Contains(y.at)), $"it reached Dock 3 (at {y.at})");
            Assert.True(y.manual);
            Assert.False(h.cmd.SendTractor("D9").ok);
            Assert.True(h.cmd.ReturnTractorToBay().ok);
            Assert.True(h.Run(90, () => y.at == "bay"), "it parked in its bay");
        }

        [Fact(DisplayName = "a save keeps YT-1 mid-drive and the game carries on identically")]
        public void ASaveKeepsYt1MidDriveAndTheGameCarriesOnIdentically()
        {
            var h = Create();
            BuyTractor(h);
            h.cmd.SendTractor("D3");
            h.Run(4);
            Assert.True(h.s.yard.tractor.leg != null, "it is on the move");
            var back = Group5Helpers.SaveAndLoad(h.s);
            var copy = new Simulation(back.state);
            for (int i = 0; i < 300; i++)
            {
                h.sim.Tick();
                copy.Tick();
            }
            h.sim.DrainEffects();
            copy.DrainEffects();
            Assert.Equal(Stringify(h.s.yard), Stringify(copy.state.yard));
            Assert.Equal(Stringify(h.s.trucks), Stringify(copy.state.trucks));
        }

        [Fact(DisplayName = "an older save with the upgrade bought gets YT-1 in its bay")]
        public void AnOlderSaveWithTheUpgradeBoughtGetsYt1InItsBay()
        {
            var h = Create();
            var file = Group5Helpers.SaveJson(h.s);
            ((JObject)file["state"]).Remove("yard");
            Assert.Null(SaveSystem.RestoreSave(file.DeepClone()).state.yard.tractor);
            file["state"]["upgrades"]["yardTractor"] = 1;
            var y = SaveSystem.RestoreSave(file).state.yard.tractor;
            Assert.NotNull(y);
            Assert.Equal("bay", y.at);
        }
    }
}
