using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    public enum Scenery { city, river, harbour, interstate }

    public sealed class SiteFixtures
    {
        /// <summary>Dock doors in the south wall (at a parcel hub, the outbound doors).</summary>
        public int docks;
        public int rackFaces;
        public int chargers;
        public bool coldRoom;
        /// <summary>Sort lanes in the east hall (the sorting area: bought as an upgrade, or built in with a building put up since it came).</summary>
        public bool sortingArea;
        /// <summary>A parcel hub (layout HUB): its layout, with this many inbound conveyor doors in the north wall.</summary>
        public bool hub;
        public int inDocks;

        public SiteFixtures Copy() => (SiteFixtures)MemberwiseClone();
    }

    public sealed class HubStart
    {
        public int docks;
        public int inDocks;
    }

    public sealed class SiteCounters
    {
        public int truck;
        public int shipment;
        public int pallet;
        public int lot;
    }

    public sealed class SiteDef
    {
        public string id;
        public string code;
        public string name;
        public string @short;
        public string address;
        /// <summary>Network level needed to open the site.</summary>
        public int unlockLevel;
        /// <summary>Company reputation needed to open it (Southfield's is the career's start).</summary>
        public double minReputation;
        /// <summary>One-off cost of opening it (lease, fit-out, hiring).</summary>
        public double openCost;
        /// <summary>Its size and fixtures when it opens (a new career starts Southfield as a small unit).</summary>
        public int size;
        public SiteFixtures start;
        /// <summary>Opened as a parcel hub (every new career and newly opened site): its outbound and inbound doors on opening day.</summary>
        public HubStart hubStart;
        /// <summary>The fixtures it had before warehouse sizes: a site saved then (no `building` record) keeps them.</summary>
        public SiteFixtures fixtures;
        public int forklifts;
        /// <summary>Units per SKU in the racks on opening day.</summary>
        public Dictionary<string, int> stock;
        /// <summary>Weight per SKU for what this site's customers order and suppliers send (default 1).</summary>
        public Dictionary<string, double> demand;
        /// <summary>Multiplier on the time between contracts (below 1 is busier).</summary>
        public double volume;
        public Scenery scenery;
        /// <summary>One line for the site menu.</summary>
        public string pitch;
        /// <summary>Id ranges, so trucks and shipments read differently at each site.</summary>
        public SiteCounters counters;
    }

    public sealed class SizedBase
    {
        public int docks;
        public int rackFaces;
        public int inDocks;
    }

    /// <summary>
    /// The WareFlow network (the original `config/sites.ts`): four sites on the same site plan, each with its own
    /// starting fixtures, fleet, stock, customer mix, traffic and scenery. Upgrades add to a site's fixtures up to
    /// what the building can hold at its size (config/warehouse), and at most 5 docks, 8 rack lines, 3 chargers and
    /// one cold room.
    /// </summary>
    public static class Sites
    {
        public const string Southfield = "southfield";
        public const string Riverside = "riverside";
        public const string Eastport = "eastport";
        public const string Regional = "regional";

        /// <summary>What the building can hold, whatever is bought (`inDocks`: a parcel hub's inbound doors in the north wall).</summary>
        public static class FIXTURE_LIMITS
        {
            public const int docks = 5;
            public const int rackFaces = 8;
            public const int chargers = 3;
            public const int inDocks = 4;
        }

        static SiteFixtures F(int docks, int rackFaces, int chargers, bool coldRoom) => new SiteFixtures { docks = docks, rackFaces = rackFaces, chargers = chargers, coldRoom = coldRoom };

        public static readonly List<SiteDef> SITES = new List<SiteDef>
        {
            new SiteDef
            {
                id = Southfield, code = "WH-01", name = "Southfield Distribution Center", @short = "Southfield DC", address = "2200 Southfield Ave",
                unlockLevel = 1, minReputation = 0, openCost = 0, size = 1,
                start = F(2, 3, 2, false), hubStart = new HubStart { docks = 2, inDocks = 1 }, fixtures = F(3, 5, 2, false), forklifts = 2,
                stock = new Dictionary<string, int> { ["BX-M"] = 240, ["WTR-24"] = 260, ["GLV-N"] = 320, ["PLC-40"] = 120, ["TPE-48"] = 288, ["HLM-Y"] = 48, ["MAIL-B"] = 72, ["PCL-M"] = 120 },
                demand = new Dictionary<string, double>(),
                volume = 1, scenery = Scenery.city,
                pitch = "Where the company started: a small van unit for packaging, drinks, safety gear and the post.",
                counters = new SiteCounters { truck = 2490, shipment = 78466, pallet = 1000, lot = 870 },
            },
            new SiteDef
            {
                id = Riverside, code = "WH-02", name = "Riverside Hub", @short = "Riverside Hub", address = "12 Riverside Dr",
                unlockLevel = 2, minReputation = 65, openCost = 30000, size = 2,
                start = F(4, 6, 2, false), hubStart = new HubStart { docks = 3, inDocks = 2 }, fixtures = F(4, 6, 2, false), forklifts = 3,
                stock = new Dictionary<string, int> { ["ELC-T"] = 192, ["MCH-P"] = 96, ["BX-M"] = 300, ["TPE-48"] = 576, ["GLV-N"] = 240, ["WTR-24"] = 208 },
                demand = new Dictionary<string, double> { ["ELC-T"] = 2.6, ["MCH-P"] = 2.6, ["TPE-48"] = 1.2, ["BX-M"] = 0.8, ["WTR-24"] = 0.6, ["GLV-N"] = 0.6, ["PLC-40"] = 0.6, ["HLM-Y"] = 0.6 },
                volume = 0.9, scenery = Scenery.river,
                pitch = "A quayside warehouse for electronics and machine parts: vans and lorries, four docks, six rack lines, three forklifts.",
                counters = new SiteCounters { truck = 5100, shipment = 81200, pallet = 20000, lot = 3100 },
            },
            new SiteDef
            {
                id = Eastport, code = "WH-03", name = "Eastport Cold Chain", @short = "Eastport", address = "7 Harbor Way",
                unlockLevel = 3, minReputation = 75, openCost = 45000, size = 3,
                start = F(4, 6, 3, true), hubStart = new HubStart { docks = 4, inDocks = 3 }, fixtures = F(3, 5, 3, true), forklifts = 3,
                stock = new Dictionary<string, int> { ["PEA-F"] = 600, ["WTR-24"] = 364, ["BX-M"] = 240, ["PLC-40"] = 160 },
                demand = new Dictionary<string, double> { ["PEA-F"] = 3, ["WTR-24"] = 1.6, ["BX-M"] = 0.6, ["PLC-40"] = 0.6, ["GLV-N"] = 0.5, ["TPE-48"] = 0.5, ["HLM-Y"] = 0.4, ["ELC-T"] = 0.4, ["MCH-P"] = 0.3 },
                volume = 0.95, scenery = Scenery.harbour,
                pitch = "A harbour distribution centre with a 16-position cold room for frozen food: artics welcome, four docks, three chargers.",
                counters = new SiteCounters { truck = 7300, shipment = 84500, pallet = 40000, lot = 5200 },
            },
            new SiteDef
            {
                id = Regional, code = "WH-04", name = "Regional Distribution Center", @short = "Regional DC", address = "480 Interstate Blvd",
                unlockLevel = 4, minReputation = 82, openCost = 70000, size = 3,
                start = F(5, 8, 3, true), hubStart = new HubStart { docks = 5, inDocks = 4 }, fixtures = F(5, 8, 3, true), forklifts = 4,
                stock = new Dictionary<string, int>
                {
                    ["BX-M"] = 480, ["WTR-24"] = 416, ["GLV-N"] = 400, ["PLC-40"] = 240, ["TPE-48"] = 576, ["HLM-Y"] = 192, ["ELC-T"] = 144, ["MCH-P"] = 72, ["PEA-F"] = 360, ["SLV-H"] = 108,
                },
                demand = new Dictionary<string, double> { ["SLV-H"] = 2 },
                volume = 0.72, scenery = Scenery.interstate,
                pitch = "The biggest distribution centre on the network: five docks, eight rack lines, a cold room and hazardous goods.",
                counters = new SiteCounters { truck = 9400, shipment = 88800, pallet = 60000, lot = 7400 },
            },
        };

        public static readonly Dictionary<string, SiteDef> SITE_BY_ID = Index();

        static Dictionary<string, SiteDef> Index()
        {
            var d = new Dictionary<string, SiteDef>();
            foreach (var s in SITES) d[s.id] = s;
            return d;
        }

        public static SiteDef SiteDef(string id) => id != null && SITE_BY_ID.TryGetValue(id, out var s) ? s : SITES[0];

        public static bool IsSiteId(string id) => id != null && SITE_BY_ID.ContainsKey(id);

        /// <summary>
        /// The docks and rack lines a site's building has at a size before upgrades: what it opened with, plus what each
        /// growth built. At a parcel hub the doors are counted per wall (`inDocks`: the inbound conveyor doors).
        /// </summary>
        public static SizedBase SizedBase(string siteId, int size, bool hub = false)
        {
            var def = SiteDef(siteId);
            int docks = hub ? def.hubStart.docks : def.start.docks;
            int inDocks = hub ? def.hubStart.inDocks : 0;
            int rackFaces = def.start.rackFaces;
            foreach (var k in Warehouse.SIZES)
            {
                if (k.size <= def.size || k.size > size) continue;
                docks += hub ? k.hub.addsDocks : k.adds.docks;
                inDocks += hub ? k.hub.addsInDocks : 0;
                rackFaces += k.adds.rackFaces;
            }
            var cap = Warehouse.SizeDef(size);
            return new SizedBase
            {
                docks = Math.Min(hub ? cap.hub.maxDocks : cap.maxDocks, docks),
                rackFaces = Math.Min(cap.maxRackFaces, rackFaces),
                inDocks = hub ? Math.Min(cap.hub.maxInDocks, inDocks) : 0,
            };
        }

        /// <summary>The most docks (per wall) and rack lines a site can have now, upgrades included.</summary>
        static SizedBase Caps(ISizedSite s)
        {
            if (s.Building == null) return new SizedBase { docks = FIXTURE_LIMITS.docks, rackFaces = FIXTURE_LIMITS.rackFaces, inDocks = 0 };
            var def = Warehouse.SizeDef(s.Building.size);
            bool hub = Warehouse.IsHub(s);
            return new SizedBase
            {
                docks = Math.Min(FIXTURE_LIMITS.docks, hub ? def.hub.maxDocks : def.maxDocks),
                rackFaces = Math.Min(FIXTURE_LIMITS.rackFaces, def.maxRackFaces),
                inDocks = hub ? Math.Min(FIXTURE_LIMITS.inDocks, def.hub.maxInDocks) : 0,
            };
        }

        /// <summary>
        /// Docks, rack lines, chargers, cold room and sorting area before upgrades: the building's size, or (from before
        /// sizes) what the site opened with. A parcel hub has its inbound doors in the north wall as well.
        /// </summary>
        public static SiteFixtures BaseFixtures(ISizedSite s)
        {
            var def = SiteDef(s.SiteId);
            if (s.Building == null) return def.fixtures;
            bool hub = Warehouse.IsHub(s);
            var b = SizedBase(s.SiteId, s.Building.size, hub);
            var o = new SiteFixtures { docks = b.docks, rackFaces = b.rackFaces, chargers = def.start.chargers, coldRoom = def.start.coldRoom, sortingArea = s.Building.sorting == true };
            if (hub)
            {
                o.hub = true;
                o.inDocks = b.inDocks;
            }
            return o;
        }

        /// <summary>Fixtures in place at a site once its size and upgrades are counted.</summary>
        public static SiteFixtures EffectiveFixtures(ISizedSite s)
        {
            var b = BaseFixtures(s);
            var cap = Caps(s);
            var u = s.Upgrades;
            var o = new SiteFixtures
            {
                docks = Math.Min(cap.docks, b.docks + u.Get(UpgradeId.extraDock)),
                rackFaces = Math.Min(cap.rackFaces, b.rackFaces + u.Get(UpgradeId.expandedStorage)),
                chargers = Math.Min(FIXTURE_LIMITS.chargers, Math.Max(b.chargers, u.Get(UpgradeId.fastCharger) > 0 ? 3 : 2)),
                coldRoom = b.coldRoom || u.Get(UpgradeId.coldRoom) > 0,
                sortingArea = b.sortingArea || u.Get(UpgradeId.sortingArea) > 0,
            };
            if (b.hub)
            {
                o.hub = true;
                o.inDocks = Math.Min(cap.inDocks, b.inDocks + u.Get(UpgradeId.inboundDock));
            }
            return o;
        }

        /// <summary>
        /// How many levels of an upgrade a site can take at its size: fixtures it already has use up the room for docks
        /// and racks, and a staged upgrade (the site office, say) only reaches the levels its building size allows.
        /// </summary>
        public static int UpgradeLimit(UpgradeDef def, ISizedSite s)
        {
            var b = BaseFixtures(s);
            var cap = Caps(s);
            switch (def.id)
            {
                case UpgradeId.extraDock:
                    return Math.Max(0, Math.Min(def.maxLevel, cap.docks - b.docks));
                case UpgradeId.inboundDock:
                    return b.hub ? Math.Max(0, Math.Min(def.maxLevel, cap.inDocks - b.inDocks)) : 0;
                case UpgradeId.expandedStorage:
                    return Math.Max(0, Math.Min(def.maxLevel, cap.rackFaces - b.rackFaces));
                case UpgradeId.coldRoom:
                    return b.coldRoom ? 0 : def.maxLevel;
                case UpgradeId.sortingArea:
                    return b.sortingArea ? 0 : def.maxLevel;
                default:
                {
                    if (def.requiresSize == null) return def.maxLevel;
                    int size = Warehouse.SiteSize(s);
                    int n = 0;
                    foreach (var k in def.requiresSize) if (k <= size) n++;
                    return Math.Min(def.maxLevel, n);
                }
            }
        }

        static SizedSite Grown(ISizedSite s)
        {
            var b = s.Building;
            return new SizedSite(s.SiteId, s.Upgrades, new BuildingState { size = Warehouse.MAX_SIZE, expansions = b.expansions, sorting = b.sorting, hub = b.hub });
        }

        /// <summary>
        /// The building has no room for (more of) this upgrade at its size, but growing would: room to buy more docks or
        /// rack lines (or the ones the growth itself builds), or the next stage of a staged upgrade.
        /// </summary>
        public static bool NeedsBiggerSize(UpgradeDef def, ISizedSite s)
        {
            if (s.Building == null || s.Building.size >= Warehouse.MAX_SIZE) return false;
            if (s.Upgrades.Get(def.id) < UpgradeLimit(def, s)) return false;
            var bigger = Grown(s);
            if (def.requiresSize != null) return UpgradeLimit(def, bigger) > UpgradeLimit(def, s);
            if (def.id != UpgradeId.extraDock && def.id != UpgradeId.inboundDock && def.id != UpgradeId.expandedStorage) return false;
            var now = EffectiveFixtures(s);
            var grown = EffectiveFixtures(bigger);
            if (def.id == UpgradeId.inboundDock) return grown.inDocks > now.inDocks;
            return def.id == UpgradeId.extraDock ? grown.docks > now.docks : grown.rackFaces > now.rackFaces;
        }

        /// <summary>The size a staged upgrade's next level needs, when the site is smaller than that; null otherwise.</summary>
        public static SizeDef SizeForNextLevel(UpgradeDef def, ISizedSite s)
        {
            int lvl = s.Upgrades.Get(def.id);
            if (def.requiresSize == null || lvl < 0 || lvl >= def.requiresSize.Length) return null;
            int need = def.requiresSize[lvl];
            return need > Warehouse.SiteSize(s) ? Warehouse.SizeDef(need) : null;
        }

        /// <summary>Whether a site can still buy another level of an upgrade.</summary>
        public static bool CanBuyUpgrade(ISizedSite s, UpgradeId id) => s.Upgrades.Get(id) < UpgradeLimit(Upgrades.UPGRADE_BY_ID[id], s);

        /// <summary>
        /// The card's effect line for the next level at a site. Docks, rack faces and chargers are named from what the
        /// building already has: Riverside's first extra dock is Dock 5, and a site with three chargers gets no "third charger".
        /// </summary>
        public static string UpgradeEffectText(UpgradeDef def, int nextLevel, ISizedSite s)
        {
            var b = BaseFixtures(s);
            switch (def.id)
            {
                case UpgradeId.extraDock:
                    return b.hub ? $"Builds Dock {b.docks + nextLevel}, an outbound door in the south wall" : $"Builds Dock {b.docks + nextLevel}";
                case UpgradeId.inboundDock:
                    return $"Builds Inbound door {b.inDocks + nextLevel} in the north wall, with its conveyor";
                case UpgradeId.expandedStorage:
                    return $"+{MathUtil.Round(100.0 / (b.rackFaces + nextLevel - 1))}% warehouse capacity";
                case UpgradeId.fastCharger:
                    return nextLevel == 1 && b.chargers < FIXTURE_LIMITS.chargers ? "Charging +60% and a third charger" : def.effect(nextLevel);
                default:
                    return def.effect(nextLevel);
            }
        }

        /// <summary>Customer/supplier weight of a SKU at a site.</summary>
        public static double DemandWeight(string siteId, string sku) => SiteDef(siteId).demand.TryGetValue(sku, out var w) ? w : 1;
    }
}
