using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Xunit;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/carPark.test.ts: the staff car park, its bays, the road outside, and saves from before it.</summary>
    public class CarParkTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Sim time of a clock time on day 1 (a new game starts at 08:00).</summary>
        static double At(double h, double m = 0) => (h - 8) * HOUR + m * SIM_SECONDS_PER_GAME_MINUTE;

        static List<StaffMember> OnSite(GameState s) => StaffSystem.Members(s).Filter(m => m.status != StaffStatus.offsite);

        [Fact(DisplayName = "the car park has ten bays to start with and grows with its upgrade as the building does")]
        public void TheCarParkHasTenBaysToStartWith()
        {
            Assert.Equal(10, CarPark.CarParkCapacity(0));
            Assert.Equal(10 + CarPark.CAR_PARK_LEVELS[0].bays, CarPark.CarParkCapacity(1));
            Assert.Equal(10 + CarPark.CAR_PARK_LEVELS[0].bays + CarPark.CAR_PARK_LEVELS[1].bays, CarPark.CarParkCapacity(2));
            var ids = CarPark.CarParkBays(2).Map(b => b.id);
            var order = new List<int>();
            for (int i = 0; i < ids.Count; i++) order.Add(i);
            DeepEqual(ids, order, "bays are numbered in order");
            // every bay's front is on an aisle a walker can reach from the footpath
            var g = Walkways.WalkGraphOf(Create().L());
            foreach (var node in new[] { "car", "aisleB", "aisleC", "aisleN", "roadPark", "gateIn" }) Ok(g.nodes.ContainsKey(node), $"{node} is on the walkways");
            var h = Create(start: "unit");
            var def = Upgrades.UPGRADE_BY_ID[UpgradeId.carPark];
            Assert.True(Sites.UpgradeLimit(def, h.s) == 1, "a small unit can add the second row");
            h.s.economy.cash = 100000;
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.carPark).ok);
            Assert.False(h.cmd.PurchaseUpgrade(UpgradeId.carPark).ok, "the north car park needs a warehouse");
            h.s.building = new BuildingState { size = 2, expansions = 1 };
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.carPark).ok);
            Assert.Equal(2, h.s.upgrades.Get(UpgradeId.carPark));
        }

        [Fact(DisplayName = "everyone on site has a car in a bay, cars go home with their drivers, and a full car park puts the overflow on the road")]
        public void EveryoneOnSiteHasACarInABay()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            foreach (var m in OnSite(s)) Ok(m.bay != null && m.bay >= 0, $"{m.id} parked in a bay");
            Assert.Equal(OnSite(s).Count, StaffSystem.BaysInUse(s));
            Assert.Equal(0, StaffSystem.ParkedOnRoad(s));
            var bays = new HashSet<int?>(OnSite(s).Map(m => m.bay));
            Assert.True(bays.Count == OnSite(s).Count, "one bay each");
            // the shift change: the evening crew is called at 13:48, so two crews' cars are here at once, more than ten bays
            h.Run(At(13, 40) - s.time);
            Ok(h.Run(20 * SIM_SECONDS_PER_GAME_MINUTE, () => StaffSystem.ParkedOnRoad(s) > 0), "with both crews here someone parks on the road");
            var road = OnSite(s).FindFirst(m => (m.bay ?? 0) < 0);
            Ok(road != null);
            Ok(s.carPark.overflowToday > 0);
            DeepEqual(StaffSystem.CarSpot(s, road), CarPark.RoadSpotAt(-1 - road.bay.Value).front);
            Ok(road.x > 30 && road.z > 45, $"they started from the pavement outside the gate ({Js.Fixed(road.x, 1)}, {Js.Fixed(road.z, 1)})");
            Ok(Views.Bottlenecks(s).Any(b => b.id == "carpark"), "Needs attention says the car park is full");
            var v = StaffViews.View(s);
            Ok(v.carPark.onRoad > 0 && v.issues.Any(i => i.key == "carpark"));
            Assert.Equal(10, v.carPark.bays);
            // the day crew goes home and takes its cars: bays free up and the counts fall back
            h.Run(At(15) - s.time);
            Ok(OnSite(s).All(m => m.shift == ShiftId.evening), "the day crew has gone");
            foreach (var m in StaffSystem.Members(s)) if (m.status == StaffStatus.offsite) Assert.True(m.bay == null, $"{m.id} took the car home");
            Assert.Equal(OnSite(s).Count, StaffSystem.BaysInUse(s) + StaffSystem.ParkedOnRoad(s));
            Ok(StaffSystem.BaysInUse(s) <= 10);
        }

        [Fact(DisplayName = "a car parked on the road takes a free spot along the kerb, not one a car still stands in")]
        public void ACarParkedOnTheRoadTakesAFreeSpotAlongTheKerb()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            // 13:52: every bay is taken and two of the evening crew have parked on the road
            h.Run(At(13, 52) - s.time);
            var road = OnSite(s).Filter(m => (m.bay ?? 0) < 0);
            var spotsNow = road.Map(m => m.bay.Value);
            spotsNow.StableSort((a, b) => string.CompareOrdinal(Js.S(a), Js.S(b))); // [...].sort(): as strings
            DeepEqual(spotsNow, new[] { -1, -2 });
            // the first car on the road leaves, then someone else arrives: they park in the spot it left
            var first = road.FindFirst(m => m.bay == -1);
            first.status = StaffStatus.offsite;
            first.bay = null;
            var late = StaffSystem.Members(s).FindFirst(m => m.status == StaffStatus.offsite && m != first);
            late.status = StaffStatus.idle;
            StaffSystem.AssignBays(s);
            Assert.True(late.bay == -1, "the spot the first car left");
            var spots = OnSite(s).Filter(m => (m.bay ?? 0) < 0).Map(m => m.bay);
            Assert.True(new HashSet<int?>(spots).Count == spots.Count, $"one car to a spot ({string.Join(", ", spots)})");
            Assert.Equal(2, StaffSystem.ParkedOnRoad(s));
        }

        [Fact(DisplayName = "more bays mean nobody on the road at the shift change")]
        public void MoreBaysMeanNobodyOnTheRoadAtTheShiftChange()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.carPark] = 2;
            // 13:52: the evening crew (called at 13:48) has parked and the day crew is still at work
            h.Run(At(13, 52) - s.time);
            Ok(StaffSystem.BaysInUse(s) > 10, $"{StaffSystem.BaysInUse(s)} bays in use with two crews here");
            h.Run(At(14, 10) - s.time);
            Assert.Equal(0, StaffSystem.ParkedOnRoad(s));
            Assert.Equal(0, s.carPark.overflowToday);
        }

        [Fact(DisplayName = "a car stays in its bay when the car park grows, and a save from 1.5.0 keeps row C where it was")]
        public void ACarStaysInItsBayWhenTheCarParkGrows()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            // 13:52: two crews' cars fill rows A and C
            h.Run(At(13, 52) - s.time);
            var parked = OnSite(s).Filter(m => (m.bay ?? -1) >= 0);
            Ok(parked.Any(m => CarPark.BayAt(0, m.bay.Value)?.row == BayRow.C), "someone parked in row C");
            var spots = new Dictionary<string, Vec2>();
            foreach (var m in parked) spots[m.id] = StaffSystem.CarSpot(s, m);
            // 1.5.0 numbered row C's bays straight after row A's (6–9) until the second row came: a save from then loads as it was
            var file = SaveFileJson(s);
            foreach (var m in Records(file["state"]["staff"])) if (m["bay"] != null && m["bay"].Type != JTokenType.Null && (double)m["bay"] >= 12) m["bay"] = (long)m["bay"] - 6;
            var res = SaveSystem.RestoreSave(file);
            foreach (var m in parked) DeepEqual(StaffSystem.CarSpot(res.state, res.state.staff[m.id]), spots[m.id], $"{m.id}'s car loads where it was");
            // the second row is built: nobody's car moves (row C's used to jump across into the new row)
            s.economy.cash = 1e6;
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.carPark).ok);
            foreach (var m in parked) DeepEqual(StaffSystem.CarSpot(s, m), spots[m.id], $"{m.id}'s car stays in its bay");
            h.Run(At(14, 30) - s.time);
            var bays = OnSite(s).Filter(m => (m.bay ?? -1) >= 0).Map(m => m.bay);
            Assert.True(new HashSet<int?>(bays).Count == bays.Count, "one car to a bay");
        }

        [Fact(DisplayName = "a save from before the car park loads with the people on site parked and the day clean")]
        public void ASaveFromBeforeTheCarParkLoads()
        {
            var h = Create();
            h.Run(20);
            var file = SaveFileJson(h.s);
            file["version"] = 7;
            ((JObject)file["state"]).Remove("carPark");
            foreach (var m in Records(file["state"]["staff"])) m.Remove("bay");
            var res = SaveSystem.RestoreSave(file);
            Ok(res != null);
            DeepEqual(res.state.carPark, new CarParkState { overflowToday = 0 });
            foreach (var m in OnSite(res.state)) Ok(m.bay != null, $"{m.id} has a car");
            foreach (var m in StaffSystem.Members(res.state)) if (m.status == StaffStatus.offsite) Assert.Null(m.bay);
        }
    }
}
