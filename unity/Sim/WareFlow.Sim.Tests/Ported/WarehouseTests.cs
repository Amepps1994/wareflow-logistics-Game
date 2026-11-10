using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/warehouse.test.ts: the warehouse sizes, from a new career's small unit to a distribution centre.</summary>
    public class WarehouseTests
    {
        static SimHarness Unit(int seed = 20481) => Create(tutorial: false, seed: seed, start: "unit");

        static List<TruckKind> Kinds(params TruckKind[] k) => new List<TruckKind>(k);

        [Fact(DisplayName = "a new career starts in a small unit that only takes vans")]
        public void ANewCareerStartsInASmallUnitThatOnlyTakesVans()
        {
            var h = Unit();
            Group5Helpers.DeepEqual("{\"size\":1,\"expansions\":0,\"sorting\":true,\"hub\":true}", h.s.building);
            var L = h.L();
            Assert.True(ForkliftDocks(L).Count == 2, "two van doors for the orders");
            Assert.True(L.docks.Count == 3, "and the inbound door");
            Assert.Equal(3, L.rackFaces);
            Assert.Equal(2, h.s.forklifts.Count);
            Assert.True(h.s.staffing.roster.counts[ShiftId.day][FloorRole.checker] == 3, "a dock checker for each door");
            Assert.Equal(Kinds(TruckKind.van), Warehouse.SiteTrucks(h.s));
            foreach (var c in h.s.contracts.active.Values)
            {
                Assert.Equal(Kinds(TruckKind.van), c.terms.truckKinds);
                Assert.True(c.terms.pallets[1] <= 5, $"{c.client}: van loads");
            }
            foreach (var t in h.s.trucks.Values) Assert.True(t.kind == TruckKind.van, t.id);
            Assert.True(OwnedEdge(h.s) == HUB.building.x1, "a hub is laid out whole (the classic small unit left the east end empty)");
            // a couple of hours of the clients' own traffic: vans only
            h.Run(Format.SimSecondsFromGameMinutes(150));
            foreach (var t in h.s.trucks.Values) Assert.True(t.kind == TruckKind.van, t.id);
        }

        [Fact(DisplayName = "a small unit is offered small van contracts whatever the network level")]
        public void ASmallUnitIsOfferedSmallVanContractsWhateverTheNetworkLevel()
        {
            var h = Unit();
            h.s.progress.level = 4;
            var ctx = SimContext.Make(h.s, new List<SimEffect>(), TICK);
            for (int i = 0; i < 30; i++)
            {
                var o = ContractSystem.MakeOffer(ctx.s);
                if (o == null) continue;
                h.s.contracts.offers = new List<ContractOffer>();
                Assert.True(o.tier == 1, "small contracts at a small unit");
                Assert.True(o.terms.truckKinds.All(k => k == TruckKind.van), string.Join(",", o.terms.truckKinds));
                Assert.True(o.terms.pallets[1] <= 5);
            }
        }

        [Fact(DisplayName = "growing the unit needs the level, the reputation and the cash, then builds a dock and racks and lets lorries in")]
        public void GrowingTheUnitNeedsTheLevelTheReputationAndTheCashThenBuildsADockAndRacksAndLetsLorriesIn()
        {
            var h = Unit();
            Quiet(h.s);
            int Docks() => h.s.docks.Count;
            Assert.Equal("Opens at network level 2.", h.cmd.ExpandWarehouse().message);
            h.s.progress.level = 2;
            h.s.reputation = 60;
            Assert.Equal("Needs 65 reputation (you have 60).", h.cmd.ExpandWarehouse().message);
            h.s.reputation = 70;
            h.s.economy.cash = 1000;
            Assert.Matches(new Regex("Not enough cash"), h.cmd.ExpandWarehouse().message);
            h.s.economy.cash = 100000;
            var r = h.cmd.ExpandWarehouse();
            Assert.True(r.ok, r.message);
            Assert.Equal(100000 - Warehouse.SIZES[1].cost, h.s.economy.cash);
            Group5Helpers.DeepEqual("{\"size\":2,\"expansions\":1,\"sorting\":true,\"hub\":true}", h.s.building, "growing keeps the sort hall it was built with");
            Assert.True(Docks() == 5, "Dock 3 and a second inbound door are built");
            Assert.True(h.s.docks["N2"].conveyor == DockConveyor.@fitted, "the new inbound door comes with its conveyor");
            Assert.True(h.L().rackFaces == 5, "two more rack lines");
            Assert.Equal(Kinds(TruckKind.van, TruckKind.box), Warehouse.SiteTrucks(h.s));
            Assert.True(h.s.notifications.Any(n => n.title == "Southfield Distribution Center is now a warehouse"));
            Assert.True(Sites.UpgradeLimit(Upgrades.UPGRADE_BY_ID[UpgradeId.extraDock], h.s) == 1, "room for a fourth dock now");
            // offers grow with the building: medium contracts with lorries at level 2
            var tiers = new List<int>();
            for (int i = 0; i < 40; i++)
            {
                var o = ContractSystem.MakeOffer(h.s);
                if (o != null && !tiers.Contains(o.tier)) tiers.Add(o.tier);
                if (o != null) Assert.True(!o.terms.truckKinds.Contains(TruckKind.semi), "no artics at a warehouse");
            }
            Assert.True(tiers.Contains(2), $"medium offers ({string.Join(",", tiers)})");
            // and on to a distribution centre
            Assert.Equal("Opens at network level 3.", h.cmd.ExpandWarehouse().message);
            h.s.progress.level = 3;
            h.s.reputation = 80;
            Assert.True(h.cmd.ExpandWarehouse().ok);
            Group5Helpers.DeepEqual("{\"size\":3,\"expansions\":2,\"sorting\":true,\"hub\":true}", h.s.building);
            Assert.True(Docks() == 7, "four loading doors and three inbound doors");
            // the new doors load orders, like the rest of a site whose deliveries ride the conveyor
            Assert.Equal(DockMode.outbound, h.s.docks["D3"].mode);
            Assert.Equal(DockMode.outbound, h.s.docks["D4"].mode);
            Assert.Equal(6, h.L().rackFaces);
            Assert.Equal(Kinds(TruckKind.van, TruckKind.box, TruckKind.semi), Warehouse.SiteTrucks(h.s));
            Assert.True(OwnedEdge(h.s) == HUB.building.x1, "the whole building is the company’s");
            Assert.Equal("Already a distribution centre, the largest size.", h.cmd.ExpandWarehouse().message);
            // the yard still runs after the building has grown around it
            h.Run(60);
        }

        [Fact(DisplayName = "a forklift bought for the small unit is based at its two doors")]
        public void AForkliftBoughtForTheSmallUnitIsBasedAtItsTwoDoors()
        {
            var h = Unit();
            h.s.economy.cash = 100000;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.buyForklift).ok);
            // they used to be based at "Docks 1–3" and "Docks 4–6"
            foreach (var f in h.s.forklifts.Values) Assert.True(f.homeZone == "Docks 1–2", f.id);
        }

        [Fact(DisplayName = "docks and racks bought before growing carry over")]
        public void DocksAndRacksBoughtBeforeGrowingCarryOver()
        {
            var h = Unit();
            Quiet(h.s);
            h.s.economy.cash = 500000;
            Assert.True(!h.cmd.PurchaseUpgrade(UpgradeId.extraDock).ok, "no room for a third door in the unit");
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.expandedStorage).ok);
            Assert.Equal(4, h.L().rackFaces);
            h.s.progress.level = 3;
            h.s.reputation = 90;
            h.cmd.ExpandWarehouse();
            Assert.True(h.L().rackFaces == 6, "five for the warehouse and the one bought");
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.extraDock).ok);
            Assert.Equal(4, ForkliftDocks(h.L()).Count);
            h.cmd.ExpandWarehouse();
            Assert.True(ForkliftDocks(h.L()).Count == 5, "the distribution centre’s dock on top of the one bought");
            Assert.True(h.L().docks.Count(d => d.side == DockSide.north) == 3, "and its inbound doors");
            Assert.Equal(7, Sites.EffectiveFixtures(h.s).rackFaces);
        }

        [Fact(DisplayName = "a bigger building costs more to run")]
        public void ABiggerBuildingCostsMoreToRun()
        {
            double Play(int size)
            {
                var h = Unit();
                Quiet(h.s);
                h.s.building = new BuildingState { size = size, expansions = size - 1 };
                InitialState.SyncLayoutState(h.s);
                // (what it costs to run: not one-off fees such as an injury claim, which a near miss can bring in any building)
                double before = h.s.economy.costsTotal + h.s.economy.costAccumulator - h.s.economy.feesTotal;
                h.Run(Format.SimSecondsFromGameMinutes(60));
                return h.s.economy.costsTotal + h.s.economy.costAccumulator - h.s.economy.feesTotal - before;
            }
            double small = Play(1);
            double mid = Play(2);
            double big = Play(3);
            Assert.True(small < mid && mid < big, $"{Js.S(small)} < {Js.S(mid)} < {Js.S(big)}");
        }

        [Fact(DisplayName = "a site from before warehouse sizes keeps its building and every truck, and counts the growth goals as met")]
        public void ASiteFromBeforeWarehouseSizesKeepsItsBuildingAndEveryTruckAndCountsTheGrowthGoalsAsMet()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 9 });
            Assert.Null(st.building);
            var back = Group5Helpers.SaveAndLoad(st).state;
            Assert.Null(back.building);
            Assert.Equal(3, GetLayout(back).docks.Count);
            Assert.Equal(5, GetLayout(back).rackFaces);
            Assert.Equal(Kinds(TruckKind.van, TruckKind.box, TruckKind.semi), Warehouse.SiteTrucks(back));
            Assert.Equal("This site was built before warehouse sizes: it already takes every truck.", Warehouse.GrowBlocker(back, 4, 100));
            double cash = back.economy.cash;
            var n = new Network(new List<GameState> { back });
            foreach (var id in Goals.GROWTH_GOALS)
            {
                Assert.True(n.progress.goals.Contains(id), id);
                Assert.True(n.progress.goalsCarried.Contains(id), $"{id} is carried, not paid");
            }
            n.CheckGoals();
            Assert.Equal(cash, n.Active.state.economy.cash);
        }

        [Fact(DisplayName = "a grown building survives a save, and a broken size reads as a site from before sizes")]
        public void AGrownBuildingSurvivesASaveAndABrokenSizeReadsAsASiteFromBeforeSizes()
        {
            var h = Unit();
            h.s.progress.level = 2;
            h.s.reputation = 80;
            h.s.economy.cash = 100000;
            h.cmd.ExpandWarehouse();
            var back = Group5Helpers.SaveAndLoad(h.s).state;
            Group5Helpers.DeepEqual("{\"size\":2,\"expansions\":1,\"sorting\":true,\"hub\":true}", back.building);
            Assert.Equal(5, GetLayout(back).docks.Count);
            Assert.True(back.docks["N1"].side == DockSide.north, "a door keeps its wall");
            var file = Group5Helpers.SaveJson(h.s);
            file["state"]["building"] = new JObject { ["size"] = 7, ["expansions"] = "lots" };
            Assert.Null(SaveSystem.RestoreSave(file).state.building);
        }

        [Fact(DisplayName = "growing pays the growth goals in a new career")]
        public void GrowingPaysTheGrowthGoalsInANewCareer()
        {
            var n = new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 4, unit = true }) });
            n.CheckGoals();
            Assert.DoesNotContain("grow-warehouse", n.progress.goals);
            n.progress.level = 2;
            n.progress.xp = Levels.LEVELS[1].xp;
            var s = n.Active.state;
            s.reputation = 80;
            s.economy.cash = 100000;
            n.Spread(s);
            Assert.True(new GameCommands(n.Active).ExpandWarehouse().ok);
            double cash = s.economy.cash;
            n.CheckGoals();
            Assert.Contains("grow-warehouse", n.progress.goals);
            Assert.False(n.progress.goalsCarried?.Contains("grow-warehouse") ?? false);
            Assert.Equal(cash + 2500, s.economy.cash);
        }

        [Fact(DisplayName = "a client’s trucks are cut down to what the building takes")]
        public void AClientsTrucksAreCutDownToWhatTheBuildingTakes()
        {
            void Fit(TruckKind[] kinds, int[] pallets, TruckKind[] allowed, TruckKind[] wantKinds, int[] wantPallets)
            {
                var (k, p) = Warehouse.FitToSite(kinds, pallets, allowed);
                Assert.Equal(wantKinds, k);
                Assert.Equal(wantPallets, p);
            }
            var van = TruckKind.van;
            var box = TruckKind.box;
            var semi = TruckKind.semi;
            Fit(new[] { van, box, box }, new[] { 3, 7 }, new[] { van }, new[] { van }, new[] { 3, 5 });
            Fit(new[] { box, semi }, new[] { 6, 14 }, new[] { van }, new[] { van }, new[] { 5, 5 });
            Fit(new[] { box, semi, semi }, new[] { 6, 14 }, new[] { van, box }, new[] { box }, new[] { 6, 10 });
            Fit(new[] { van, box }, new[] { 4, 9 }, new[] { van, box, semi }, new[] { van, box }, new[] { 4, 9 });
        }
    }
}
