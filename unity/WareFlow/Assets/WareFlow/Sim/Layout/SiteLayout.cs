using System;
using System.Collections.Generic;
using System.Globalization;
using WareFlow.Sim.Config;

namespace WareFlow.Sim.Layout
{
    /// <summary>The classic building, and the parcel hub's (x0..x1, z0..z1; the south wall at z1 faces the yard).</summary>
    public sealed class BuildingBox
    {
        public double x0, x1, z0, z1, height, wall;
        public BuildingBox(double x0, double x1, double z0, double z1, double height, double wall)
        {
            this.x0 = x0; this.x1 = x1; this.z0 = z0; this.z1 = z1; this.height = height; this.wall = wall;
        }
    }

    /// <summary>The site's fence (x0..x1, z0..z1); the gate is in the south fence.</summary>
    public sealed class SiteBox
    {
        public double x0, x1, z0, z1;
        public SiteBox(double x0, double x1, double z0, double z1)
        {
            this.x0 = x0; this.x1 = x1; this.z0 = z0; this.z1 = z1;
        }
    }

    /// <summary>An east–west truck lane: its centre line z, its two driving lanes (west: driven heading west; east: heading east), its extent and half width.</summary>
    public sealed class RoadLane
    {
        public double z, west, east, x0, x1, half;
    }

    /// <summary>A north–south truck lane: its centre x and its two driving lanes.</summary>
    public sealed class SpineLane
    {
        public double x, north, south;
    }

    public sealed class RackFace
    {
        public double x;
        public int aisle;
        /// <summary>Whether the rack is east (+1) or west (-1) of its aisle.</summary>
        public int side;
    }

    public sealed class SlotDef
    {
        public string id;
        public SlotKind kind;
        public SlotZone zone;
        public double x;
        public double y;
        public double z;
        public int level;
        /// <summary>Nav node the forklift turns at.</summary>
        public string node;
        /// <summary>Heading the forklift faces when working the slot.</summary>
        public double heading;
        /// <summary>Distance to advance from the node to the working pose.</summary>
        public double advance;
        public string dockId;
        public string label;
        /// <summary>Rack face index / dock index for grouping in the renderer.</summary>
        public int group;
        public int bay;
    }

    public sealed class NavNode
    {
        public string id;
        public double x;
        public double z;
        /// <summary>'main' for the shared cross aisle, otherwise a lockable zone id.</summary>
        public string zone;
        /// <summary>Entry node on the main aisle for zone nodes.</summary>
        public string entry;
    }

    public struct Edge
    {
        public string to;
        public double cost;
    }

    public sealed class DockDef
    {
        public string id;
        public int number;
        public double x;
        /// <summary>The wall the door is in: the south wall faces the yard; a parcel hub's inbound doors are in the north wall.</summary>
        public DockSide side;
        /// <summary>The wall's z (the door's threshold).</summary>
        public double wallZ;
        /// <summary>Forklift nodes of its lane (an inbound conveyor door has no lane: the nearest cross-aisle node stands in).</summary>
        public string doorNode;
        public string entryNode;
        public List<string> stageSlots = new List<string>();
    }

    public sealed class ChargerDef
    {
        public string id;
        public double x;
        public double z;
        public string node;
        public double heading;
        public double advance;
    }

    public sealed class ParkSpot
    {
        public double x;
        public double z;
        public string node;
    }

    public sealed class Room
    {
        public double x0, x1, z0;
    }

    /// <summary>The cold room's geometry at a site (the classic east hall's, or the hub's at the east end).</summary>
    public sealed class ColdGeom
    {
        public Vec2 door;
        public double laneZ;
        public double[] bayXs;
        public double slotZ;
        public Room room;
    }

    /// <summary>One sort lane: its lockable zone, the spur off the cross aisle and the bays (a sort lane either side of each).</summary>
    public sealed class SortLaneGeom
    {
        public string zone;
        public double spurX;
        public double[] bayXs;
    }

    public sealed class SortGeom
    {
        public double laneZ;
        public double slotZNorth;
        public double slotZSouth;
        public SortLaneGeom[] lanes;
    }

    public sealed class HoldGeom
    {
        public double spurX;
        public double laneZ;
        public double[] bayXs;
        public double slotZNorth;
        public double slotZSouth;
    }

    public sealed class RepackGeom
    {
        public Vec2 stand;
    }

    public sealed class SiteLayout
    {
        public string signature;
        /// <summary>A parcel hub (HUB), or the classic building.</summary>
        public bool hub;
        public BuildingBox building;
        public SiteBox site;
        /// <summary>Every door: the south wall's first (Dock 1 up), then a hub's inbound doors in the north wall.</summary>
        public List<DockDef> docks = new List<DockDef>();
        public OrderedMap<SlotDef> slots = new OrderedMap<SlotDef>();
        public List<string> rackSlotIds = new List<string>();
        /// <summary>The sort lanes of the sorting area (empty without one), lane by lane, west to east, the north row then the south.</summary>
        public List<string> sortSlotIds = new List<string>();
        /// <summary>Where the sorters stand at the benches, one stand per sort bay (the slots' `bay` indexes it).</summary>
        public List<Vec2> sortStands = new List<Vec2>();
        /// <summary>The hub's repack bench positions and its holding strip (empty at the classic building).</summary>
        public List<string> repackSlotIds = new List<string>();
        public List<string> holdSlotIds = new List<string>();
        public OrderedMap<NavNode> nodes = new OrderedMap<NavNode>();
        public Dictionary<string, List<Edge>> adj = new Dictionary<string, List<Edge>>();
        public List<ChargerDef> chargers = new List<ChargerDef>();
        public List<ParkSpot> parkSpots = new List<ParkSpot>();
        public int rackFaces;
        public bool coldRoom;
        public bool sortingArea;
        public ColdGeom cold;
        public SortGeom sort;
        public HoldGeom hold;
        public RepackGeom repack;
        public int capacity;

        // Per-layout caches of what is derived from the layout alone (the original kept these in WeakMaps beside it).
        internal List<Mouth> mouthsCache;
        internal SlotCostTable slotCostCache;
        internal WalkGraph walkGraphCache;
        internal Dictionary<string, ConveyorNet> conveyorCache = new Dictionary<string, ConveyorNet>();

        public NavNode Node(string id) => nodes[id];
        public SlotDef Slot(string id) => slots[id];
    }

    /// <summary>
    /// The WareFlow site plan (the original `layout/siteLayout.ts`), shared by every site in the network. World axes:
    /// +x east, +z south (towards the default camera), +y up. One unit is one metre. The warehouse floor sits at dock
    /// height (FLOOR_Y) so trailers and the floor line up at the dock doors. Two buildings stand on the plan: the
    /// classic one and, for every career and site started since, the parcel hub (HUB).
    /// </summary>
    public static class Site
    {
        public const double FLOOR_Y = 1.2;

        public static readonly BuildingBox BUILDING = new BuildingBox(-46, 2, -46, -14, 7.5, 0.4);
        public static readonly double DOCK_WALL_Z = BUILDING.z1;
        /// <summary>The dock doors in the south wall, Dock 1 at the west; a parcel hub's outbound doors stand in the same bays.</summary>
        public static readonly double[] DOCK_XS = { -38, -30, -22, -14, -6 };
        /// <summary>The parcel hub's inbound conveyor doors, in the north wall above the sort hall: Inbound door 1 at the west.</summary>
        public static readonly double[] NORTH_DOCK_XS = { -14, -6, 2, 10 };
        public const int BASE_DOCKS = 3;
        public const double DOOR_WIDTH = 3.6;
        public const double DOOR_HEIGHT = 3.9;

        public static readonly SiteBox SITE = new SiteBox(-62, 46, -54, 48);

        public static class GATE_OPENING
        {
            public const double x0 = 20.5;
            public const double x1 = 31.5;
        }

        /// <summary>Truck lane geometry (centre lines and right-hand lanes).</summary>
        public static class LANES
        {
            public const double laneOffset = 2.25;
            public static readonly RoadLane road = new RoadLane { z = 58, west = 55.25, east = 60.75, x0 = -160, x1 = 160, half = 6.5 };
            public static readonly SpineLane spine = new SpineLane { x = 26, north = 28.25, south = 23.75 };
            public static readonly RoadLane dock = new RoadLane { z = 8, west = 5.75, east = 10.25, x0 = -56, x1 = 26, half = 4.5 };
            public static readonly RoadLane aisle = new RoadLane { z = 36, west = 33.75, east = 38.25, x0 = -56, x1 = 26, half = 4.5 };
            public static readonly SpineLane connector = new SpineLane { x = -56, north = -53.75, south = -58.25 };
            public const double gateZ = 44;
        }

        public static readonly double[] STALL_XS = { -42, -35, -28, -21, -14, -7 };

        public static class STALL_Z
        {
            public const double north = 16;
            public const double south = 31.6;
        }

        public static class APRON
        {
            public static readonly double z0 = DOCK_WALL_Z;
            public const double z1 = 3.2;
        }

        /// <summary>Interior forklift geometry.</summary>
        public static class INTERIOR
        {
            public const double crossZ = -24.2;
            public const double doorNodeZ = -15.5;
            public const double truckPalletZ = -12.95;
            public static readonly double[] stageRows = { -16.45, -18.0, -19.55, -21.1 };
            public const double stageDx = 2.3;
            public static readonly double[] rackBays = { -27.9, -29.5, -31.1, -32.7, -34.3, -35.9, -37.5, -39.1, -40.7, -42.3 };
            public static readonly double[] rackLevels = { 0.12, 1.72 };
            public const double rackDepth = 1.3;
            public const double bayLength = 1.6;
            public const double parkZ = -27.5;
            public static readonly double[] parkXs = { -12.6, -10.1, -7.6, -5.1, -2.6, -0.1 };
            /// <summary>Charging bays and the hazard cage line the west wall.</summary>
            public const double chargerLaneX = -41.2;
            public const double chargerX = -43.7;
            public static readonly double[] chargerZs = { -27.6, -30.2, -32.8 };
            public static readonly Vec2 coldDoor = new Vec2(-5.2, -35.2);
            public const double coldLaneZ = -40.2;
            public static readonly double[] coldBayXs = { -12.4, -10.8, -9.2, -7.6, -6.0, -4.0, -2.4, -0.8 };
            public const double coldSlotZ = -43.5;
            public const double coldRoomX0 = -14.2;
            public const double coldRoomX1 = 1.6;
            public static readonly Vec2[] hazardSlots = { new Vec2(-43.9, -38.8), new Vec2(-43.9, -40.4), new Vec2(-43.9, -42.0), new Vec2(-43.9, -43.6) };
            /// <summary>The sorting area (upgrade), in the east hall: a spur off the cross aisle, a lane running east with four sort lanes either side of it, and the sort benches along its north edge.</summary>
            public const double sortSpurX = -14.4;
            public const double sortLaneZ = -32.0;
            public static readonly double[] sortBayXs = { -13.2, -11.6, -10.0, -8.4 };
            public const double sortSlotZNorth = -30.3;
            public const double sortSlotZSouth = -33.7;
        }

        /// <summary>Where the sorters stand: along the north edge of the sort lanes, one stand per sort bay.</summary>
        public const double SORT_STAND_Z = -29.3;

        /// <summary>
        /// The parcel hub (every career and site started since it came). Longer and deeper than the classic building,
        /// with the outbound doors in the south wall, the inbound conveyor doors in the north wall over the sort hall,
        /// the chute bank in the middle, the holding rows at the west end, the cold room at the east end of the middle band.
        /// </summary>
        public static class HUB
        {
            public static readonly BuildingBox building = new BuildingBox(-46, 36, -54, -14, 7.5, 0.4);
            public static readonly SiteBox site = new SiteBox(-62, 46, -88, 48);
            /// <summary>The north yard: the apron behind the inbound doors, and the dock lane the inbound trucks reverse in from (`east`: the lane driven heading east, nearer the building).</summary>
            public const double northApronZ0 = -54;
            public const double northApronZ1 = -71.2;
            public static readonly RoadLane northLane = new RoadLane { z = -76, east = -73.75, west = -78.25, x0 = -56, x1 = 34, half = 4.5 };
            /// <summary>The pallet at the back of a docked trailer, inside an inbound door.</summary>
            public const double truckPalletZ = -54 - 1.05;
            public static readonly ColdGeom cold = new ColdGeom
            {
                door = new Vec2(18, -35.2),
                laneZ = -40.2,
                bayXs = new[] { 15.6, 17.2, 18.8, 20.4, 22.0, 24.0, 25.6, 27.2 },
                slotZ = -43.5,
                room = new Room { x0 = 14, x1 = 29.8, z0 = -44.2 },
            };
            /// <summary>The chute bank: the sorter line runs east at `laneZ` (a loop sorter), a slide chute drops from it to a roll cage at the foot of each, in one row at `slotZNorth`, and the sorters stand on the walkway south of the cages (SORT_STAND_Z).</summary>
            public static readonly SortGeom sort = new SortGeom
            {
                laneZ = -33.5,
                slotZNorth = -30.3,
                slotZSouth = -36.7,
                lanes = new[] { new SortLaneGeom { zone = "sort", spurX = -14.0, bayXs = new[] { -12.8, -11.2, -9.6, -8.0, -6.4, -4.8, -3.2, -1.6, 0.0, 1.6, 3.2, 4.8, 6.4, 8.0, 9.6, 11.2 } } },
            };
            /// <summary>The repack bench: two positions on from the bank's last chute, the sorter's stand south of them.</summary>
            public const string repackZone = "sort";
            public static readonly double[] repackXs = { 12.8, 14.4 };
            public const double repackZ = -30.3;
            public static readonly Vec2 repackStand = new Vec2(13.6, SORT_STAND_Z);
            /// <summary>The holding rows, the hub's storage in place of the classic racks: roll cages on the floor either side of each aisle at the west end, sixteen positions a row, one level.</summary>
            public static readonly double[] rowBays = { -27.9, -29.5, -31.1, -32.7, -34.3, -35.9, -37.5, -39.1, -40.7, -42.3, -43.9, -45.5, -47.1, -48.7, -50.3, -51.9 };
            /// <summary>The forklift parking row by the sort benches: five bays, as the classic distribution centre with its cold room has.</summary>
            public static readonly double[] parkXs = { -12.6, -10.1, -7.6, -5.1, 1.0 };
        }

        /// <summary>Rack faces from west to east. Each face is a single-deep rack line running north–south, picked from the aisle `aisle`.</summary>
        public static readonly RackFace[] RACK_FACES =
        {
            new RackFace { x = -38.75, aisle = 0, side = -1 },
            new RackFace { x = -34.05, aisle = 0, side = 1 },
            new RackFace { x = -32.75, aisle = 1, side = -1 },
            new RackFace { x = -28.05, aisle = 1, side = 1 },
            new RackFace { x = -26.75, aisle = 2, side = -1 },
            new RackFace { x = -22.05, aisle = 2, side = 1 },
            new RackFace { x = -20.75, aisle = 3, side = -1 },
            new RackFace { x = -16.05, aisle = 3, side = 1 },
        };
        public static readonly double[] AISLE_XS = { -36.4, -30.4, -24.4, -18.4 };
        public const int BASE_RACK_FACES = 5;

        /// <summary>
        /// The rack faces a site has, in the order they are built: the classic building fills its aisles from the west
        /// wall; the hub's holding rows start nearest the chute bank and grow west from there.
        /// </summary>
        public static List<RackFace> RackFacesOf(bool hub, int n)
        {
            int k = Math.Max(0, Math.Min(RACK_FACES.Length, n));
            var o = new List<RackFace>(k);
            if (hub)
                for (int i = 0; i < k; i++) o.Add(RACK_FACES[RACK_FACES.Length - 1 - i]);
            else
                for (int i = 0; i < k; i++) o.Add(RACK_FACES[i]);
            return o;
        }

        public static class HEADINGS
        {
            public const double east = 0;
            public const double south = Math.PI / 2;
            public const double west = Math.PI;
            public const double north = -Math.PI / 2;
        }

        static string FixtureSignature(SiteFixtures f)
        {
            string b = $"{f.docks}.{f.rackFaces}.{f.chargers}.{(f.coldRoom ? 1 : 0)}.{(f.sortingArea ? 1 : 0)}";
            return f.hub ? $"{b}.H{f.inDocks}" : b;
        }

        /// <summary>Layouts by fixture signature. Locked: the game reads it from one thread, the tests from several at once.</summary>
        static readonly Dictionary<string, SiteLayout> cache = new Dictionary<string, SiteLayout>();

        /// <summary>Layout for a site in its current state (several sites may share one).</summary>
        public static SiteLayout GetLayout(ISizedSite key)
        {
            var fixtures = Sites.EffectiveFixtures(key);
            string sig = FixtureSignature(fixtures);
            lock (cache)
            {
                if (!cache.TryGetValue(sig, out var L))
                {
                    if (cache.Count > 32) cache.Clear();
                    L = BuildLayout(fixtures, sig);
                    cache[sig] = L;
                }
                return L;
            }
        }

        /// <summary>The classic building's cold room and sorting area, as INTERIOR lays them out.</summary>
        static readonly ColdGeom CLASSIC_COLD = new ColdGeom
        {
            door = INTERIOR.coldDoor,
            laneZ = INTERIOR.coldLaneZ,
            bayXs = INTERIOR.coldBayXs,
            slotZ = INTERIOR.coldSlotZ,
            room = new Room { x0 = INTERIOR.coldRoomX0, x1 = INTERIOR.coldRoomX1, z0 = BUILDING.z0 + 0.4 },
        };

        static readonly SortGeom CLASSIC_SORT = new SortGeom
        {
            laneZ = INTERIOR.sortLaneZ,
            slotZNorth = INTERIOR.sortSlotZNorth,
            slotZSouth = INTERIOR.sortSlotZSouth,
            lanes = new[] { new SortLaneGeom { zone = "sort", spurX = INTERIOR.sortSpurX, bayXs = INTERIOR.sortBayXs } },
        };

        static string F2(double x) => x.ToString("F2", CultureInfo.InvariantCulture);
        static string F1(double x) => x.ToString("F1", CultureInfo.InvariantCulture);

        static SiteLayout BuildLayout(SiteFixtures fixtures, string signature)
        {
            bool hub = fixtures.hub;
            var building = hub ? HUB.building : BUILDING;
            var site = hub ? HUB.site : SITE;
            int dockCount = Math.Min(DOCK_XS.Length, fixtures.docks);
            int inDockCount = hub ? Math.Min(NORTH_DOCK_XS.Length, fixtures.inDocks) : 0;
            int faceCount = Math.Min(RACK_FACES.Length, fixtures.rackFaces);
            var faces = RackFacesOf(hub, faceCount);
            bool coldRoom = fixtures.coldRoom;
            bool sortingArea = fixtures.sortingArea;
            int chargerCount = Math.Min(INTERIOR.chargerZs.Length, fixtures.chargers);
            ColdGeom cold = coldRoom ? (hub ? HUB.cold : CLASSIC_COLD) : null;
            SortGeom sort = sortingArea ? (hub ? HUB.sort : CLASSIC_SORT) : null;
            // (the hub's holding strip of the first cut gave way to the holding rows: nothing to lay out here now)
            HoldGeom hold = null;
            double[] parkXs = hub ? HUB.parkXs : INTERIOR.parkXs;

            var L = new SiteLayout { signature = signature, hub = hub, building = building, site = site, rackFaces = faceCount, coldRoom = coldRoom, sortingArea = sortingArea, cold = cold, sort = sort, hold = hold };
            var nodes = L.nodes;
            var adj = L.adj;
            var slots = L.slots;

            string AddNode(string id, double x, double z, string zone = "main", string entry = null)
            {
                nodes[id] = new NavNode { id = id, x = x, z = z, zone = zone, entry = entry };
                if (!adj.ContainsKey(id)) adj[id] = new List<Edge>();
                return id;
            }
            void Link(string a, string b)
            {
                var na = nodes[a];
                var nb = nodes[b];
                double cost = MathUtil.Hypot(na.x - nb.x, na.z - nb.z);
                adj[a].Add(new Edge { to = b, cost = cost });
                adj[b].Add(new Edge { to = a, cost = cost });
            }

            // --- main cross aisle: a chain of nodes ordered by x -----------------------
            var crossXs = new HashSet<double>();
            double cz = INTERIOR.crossZ;
            crossXs.Add(-44.2);
            crossXs.Add(building.x1 - 1.8);
            for (int i = 0; i < dockCount; i++) crossXs.Add(DOCK_XS[i]);
            var usedAisles = new List<int>();
            foreach (var face in faces) if (!usedAisles.Contains(face.aisle)) usedAisles.Add(face.aisle);
            foreach (var a in usedAisles) crossXs.Add(AISLE_XS[a]);
            foreach (var px in parkXs) crossXs.Add(px);
            crossXs.Add(INTERIOR.chargerLaneX);
            if (cold != null) crossXs.Add(cold.door.x);
            if (sort != null) foreach (var lane in sort.lanes) crossXs.Add(lane.spurX);
            if (hold != null) crossXs.Add(hold.spurX);
            var sortedX = new List<double>(crossXs);
            sortedX.Sort();
            // Merge x positions closer than 0.6 m to avoid degenerate edges.
            var mergedX = new List<double>();
            foreach (var x in sortedX)
            {
                if (mergedX.Count > 0 && Math.Abs(mergedX[mergedX.Count - 1] - x) < 0.6) continue;
                mergedX.Add(x);
            }
            string CrossId(double x) => "X:" + F2(x);
            string NearestCross(double x)
            {
                double best = mergedX[0];
                foreach (var m in mergedX) if (Math.Abs(m - x) < Math.Abs(best - x)) best = m;
                return CrossId(best);
            }
            for (int i = 0; i < mergedX.Count; i++)
            {
                AddNode(CrossId(mergedX[i]), mergedX[i], cz);
                if (i > 0) Link(CrossId(mergedX[i - 1]), CrossId(mergedX[i]));
            }

            // --- docks -------------------------------------------------------------------
            for (int i = 0; i < dockCount; i++)
            {
                double dx = DOCK_XS[i];
                string id = $"D{i + 1}";
                string zone = $"dock:{id}";
                string entry = NearestCross(dx);
                string door = AddNode($"{id}:door", dx, INTERIOR.doorNodeZ, zone, entry);
                // door → row0 → … → row3 → cross-aisle entry (rows are ordered away from the wall)
                string prev = door;
                var rowNodes = new List<string>();
                for (int r = 0; r < INTERIOR.stageRows.Length; r++)
                {
                    string n = AddNode($"{id}:row{r}", dx, INTERIOR.stageRows[r], zone, entry);
                    rowNodes.Add(n);
                    Link(prev, n);
                    prev = n;
                }
                Link(prev, entry);
                var stageSlots = new List<string>();
                for (int r = 0; r < INTERIOR.stageRows.Length; r++)
                {
                    double rz = INTERIOR.stageRows[r];
                    foreach (int side in new[] { -1, 1 })
                    {
                        string sid = $"S-{id}-{r * 2 + (side > 0 ? 1 : 0)}";
                        string node = rowNodes[r];
                        double sx = dx + side * INTERIOR.stageDx;
                        double nodeX = dx;
                        slots[sid] = new SlotDef
                        {
                            id = sid, kind = SlotKind.stage, zone = SlotZone.general, x = sx, y = FLOOR_Y, z = rz, level = 0, node = node,
                            heading = side > 0 ? HEADINGS.east : HEADINGS.west, advance = Math.Abs(sx - nodeX) - 1.45, dockId = id,
                            label = $"Dock {i + 1} staging {r * 2 + (side > 0 ? 2 : 1)}", group = i, bay = r,
                        };
                        stageSlots.Add(sid);
                    }
                }
                L.docks.Add(new DockDef { id = id, number = i + 1, x = dx, side = DockSide.south, wallZ = building.z1, doorNode = door, entryNode = entry, stageSlots = stageSlots });
            }
            // the hub's inbound doors in the north wall: conveyor doors with no forklift lane (the nearest cross-aisle node
            // stands in for one, so a door reads like any other to code that asks where it is)
            for (int i = 0; i < inDockCount; i++)
            {
                double dx = NORTH_DOCK_XS[i];
                string entry = NearestCross(dx);
                L.docks.Add(new DockDef { id = $"N{i + 1}", number = i + 1, x = dx, side = DockSide.north, wallZ = building.z0, doorNode = entry, entryNode = entry, stageSlots = new List<string>() });
            }

            // --- rack aisles & slots (the hub's holding rows: cages on the floor, one level, longer rows) ---------------
            double[] rackBays = hub ? HUB.rowBays : INTERIOR.rackBays;
            double[] rackLevels = hub ? new[] { INTERIOR.rackLevels[0] } : INTERIOR.rackLevels;
            foreach (var a in usedAisles)
            {
                double ax = AISLE_XS[a];
                string zone = $"aisle:A{a + 1}";
                string entry = NearestCross(ax);
                string prev = entry;
                for (int b = 0; b < rackBays.Length; b++)
                {
                    string n = AddNode($"A{a + 1}:b{b}", ax, rackBays[b], zone, entry);
                    Link(prev, n);
                    prev = n;
                }
            }
            for (int f = 0; f < faceCount; f++)
            {
                var face = faces[f];
                double ax = AISLE_XS[face.aisle];
                for (int b = 0; b < rackBays.Length; b++)
                {
                    for (int l = 0; l < rackLevels.Length; l++)
                    {
                        string sid = $"R-{f + 1}-{b + 1}-{l + 1}";
                        slots[sid] = new SlotDef
                        {
                            id = sid, kind = SlotKind.rack, zone = SlotZone.general, x = face.x, y = FLOOR_Y + rackLevels[l], z = rackBays[b], level = l,
                            node = $"A{face.aisle + 1}:b{b}", heading = face.side > 0 ? HEADINGS.east : HEADINGS.west, advance = Math.Abs(face.x - ax) - 1.45, dockId = null,
                            label = hub ? $"Holding row {f + 1} · position {b + 1}" : $"Rack {f + 1} · bay {b + 1} · level {l + 1}", group = f, bay = b,
                        };
                        L.rackSlotIds.Add(sid);
                    }
                }
            }

            // --- cold room (upgrade) -------------------------------------------------------
            if (cold != null)
            {
                string entry = NearestCross(cold.door.x);
                string zone = "cold";
                string door = AddNode("cold:door", cold.door.x, cold.door.z, zone, entry);
                Link(entry, door);
                string doorLane = AddNode("cold:lane", cold.door.x, cold.laneZ, zone, entry);
                Link(door, doorLane);
                var chain = new List<(string id, double x)> { (doorLane, cold.door.x) };
                foreach (var bx in cold.bayXs)
                {
                    string id = "cold:b" + F1(bx);
                    AddNode(id, bx, cold.laneZ, zone, entry);
                    chain.Add((id, bx));
                }
                chain.Sort((p, q) => p.x.CompareTo(q.x));
                for (int i = 1; i < chain.Count; i++) Link(chain[i - 1].id, chain[i].id);
                for (int b = 0; b < cold.bayXs.Length; b++)
                {
                    double bx = cold.bayXs[b];
                    double[] lys = { 0.12, 1.72 };
                    for (int l = 0; l < lys.Length; l++)
                    {
                        string sid = $"C-{b + 1}-{l + 1}";
                        slots[sid] = new SlotDef
                        {
                            id = sid, kind = SlotKind.rack, zone = SlotZone.cold, x = bx, y = FLOOR_Y + lys[l], z = cold.slotZ, level = l, node = "cold:b" + F1(bx),
                            heading = HEADINGS.north, advance = Math.Abs(cold.slotZ - cold.laneZ) - 1.45, dockId = null,
                            label = $"Cold room · bay {b + 1} · level {l + 1}", group = 100, bay = b,
                        };
                        L.rackSlotIds.Add(sid);
                    }
                }
            }

            // --- sorting area (upgrade; two lanes at the hub) ------------------------------------------------
            if (sort != null)
            {
                int n = 0;
                for (int k = 0; k < sort.lanes.Length; k++)
                {
                    var lane = sort.lanes[k];
                    // the hub's chute bank is the sorters' ground: its nodes place the cages and chutes, and no forklift's path
                    // reaches them (no entry from the cross aisle, so no mouth and no lane lock either)
                    string entry = hub ? null : NearestCross(lane.spurX);
                    double lz = sort.laneZ;
                    string spurId = k == 0 ? "sort:spur" : $"{lane.zone}:spur";
                    string prev = AddNode(spurId, lane.spurX, lz, lane.zone, entry);
                    if (entry != null) Link(entry, prev);
                    int bay0 = L.sortStands.Count;
                    for (int b = 0; b < lane.bayXs.Length; b++)
                    {
                        string node = AddNode($"{lane.zone}:b{b}", lane.bayXs[b], lz, lane.zone, entry);
                        Link(prev, node);
                        prev = node;
                        L.sortStands.Add(new Vec2(lane.bayXs[b], SORT_STAND_Z));
                    }
                    foreach (bool north in hub ? new[] { true } : new[] { true, false })
                    {
                        double sz = north ? sort.slotZNorth : sort.slotZSouth;
                        for (int b = 0; b < lane.bayXs.Length; b++)
                        {
                            n++;
                            string sid = $"SRT-{n}";
                            slots[sid] = new SlotDef
                            {
                                id = sid, kind = SlotKind.sort, zone = SlotZone.general, x = lane.bayXs[b], y = FLOOR_Y, z = sz, level = 0, node = $"{lane.zone}:b{b}",
                                heading = north ? HEADINGS.north : HEADINGS.south, advance = Math.Abs(sz - lz) - 1.45, dockId = null,
                                label = $"Sorting area · lane {n}", group = 300, bay = bay0 + b,
                            };
                            L.sortSlotIds.Add(sid);
                        }
                    }
                    // the hub's repack bench, on from the second lane's last bay
                    if (hub && lane.zone == HUB.repackZone)
                    {
                        for (int b = 0; b < HUB.repackXs.Length; b++)
                        {
                            double bx = HUB.repackXs[b];
                            string node = AddNode($"{lane.zone}:b{lane.bayXs.Length + b}", bx, lz, lane.zone, entry);
                            Link(prev, node);
                            prev = node;
                            string sid = $"RPK-{b + 1}";
                            slots[sid] = new SlotDef
                            {
                                id = sid, kind = SlotKind.repack, zone = SlotZone.general, x = bx, y = FLOOR_Y, z = HUB.repackZ, level = 0, node = node,
                                heading = HEADINGS.north, advance = Math.Abs(HUB.repackZ - lz) - 1.45, dockId = null,
                                label = $"Repack bench · position {b + 1}", group = 310, bay = b,
                            };
                            L.repackSlotIds.Add(sid);
                        }
                    }
                }
            }

            // --- the holding strip (hub) --------------------------------------------------------------
            if (hold != null)
            {
                string entry = NearestCross(hold.spurX);
                string zone = "hold";
                double lz = hold.laneZ;
                string prev = AddNode("hold:spur", hold.spurX, lz, zone, entry);
                Link(entry, prev);
                for (int b = 0; b < hold.bayXs.Length; b++)
                {
                    string n = AddNode($"hold:b{b}", hold.bayXs[b], lz, zone, entry);
                    Link(prev, n);
                    prev = n;
                }
                for (int r = 0; r < 2; r++)
                {
                    bool north = r == 0;
                    double sz = north ? hold.slotZNorth : hold.slotZSouth;
                    for (int b = 0; b < hold.bayXs.Length; b++)
                    {
                        int n = b + 1 + r * hold.bayXs.Length;
                        string sid = $"HLD-{n}";
                        slots[sid] = new SlotDef
                        {
                            id = sid, kind = SlotKind.hold, zone = SlotZone.general, x = hold.bayXs[b], y = FLOOR_Y, z = sz, level = 0, node = $"hold:b{b}",
                            heading = north ? HEADINGS.north : HEADINGS.south, advance = Math.Abs(sz - lz) - 1.45, dockId = null,
                            label = $"Holding strip · position {n}", group = 320, bay = b,
                        };
                        L.holdSlotIds.Add(sid);
                    }
                }
            }

            // --- chargers ------------------------------------------------------------------------
            string chargeLaneEnd;
            {
                string entry = NearestCross(INTERIOR.chargerLaneX);
                string prev = entry;
                for (int i = 0; i < chargerCount; i++)
                {
                    double cz2 = INTERIOR.chargerZs[i];
                    string n = AddNode($"C{i + 1}:lane", INTERIOR.chargerLaneX, cz2, "chargelane", entry);
                    Link(prev, n);
                    prev = n;
                    L.chargers.Add(new ChargerDef
                    {
                        id = $"C{i + 1}", x = INTERIOR.chargerX, z = cz2, node = n,
                        heading = INTERIOR.chargerX < INTERIOR.chargerLaneX ? HEADINGS.west : HEADINGS.east,
                        advance = Math.Abs(INTERIOR.chargerX - INTERIOR.chargerLaneX) - 0.2,
                    });
                }
                chargeLaneEnd = prev;
            }

            // --- hazard cage ---------------------------------------------------------------
            {
                string entry = chargeLaneEnd;
                string zone = "hazard";
                string prev = entry;
                for (int i = 0; i < INTERIOR.hazardSlots.Length; i++)
                {
                    var hs = INTERIOR.hazardSlots[i];
                    string n = AddNode($"haz:{i}", INTERIOR.chargerLaneX, hs.z, zone, entry);
                    Link(prev, n);
                    prev = n;
                    string sid = $"H-{i + 1}";
                    slots[sid] = new SlotDef
                    {
                        id = sid, kind = SlotKind.rack, zone = SlotZone.hazard, x = hs.x, y = FLOOR_Y + 0.02, z = hs.z, level = 0, node = n,
                        heading = hs.x < INTERIOR.chargerLaneX ? HEADINGS.west : HEADINGS.east, advance = Math.Abs(hs.x - INTERIOR.chargerLaneX) - 1.45, dockId = null,
                        label = $"Hazard cage · position {i + 1}", group = 200, bay = i,
                    };
                    L.rackSlotIds.Add(sid);
                }
            }

            // --- parking spots (idle forklifts) ----------------------------------------------------
            // (not in the cold room's doorway: a forklift parked there would shut the cold room)
            foreach (var px in parkXs)
            {
                string node = NearestCross(px);
                var p = new ParkSpot { x = nodes[node].x, z = INTERIOR.parkZ, node = node };
                if (cold == null || Math.Abs(p.x - cold.door.x) > 1.8) L.parkSpots.Add(p);
            }

            int capacity = 0;
            foreach (var id in L.rackSlotIds) if (slots[id].zone == SlotZone.general) capacity++;
            L.capacity = capacity;
            L.repack = L.repackSlotIds.Count > 0 ? new RepackGeom { stand = HUB.repackStand } : null;
            return L;
        }

        /// <summary>
        /// Where the company's part of the building ends (x). A distribution centre (and a site from before warehouse
        /// sizes, and a parcel hub, which is laid out whole) has the whole building; a smaller classic size has the west
        /// end, and the rest of the building stands empty until the site grows into it.
        /// </summary>
        public static double OwnedEdge(ISizedSite s)
        {
            if (Warehouse.IsHub(s)) return HUB.building.x1;
            if (s.Building == null || s.Building.size >= 3) return BUILDING.x1;
            var def = Warehouse.SizeDef(s.Building.size);
            double dockEdge = DOCK_XS[Math.Min(DOCK_XS.Length, def.maxDocks) - 1] + DOOR_WIDTH / 2 + 2.4;
            double faceEdge = RACK_FACES[Math.Min(RACK_FACES.Length, def.maxRackFaces) - 1].x + 1.6;
            return Math.Min(BUILDING.x1, Math.Max(dockEdge, faceEdge));
        }

        /// <summary>The building a site stands in (the parcel hub's, or the classic one).</summary>
        public static BuildingBox BuildingOf(ISizedSite s) => Warehouse.IsHub(s) ? HUB.building : BUILDING;

        /// <summary>The wall a door is in, from its id: `N…` the north wall (a hub's inbound doors), `D…` the south wall.</summary>
        public static DockSide DockSideOf(string dockId) => dockId != null && dockId.StartsWith("N", StringComparison.Ordinal) ? DockSide.north : DockSide.south;

        /// <summary>+1 for a door in the south wall (the yard lies at greater z), -1 for one in the north wall.</summary>
        public static int DockDir(string dockId) => DockSideOf(dockId) == DockSide.north ? -1 : 1;

        /// <summary>The threshold of a door: the wall it is in.</summary>
        public static double DockWallZ(string dockId) => DockSideOf(dockId) == DockSide.north ? HUB.building.z0 : DOCK_WALL_Z;

        /// <summary>Pallet position when it sits at the back of a docked trailer.</summary>
        public static Vec2 TruckPalletPos(string dockId) => new Vec2(DockX(dockId), DockSideOf(dockId) == DockSide.north ? HUB.truckPalletZ : INTERIOR.truckPalletZ);

        public static double DockX(string dockId)
        {
            int n = int.TryParse(dockId.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
            var xs = DockSideOf(dockId) == DockSide.north ? NORTH_DOCK_XS : DOCK_XS;
            return n - 1 >= 0 && n - 1 < xs.Length ? xs[n - 1] : 0;
        }

        /// <summary>What a door is called: "Dock 2", or at a hub's north wall "Inbound door 2".</summary>
        public static string DockName(int number, DockSide? side) => side == DockSide.north ? $"Inbound door {number}" : $"Dock {number}";

        public static string DockName(Dock d) => DockName(d.number, d.side);

        public static string DockName(DockDef d) => DockName(d.number, d.side);

        /// <summary>
        /// The docks a forklift is based at, for its panel: all of them at a site with three or fewer, else the west or
        /// the east half in turn (forklift `n`, from 1), sharing the middle dock.
        /// </summary>
        public static string ForkliftHomeZone(int docks, int n)
        {
            if (docks <= 1) return "Dock 1";
            if (docks <= 3) return $"Docks 1–{docks}";
            int half = (int)Math.Ceiling(docks / 2.0);
            return n % 2 != 0 ? $"Docks 1–{half}" : $"Docks {half}–{docks}";
        }

        /// <summary>The doors the forklifts work (the south wall's; a hub's inbound doors are conveyor doors).</summary>
        public static List<DockDef> ForkliftDocks(SiteLayout L)
        {
            var o = new List<DockDef>();
            foreach (var d in L.docks) if (d.side == DockSide.south) o.Add(d);
            return o;
        }
    }
}
