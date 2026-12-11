using System;
using System.Collections.Generic;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Config
{
    /// <summary>What a site's size is read from: its state (a save from before sizes has no `building`).</summary>
    public interface ISizedSite
    {
        string SiteId { get; }
        Dictionary<UpgradeId, int> Upgrades { get; }
        BuildingState Building { get; }
    }

    /// <summary>A stand-alone sized site (the "what if it grew" copies the size rules make).</summary>
    public sealed class SizedSite : ISizedSite
    {
        public string SiteId { get; set; }
        public Dictionary<UpgradeId, int> Upgrades { get; set; }
        public BuildingState Building { get; set; }

        public SizedSite(string siteId, Dictionary<UpgradeId, int> upgrades, BuildingState building)
        {
            SiteId = siteId;
            Upgrades = upgrades;
            Building = building;
        }
    }

    public sealed class SizeAdds
    {
        public int docks;
        public int rackFaces;
    }

    public sealed class HubSizeDef
    {
        public int maxDocks;
        public int maxInDocks;
        public int addsDocks;
        public int addsInDocks;
    }

    public sealed class SizeDef
    {
        public int size;
        public string name;
        /// <summary>The trucks its doors and yard take.</summary>
        public TruckKind[] trucks;
        /// <summary>The most docks and rack lines the building can hold at this size, upgrades included.</summary>
        public int maxDocks;
        public int maxRackFaces;
        /// <summary>The largest contract size class offered here (the network level caps it as well).</summary>
        public int maxTier;
        /// <summary>
        /// Running the building (lights, heat, rent), dollars per game hour. Audit 2.10 (ECON-RUNAWAY): a warehouse cost $27
        /// and a distribution centre $38 until 2.10, a peppercorn beside what they earn; the small unit's is unchanged, so
        /// the first days play as before. The real business's building costs keep the old figures (Business.FACILITY.perHour).
        /// </summary>
        public double facilityPerHour;
        /// <summary>Running each forklift here, dollars per game hour (audit 2.10: $14 at every size until then; a distribution centre's is ECONOMY.forkliftPerHour).</summary>
        public double forkliftPerHour;
        /// <summary>Growing into this size: what it builds on top of the last size.</summary>
        public SizeAdds adds;
        /// <summary>The parcel hub at this size (layout HUB): the most outbound and inbound doors it holds, and what growing into it builds of each.</summary>
        public HubSizeDef hub;
        public int requiresLevel;
        public double requiresReputation;
        public double cost;
        /// <summary>One line on what the size means for the player.</summary>
        public string blurb;
    }

    /// <summary>
    /// Warehouse sizes (the original `config/warehouse.ts`). A new career starts in a small unit at Southfield whose
    /// doors only take vans. Growing the building adds a dock and rack lines and lets bigger trucks in: lorries at
    /// Warehouse size, artics at Distribution centre size. A site saved before sizes existed has no `building` record:
    /// it keeps the fixtures it was built with, takes every kind of truck and counts as a distribution centre.
    /// </summary>
    public static class Warehouse
    {
        public static readonly List<SizeDef> SIZES = new List<SizeDef>
        {
            new SizeDef
            {
                size = 1, name = "Small unit", trucks = new[] { TruckKind.van }, maxDocks = 2, maxRackFaces = 4, maxTier = 1, facilityPerHour = 16, forkliftPerHour = 14,
                adds = new SizeAdds { docks = 0, rackFaces = 0 }, hub = new HubSizeDef { maxDocks = 2, maxInDocks = 1, addsDocks = 0, addsInDocks = 0 },
                requiresLevel = 1, requiresReputation = 0, cost = 0,
                blurb = "Two van doors and a few rack lines: small clients, small loads.",
            },
            new SizeDef
            {
                size = 2, name = "Warehouse", trucks = new[] { TruckKind.van, TruckKind.box }, maxDocks = 4, maxRackFaces = 6, maxTier = 2, facilityPerHour = 60, forkliftPerHour = 14,
                adds = new SizeAdds { docks = 1, rackFaces = 2 }, hub = new HubSizeDef { maxDocks = 4, maxInDocks = 2, addsDocks = 1, addsInDocks = 1 },
                requiresLevel = 2, requiresReputation = 65, cost = 24000,
                blurb = "Lorry-height doors, a third dock and two more rack lines. Medium contracts come to a warehouse.",
            },
            new SizeDef
            {
                size = 3, name = "Distribution centre", trucks = new[] { TruckKind.van, TruckKind.box, TruckKind.semi }, maxDocks = 5, maxRackFaces = 8, maxTier = 6, facilityPerHour = 140, forkliftPerHour = ECONOMY.forkliftPerHour,
                adds = new SizeAdds { docks = 1, rackFaces = 1 }, hub = new HubSizeDef { maxDocks = 5, maxInDocks = 4, addsDocks = 1, addsInDocks = 1 },
                requiresLevel = 3, requiresReputation = 75, cost = 48000,
                blurb = "A yard and doors built for artics, another dock and rack line. Large and major contracts come to a distribution centre.",
            },
        };

        public const int MAX_SIZE = 3;

        public static readonly TruckKind[] ALL_TRUCKS = { TruckKind.van, TruckKind.box, TruckKind.semi };

        public static SizeDef SizeDef(double size) => SIZES[Math.Max(0, Math.Min(SIZES.Count - 1, (int)MathUtil.Round(size) - 1))];

        public static bool IsWarehouseSize(object v) => v is int i && (i == 1 || i == 2 || i == 3) || v is long l && (l == 1 || l == 2 || l == 3) || v is double d && (d == 1 || d == 2 || d == 3);

        /// <summary>The site's size; a site from before sizes counts as a distribution centre.</summary>
        public static int SiteSize(ISizedSite s) => s.Building != null ? s.Building.size : MAX_SIZE;

        /// <summary>Is the site a parcel hub (inbound conveyor doors in the north wall, the vans loading at the south wall)? A site from before the hub is not.</summary>
        public static bool IsHub(ISizedSite s) => s.Building?.hub == true;

        /// <summary>The trucks a site takes.</summary>
        public static TruckKind[] SiteTrucks(ISizedSite s) => s.Building != null ? SizeDef(s.Building.size).trucks : ALL_TRUCKS;

        /// <summary>
        /// The largest contract size class a site is offered at this network level (Contracts.TopTier: national and flagship
        /// from levels 5 and 8, round 7, at a distribution centre or a site from before sizes).
        /// </summary>
        public static int SiteTier(ISizedSite s, int level) => Math.Max(1, Math.Min(Contracts.TopTier(level), s.Building != null ? SizeDef(s.Building.size).maxTier : Contracts.TIERS.Count));

        /// <summary>The next size up, or null at the largest (and for a site from before sizes).</summary>
        public static SizeDef NextSize(ISizedSite s)
        {
            if (s.Building == null || s.Building.size >= MAX_SIZE) return null;
            return SizeDef(s.Building.size + 1);
        }

        /// <summary>Why the site's building cannot grow to its next size now (cash aside), in the words used everywhere else; null when it can.</summary>
        public static string GrowBlocker(ISizedSite s, int level, double reputation)
        {
            if (s.Building == null) return "This site was built before warehouse sizes: it already takes every truck.";
            var next = NextSize(s);
            if (next == null) return "Already a distribution centre, the largest size.";
            return Blockers.LevelBlocker(level, next.requiresLevel) ?? Blockers.ReputationBlocker(reputation, next.requiresReputation);
        }

        /// <summary>Dollars per game hour to run the building.</summary>
        public static double FacilityPerHour(ISizedSite s, double legacy) => s.Building != null ? SizeDef(s.Building.size).facilityPerHour : legacy;

        /// <summary>Dollars per game hour to run each forklift at the site: its size's figure, or ECONOMY.forkliftPerHour for a site from before sizes (a distribution centre).</summary>
        public static double ForkliftPerHour(ISizedSite s) => s.Building != null ? SizeDef(s.Building.size).forkliftPerHour : ECONOMY.forkliftPerHour;

        /// <summary>The largest load (pallets) any truck the site takes can carry.</summary>
        public static int MaxLoad(IList<TruckKind> kinds)
        {
            int most = int.MinValue;
            foreach (var k in kinds) most = Math.Max(most, Vehicles.TRUCK_SPECS[k].capacity[1]);
            return most;
        }

        /// <summary>
        /// A client's truck kinds and load sizes, cut down to what the site takes: kinds it cannot take are dropped (the
        /// largest it does take stands in when none is left) and loads no bigger than its largest truck carries.
        /// </summary>
        public static (List<TruckKind> truckKinds, int[] pallets) FitToSite(IList<TruckKind> kinds, int[] pallets, IList<TruckKind> allowed)
        {
            var fit = new List<TruckKind>();
            foreach (var k in kinds) if (allowed.Contains(k)) fit.Add(k);
            if (fit.Count == 0)
            {
                var biggest = TruckKind.van;
                int best = int.MinValue;
                foreach (var k in allowed)
                {
                    int cap = Vehicles.TRUCK_SPECS[k].capacity[1];
                    if (cap > best)
                    {
                        best = cap;
                        biggest = k;
                    }
                }
                fit.Add(biggest);
            }
            int most = MaxLoad(fit);
            int hi = Math.Min(pallets[1], most);
            int lo = Math.Min(pallets[0], hi);
            return (fit, new[] { lo, hi });
        }

        /// <summary>The trucks a site takes, in words: "vans and lorries".</summary>
        public static string SizeNames(IList<TruckKind> kinds)
        {
            var names = new List<string>();
            foreach (var k in kinds) names.Add(TRUCK_KIND_NAME[k].many);
            if (names.Count > 1) return string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
            return names.Count > 0 ? names[0] : "";
        }

        public sealed class KindName
        {
            public string one;
            public string many;
        }

        /// <summary>What the game calls each kind of truck (one, many).</summary>
        public static readonly Dictionary<TruckKind, KindName> TRUCK_KIND_NAME = new Dictionary<TruckKind, KindName>
        {
            [TruckKind.van] = new KindName { one = "Van", many = "vans" },
            [TruckKind.box] = new KindName { one = "Lorry", many = "lorries" },
            [TruckKind.semi] = new KindName { one = "Artic", many = "artics" },
        };

        /// <summary>The state of a fresh building under the size rules.</summary>
        public static BuildingState NewBuilding(int size) => new BuildingState { size = size, expansions = 0 };

        /// <summary>A new career's or a newly opened site's building: a parcel hub with its sort hall and conveyors built in.</summary>
        public static BuildingState NewHubBuilding(int size) => new BuildingState { size = size, expansions = 0, sorting = true, hub = true };
    }
}
