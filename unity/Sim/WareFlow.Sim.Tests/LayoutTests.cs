using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The C# layout is the TypeScript one, number for number: six buildings (the hub at each size, the classic building,
    /// a site from before sizes), their lane graphs, slots, walkways, conveyors, slot costs, paths and walks, and every
    /// truck route for each kind of truck. Fixtures/layout-ts.json comes from hub-sweep/.cache/unity-port/layout-dump.ts.
    /// </summary>
    public class LayoutTests
    {
        static JToken F => Fixture.Load("layout-ts.json");

        static Dictionary<UpgradeId, int> U(params (UpgradeId, int)[] u)
        {
            var d = new Dictionary<UpgradeId, int>();
            foreach (var (k, v) in u) d[k] = v;
            return d;
        }

        public static IEnumerable<object[]> Sites() => new[]
        {
            new object[] { "unit-hub" }, new object[] { "wh-hub" }, new object[] { "dc-hub" },
            new object[] { "classic-dc" }, new object[] { "legacy" }, new object[] { "classic-unit" },
        };

        static (SizedSite key, List<string> conveyorDocks) Case(string name)
        {
            switch (name)
            {
                case "unit-hub": return (new SizedSite("southfield", U(), new BuildingState { size = 1, sorting = true, hub = true }), new List<string> { "N1" });
                case "wh-hub":
                    return (new SizedSite("southfield", U((UpgradeId.extraDock, 1), (UpgradeId.inboundDock, 1), (UpgradeId.expandedStorage, 1), (UpgradeId.coldRoom, 1)),
                        new BuildingState { size = 2, expansions = 1, sorting = true, hub = true }), new List<string> { "N1", "N2", "N3" });
                case "dc-hub": return (new SizedSite("regional", U((UpgradeId.fastCharger, 1)), new BuildingState { size = 3, sorting = true, hub = true }), new List<string> { "N1", "N2", "N3", "N4" });
                case "classic-dc": return (new SizedSite("regional", U(), new BuildingState { size = 3, sorting = true }), new List<string> { "D2", "D4" });
                case "legacy": return (new SizedSite("eastport", U((UpgradeId.sortingArea, 1), (UpgradeId.extraDock, 1)), null), new List<string> { "D2" });
                default: return (new SizedSite("southfield", U(), new BuildingState { size = 1 }), new List<string>());
            }
        }

        [Theory]
        [MemberData(nameof(Sites))]
        public void SiteLayoutMatches(string name)
        {
            var e = F[name];
            var (key, _) = Case(name);
            var L = Site.GetLayout(key);
            Assert.Equal((string)e["signature"], L.signature);
            Assert.Equal((bool)e["hub"], L.hub);
            Fixture.Same(e["building"], L.building, $"{name}.building");
            Fixture.Same(e["site"], L.site, $"{name}.site");
            Fixture.Same(e["docks"], L.docks, $"{name}.docks");
            Assert.Equal(Fixture.Keys(e["slots"]), L.slots.Keys);
            Fixture.Same(e["slots"], L.slots, $"{name}.slots");
            Fixture.Same(e["rackSlotIds"], L.rackSlotIds, $"{name}.rackSlotIds");
            Fixture.Same(e["sortSlotIds"], L.sortSlotIds, $"{name}.sortSlotIds");
            Fixture.Same(e["sortStands"], L.sortStands, $"{name}.sortStands");
            Fixture.Same(e["repackSlotIds"], L.repackSlotIds, $"{name}.repackSlotIds");
            Fixture.Same(e["holdSlotIds"], L.holdSlotIds, $"{name}.holdSlotIds");
            Assert.Equal(Fixture.Keys(e["nodes"]), L.nodes.Keys);
            Fixture.Same(e["nodes"], L.nodes, $"{name}.nodes");
            Fixture.Same(e["adj"], L.adj, $"{name}.adj");
            Fixture.Same(e["chargers"], L.chargers, $"{name}.chargers");
            Fixture.Same(e["parkSpots"], L.parkSpots, $"{name}.parkSpots");
            Assert.Equal((int)e["rackFaces"], L.rackFaces);
            Assert.Equal((bool)e["coldRoom"], L.coldRoom);
            Assert.Equal((bool)e["sortingArea"], L.sortingArea);
            Fixture.Same(e["cold"], L.cold, $"{name}.cold");
            JToken sort = L.sort == null ? null : new JObject
            {
                ["laneZ"] = L.sort.laneZ,
                ["slotZ"] = new JObject { ["north"] = L.sort.slotZNorth, ["south"] = L.sort.slotZSouth },
                ["lanes"] = Fixture.ToJson(L.sort.lanes),
            };
            Fixture.Same(e["sort"], sort, $"{name}.sort");
            JToken repack = L.repack == null ? null : new JObject { ["stand"] = Fixture.ToJson(L.repack.stand) };
            Fixture.Same(e["repack"], repack, $"{name}.repack");
            Assert.Equal((int)e["capacity"], L.capacity);
            Fixture.Same(e["staffDoor"], new JObject { ["out"] = Fixture.ToJson(Walkways.StaffDoor(L).@out), ["in"] = Fixture.ToJson(Walkways.StaffDoor(L).@in) }, $"{name}.staffDoor");
            Assert.Equal((double)e["footpathX"], Walkways.FootpathX(L));
            Assert.Equal((double)e["ownedEdge"], Site.OwnedEdge(key));
            var names = new List<string>();
            foreach (var d in L.docks) names.Add(Site.DockName(d));
            Fixture.Same(e["dockNames"], names, $"{name}.dockNames");
        }

        [Theory]
        [MemberData(nameof(Sites))]
        public void LaneGraphQueriesMatch(string name)
        {
            var e = F[name];
            var L = Site.GetLayout(Case(name).key);
            Fixture.Same(e["mouths"], NavGraph.Mouths(L), $"{name}.mouths");
            var entries = new JArray();
            foreach (var id in L.nodes.Keys) entries.Add(new JArray(id, NavGraph.MainEntry(L, id)));
            Fixture.Same(e["mainEntry"], entries, $"{name}.mainEntry");
            int i = 0;
            foreach (var p in (JArray)e["paths"])
            {
                var path = NavGraph.FindPath(L, (string)p["from"], (string)p["to"]);
                var got = new JObject
                {
                    ["from"] = p["from"],
                    ["to"] = p["to"],
                    ["path"] = Fixture.ToJson(path),
                    ["length"] = path == null ? null : (JToken)NavGraph.PathLength(L, path),
                    ["polyline"] = path == null ? null : Fixture.ToJson(NavGraph.NodesToPolyline(L, path, 0.85)),
                };
                Fixture.Same(p, got, $"{name}.paths[{i++}]");
            }
            i = 0;
            foreach (var n in (JArray)e["nearest"])
            {
                var q = n["q"];
                var zone = q["zone"] == null || q["zone"].Type == JTokenType.Null ? null : (string)q["zone"];
                Assert.Equal((string)n["id"], NavGraph.NearestNode(L, (double)q["x"], (double)q["z"], zone).id);
                i++;
            }
        }

        [Theory]
        [MemberData(nameof(Sites))]
        public void SlotCostsMatch(string name)
        {
            var e = F[name]["slotCosts"];
            var t = SlotCost.SlotCosts(Site.GetLayout(Case(name).key));
            Fixture.Same(e["cost"], t.cost, $"{name}.slotCosts.cost");
            Fixture.Same(e["order"], t.order, $"{name}.slotCosts.order");
            Fixture.Same(e["pos"], t.pos, $"{name}.slotCosts.pos");
        }

        [Theory]
        [MemberData(nameof(Sites))]
        public void WalkwaysMatch(string name)
        {
            var e = F[name];
            var L = Site.GetLayout(Case(name).key);
            var g = Walkways.WalkGraphOf(L);
            Assert.Equal(Fixture.Keys(e["walk"]["nodes"]), g.nodes.Keys);
            Fixture.Same(e["walk"]["nodes"], g.nodes, $"{name}.walk.nodes");
            Fixture.Same(e["walk"]["adj"], g.adj, $"{name}.walk.adj");
            var indoor = new HashSet<string>();
            foreach (var t in (JArray)e["walk"]["indoor"]) indoor.Add((string)t);
            Assert.True(indoor.SetEquals(g.indoor), $"{name}: indoor nodes differ");
            int i = 0;
            foreach (var r in (JArray)e["walkRoutes"])
            {
                var from = Fixture.V2(r["from"]);
                bool inside = (bool)r["inside"];
                Vec2? spot = r["spot"] == null ? (Vec2?)null : Fixture.V2(r["spot"]);
                Assert.Equal((string)r["nearest"], Walkways.NearestWalkNode(g, from, inside));
                Fixture.Same(r["route"], Walkways.WalkRoute(g, from, inside, (string)r["to"], spot), $"{name}.walkRoutes[{i++}]");
            }
        }

        [Theory]
        [MemberData(nameof(Sites))]
        public void ConveyorsMatch(string name)
        {
            var e = F[name];
            var (key, docks) = Case(name);
            var L = Site.GetLayout(key);
            var net = Conveyors.ConveyorNetOf(L, docks);
            if (e["conveyor"].Type == JTokenType.Null)
            {
                Assert.Null(net);
                return;
            }
            Assert.NotNull(net);
            var ec = e["conveyor"];
            Assert.Equal((string)ec["key"], net.key);
            Fixture.Same(ec["segments"], net.segments, $"{name}.conveyor.segments");
            Fixture.Same(ec["feeder"], net.feeder, $"{name}.conveyor.feeder");
            Fixture.Same(ec["order"], net.order, $"{name}.conveyor.order");
            Fixture.Same(ec["inputs"], net.inputs, $"{name}.conveyor.inputs");
            Fixture.Same(ec["chutes"], net.chutes, $"{name}.conveyor.chutes");
            Assert.Equal((double)ec["decideAt"], net.decideAt);
            Fixture.Same(ec["loop"], net.loopEntersAt == null ? null : new JObject { ["entersAt"] = net.loopEntersAt.Value }, $"{name}.conveyor.loop");
            Fixture.Same(ec["docks"], net.docks, $"{name}.conveyor.docks");
            foreach (var sample in (JArray)e["conveyorSamples"])
            {
                var seg = net.segments[(string)sample["id"]];
                var got = new JArray();
                foreach (var s in new[] { 0, seg.length / 3, seg.length / 2, seg.length }) got.Add(Fixture.ToJson(Conveyors.PointAt(seg, s)));
                Fixture.Same(sample["at"], got, $"{name}.conveyorSamples.{seg.id}");
            }
            var feet = new List<Vec3>();
            foreach (var id in L.sortSlotIds) feet.Add(Conveyors.ChuteFoot(L, id));
            Fixture.Same(e["chuteFeet"], feet, $"{name}.chuteFeet");
        }

        [Fact]
        public void TruckRoutesMatch()
        {
            int k = 0;
            foreach (var kind in new[] { TruckKind.van, TruckKind.box, TruckKind.semi })
            {
                var e = F["routes"][k++];
                var spec = Vehicles.TRUCK_SPECS[kind];
                Assert.Equal((double)e["gateStopZ"], TruckRoutes.GateStopZ(spec));
                Assert.Equal((double)e["exitStopZ"], TruckRoutes.ExitStopZ(spec));
                Assert.Equal((double)e["stallFrontZ"], TruckRoutes.StallFrontZ(spec));
                Fixture.Same(e["dockLeadZ"], new[] { TruckRoutes.DockLeadZ(spec, 1), TruckRoutes.DockLeadZ(spec, -1) }, $"{kind}.dockLeadZ");
                var gateFrom = new Vec2(28.25, TruckRoutes.GateStopZ(spec));
                Fixture.Same(e["roadSpawn"], new[] { TruckRoutes.RoadSpawnChain(spec, -1), TruckRoutes.RoadSpawnChain(spec, 1) }, $"{kind}.roadSpawn");
                Fixture.Same(e["roadToGate"], new[] { TruckRoutes.RoadToGate(spec, -1, TruckRoutes.RoadSpawnChain(spec, -1)[0]), TruckRoutes.RoadToGate(spec, 1, TruckRoutes.RoadSpawnChain(spec, 1)[0]) }, $"{kind}.roadToGate");
                Fixture.Same(e["gateToExit"], TruckRoutes.GateToExitGate(spec, gateFrom), $"{kind}.gateToExit");
                var exitFrom = new Vec2(23.75, TruckRoutes.ExitStopZ(spec));
                Fixture.Same(e["exitToRoad"], new[] { TruckRoutes.ExitToRoad(exitFrom, -1), TruckRoutes.ExitToRoad(exitFrom, 1) }, $"{kind}.exitToRoad");
                var gateToStall = new List<List<Vec2>>();
                var stallChain = new List<List<Vec2>>();
                var stallToExit = new List<List<Vec2>>();
                for (int s = 0; s < Site.STALL_XS.Length; s++)
                {
                    gateToStall.Add(TruckRoutes.GateToStall(spec, gateFrom, s));
                    stallChain.Add(TruckRoutes.StallChain(spec, s));
                    stallToExit.Add(TruckRoutes.StallToExitGate(spec, s, TruckRoutes.StallChain(spec, s)[0]));
                }
                Fixture.Same(e["gateToStall"], gateToStall, $"{kind}.gateToStall");
                Fixture.Same(e["stallChain"], stallChain, $"{kind}.stallChain");
                Fixture.Same(e["stallToExit"], stallToExit, $"{kind}.stallToExit");
                int di = 0;
                foreach (var (xs, dir) in new[] { (Site.DOCK_XS, 1), (Site.NORTH_DOCK_XS, -1) })
                {
                    foreach (var dx in xs)
                    {
                        var ed = e["docks"][di++];
                        Assert.Equal((double)ed["dockX"], dx);
                        var docked = TruckRoutes.DockedChain(spec, dx, dir);
                        var stallToDock = new List<DockRoute>();
                        var toStall = new List<List<Vec2>>();
                        for (int s = 0; s < Site.STALL_XS.Length; s++)
                        {
                            stallToDock.Add(TruckRoutes.StallToDock(spec, s, TruckRoutes.StallChain(spec, s)[0], dx, dir));
                            toStall.Add(TruckRoutes.DockToStall(spec, docked[0], s, dir));
                        }
                        var got = new JObject
                        {
                            ["dockX"] = dx,
                            ["dir"] = dir,
                            ["docked"] = Fixture.ToJson(docked),
                            ["gateToDock"] = Fixture.ToJson(TruckRoutes.GateToDock(spec, gateFrom, dx, dir)),
                            ["stallToDock"] = Fixture.ToJson(stallToDock),
                            ["reverse"] = Fixture.ToJson(new[]
                            {
                                TruckRoutes.ReverseIntoDock(spec, new Vec2(dx + 9, dir > 0 ? 5.75 : -73.75), new Vec2(-1, 0), dx, dir),
                                TruckRoutes.ReverseIntoDock(spec, new Vec2(dx - 9, dir > 0 ? 10.25 : -73.75), new Vec2(1, 0.05), dx, dir),
                            }),
                            ["toExit"] = Fixture.ToJson(TruckRoutes.DockToExitGate(spec, docked[0], dir)),
                            ["toStall"] = Fixture.ToJson(toStall),
                        };
                        Fixture.Same(ed, got, $"{kind}.docks[{dx}, {dir}]");
                    }
                }
            }
        }

        [Fact]
        public void CarParkMatches()
        {
            var e = F["carPark"];
            Fixture.Same(e["bays"], new[] { CarPark.CarParkBays(0), CarPark.CarParkBays(1), CarPark.CarParkBays(2) }, "carPark.bays");
            Fixture.Same(e["capacity"], new[] { CarPark.CarParkCapacity(0), CarPark.CarParkCapacity(1), CarPark.CarParkCapacity(2) }, "carPark.capacity");
            var before = new JArray();
            foreach (var l in new[] { 0, 1, 2 }) foreach (var id in new[] { 0, 5, 6, 9, 10, 15 }) before.Add(new JArray(l, id, CarPark.BayFromBefore(l, id)));
            Fixture.Same(e["fromBefore"], before, "carPark.fromBefore");
            var road = new List<RoadSpot>();
            foreach (var k in new[] { 0, 1, 5, 6, 7, 13 }) road.Add(CarPark.RoadSpotAt(k));
            Fixture.Same(e["road"], road, "carPark.road");
        }

        [Fact]
        public void OfficeMatches()
        {
            var e = F["office"];
            // the original's seven desks, as recorded; round 7 appends the people office's two (Office7/OfficeRolesTests)
            var original = new List<OfficeDesk>(OfficeDesks.OFFICE_DESKS).GetRange(0, 7);
            Fixture.Same(e["desks"], original, "office.desks");
            var routes = new List<List<Vec2>>();
            foreach (var d in original) routes.Add(OfficeDesks.DeskRoute(d));
            Fixture.Same(e["routes"], routes, "office.routes");
            foreach (JArray p in (JArray)e["pick"])
            {
                var role = (OfficeRole)System.Enum.Parse(typeof(OfficeRole), (string)p[0]);
                var taken = new HashSet<int>();
                foreach (var t in (JArray)p[2]) taken.Add((int)t);
                Assert.Equal((int)p[3], OfficeDesks.PickDesk(role, (int)p[1], taken));
            }
        }

        [Fact]
        public void DockHelpersMatch()
        {
            var e = F["misc"];
            foreach (JArray d in (JArray)e["dockX"])
            {
                string id = (string)d[0];
                Assert.Equal((double)d[1], Site.DockX(id));
                Assert.Equal((double)d[2], Site.DockWallZ(id));
                Fixture.Same(d[3], Site.TruckPalletPos(id), $"truckPalletPos({id})");
            }
            foreach (JArray h in (JArray)e["homeZones"]) Assert.Equal((string)h[2], Site.ForkliftHomeZone((int)h[0], (int)h[1]));
        }
    }
}
