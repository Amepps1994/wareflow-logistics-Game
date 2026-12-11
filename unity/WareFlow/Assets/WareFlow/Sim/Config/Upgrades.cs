using System;
using System.Collections.Generic;
using WareFlow.Sim.Layout;

namespace WareFlow.Sim.Config
{
    public enum UpgradeCategory { warehouse, fleet, staff, site }

    public sealed class UpgradeDef
    {
        public UpgradeId id;
        public string name;
        public UpgradeCategory category;
        /// <summary>What it does, in plain words.</summary>
        public string description;
        /// <summary>Short effect summary, the same at every site; `Sites.UpgradeEffectText` names the dock, rack face or charger a site actually gets.</summary>
        public Func<int, string> effect;
        public int maxLevel;
        public double baseCost;
        public double costStep;
        public int requiresLevel;
        /// <summary>The building size each level needs (the first entry is level 1's). A site from before warehouse sizes has every level.</summary>
        public int[] requiresSize;
        /// <summary>What each level costs, when it is not baseCost + costStep × level.</summary>
        public double[] levelCosts;
        /// <summary>What each level is called on the card, when the levels are stages rather than repeats.</summary>
        public string[] levelNames;
    }

    /// <summary>The upgrade catalogue (the original `config/upgrades.ts`).</summary>
    public static class Upgrades
    {
        static UpgradeDef U(UpgradeId id, string name, UpgradeCategory category, string description, Func<int, string> effect, int maxLevel, double baseCost, double costStep, int requiresLevel) =>
            new UpgradeDef { id = id, name = name, category = category, description = description, effect = effect, maxLevel = maxLevel, baseCost = baseCost, costStep = costStep, requiresLevel = requiresLevel };

        public static readonly List<UpgradeDef> UPGRADES = Build();

        static List<UpgradeDef> Build()
        {
            var office = Office.OFFICE_LEVELS;
            var carPark = CarPark.CAR_PARK_LEVELS;
            var rooms = Welfare.BREAKROOM_LEVELS;
            return new List<UpgradeDef>
            {
                U(UpgradeId.extraDock, "Additional loading dock", UpgradeCategory.warehouse,
                    "Cuts a new dock door into the warehouse wall with its own apron and staging lane.",
                    n => "Builds another loading dock", 2, 12000, 3000, 1),
                U(UpgradeId.inboundDock, "Additional inbound door", UpgradeCategory.warehouse,
                    "Cuts another conveyor door into the hub’s north wall, with its boom and a feeder onto the overhead line to the sort hall: one more delivery unloads at a time. Parcel hubs only.",
                    n => "Builds another inbound door with its conveyor", 3, 14000, 3000, 1),
                U(UpgradeId.expandedStorage, "Expanded storage", UpgradeCategory.warehouse,
                    "Installs another rack face inside the warehouse.",
                    n => "+1 rack face", 3, 9000, 2500, 1),
                U(UpgradeId.sortingArea, "Sorting area", UpgradeCategory.warehouse,
                    "Sort lanes and scan benches in the east hall, as a parcel hub has, and a conveyor from the dock nearest them: deliveries ride the conveyor from the door to the sort lanes (no forklift at that door), sorters scan, check and label every cage and pallet, and forklifts put them away by demand between jobs. The other docks go over to outbound. More conveyors can be fitted from a dock’s panel.",
                    n => "8 sort lanes and a conveyor; add sorters in the Staff tab", 1, 14000, 0, 1),
                U(UpgradeId.automatedSorting, "Automated sorting", UpgradeCategory.warehouse,
                    "Conveyor sortation and scan tunnels speed up every pick, drop and load; in a sorting area the sorters work twice as fast.",
                    n => "+15% pallet processing speed", 1, 15000, 0, 1),
                U(UpgradeId.improvedYard, "Improved yard", UpgradeCategory.warehouse,
                    "Resurfaced lanes, wider turns and an automatic gate barrier.",
                    n => "+20% vehicle movement speed, faster check-in", 1, 8000, 0, 1),
                U(UpgradeId.fastCharger, "Forklift charger", UpgradeCategory.warehouse,
                    "High-output chargers. At a site with two charging bays, the first level also adds a third.",
                    n => n == 1 ? "Charging +60%" : "Charging +60% more", 2, 6000, 4000, 1),
                U(UpgradeId.opsSoftware, "Operations software", UpgradeCategory.warehouse,
                    "The yard autopilot serves rush loads first and balances the doors by deadline, orders are picked from the stock nearest their door, and forklifts are dispatched by battery and deadline.",
                    n => "Better automatic assignment", 1, 10000, 0, 1),
                U(UpgradeId.coldRoom, "Cold room", UpgradeCategory.warehouse,
                    "An insulated chamber with 16 refrigerated pallet positions for frozen goods.",
                    n => "Stores cold-chain products", 1, 14000, 0, 3),
                U(UpgradeId.buyForklift, "Buy another forklift", UpgradeCategory.fleet,
                    "An electric counterbalance forklift with a trained operator.",
                    n => "+1 forklift (+$42/h running cost)", 6, 7500, 750, 1),
                U(UpgradeId.forkliftSpeed, "Forklift speed kit", UpgradeCategory.fleet,
                    "Drive controller tune and better tyres for every forklift.",
                    n => "+12% forklift speed", 2, 4000, 2000, 1),
                U(UpgradeId.forkliftBattery, "Forklift battery upgrade", UpgradeCategory.fleet,
                    "Lithium-ion packs for the whole fleet.",
                    n => "Batteries drain 35% slower", 1, 5000, 0, 1),
                U(UpgradeId.yardTractor, "Yard tractor", UpgradeCategory.fleet,
                    "YT-1, a terminal tractor. It waits beside the door a truck is heading for and guides it in.",
                    n => "Trucks reverse onto the dock 60% faster while YT-1 is beside the door", 1, 11000, 0, 2),
                U(UpgradeId.trainingCentre, "Training centre", UpgradeCategory.staff,
                    "A classroom and a practice lane on site. Staff learn faster on the job and training costs less; at the second level new hires arrive already skilled.",
                    n => n == 1 ? "Experience 50% faster, training 25% cheaper" : "New hires start Skilled", 2, 6000, 4000, 2),
                new UpgradeDef
                {
                    id = UpgradeId.siteOffice, name = "Site office", category = UpgradeCategory.site,
                    description = "Rent and fit out the office block by the car park, a floor at a time, with desks for an operations manager, logistics coordinators, accountants, IT technicians and account managers, who work there in view. Each does something for the whole business, and more once trained (Staff tab → Office).",
                    effect = n => $"{office[n - 1].name}: {office[n - 1].desks} desks, {office[n - 1].blurb}",
                    maxLevel = office.Count, baseCost = office[0].cost, costStep = 0, requiresLevel = 1,
                    requiresSize = office.ConvertAll(l => l.requiresSize).ToArray(),
                    levelCosts = office.ConvertAll(l => l.cost).ToArray(),
                    levelNames = office.ConvertAll(l => l.name).ToArray(),
                },
                new UpgradeDef
                {
                    id = UpgradeId.carPark, name = "Staff car park", category = UpgradeCategory.site,
                    description = $"Everyone drives in, and at a shift change two crews' cars are here at once. The {CarPark.CarParkCapacity(0)} bays by the office and the gatehouse fill up; whoever finds them full parks on the public road and walks in through the gate, later to their post and in nobody's good books.",
                    effect = n => $"{carPark[n - 1].name}: {CarPark.CarParkCapacity(n)} bays, {carPark[n - 1].blurb}",
                    maxLevel = carPark.Count, baseCost = carPark[0].cost, costStep = 0, requiresLevel = 1,
                    requiresSize = carPark.ConvertAll(l => l.requiresSize).ToArray(),
                    levelCosts = carPark.ConvertAll(l => l.cost).ToArray(),
                    levelNames = carPark.ConvertAll(l => l.name).ToArray(),
                },
                new UpgradeDef
                {
                    id = UpgradeId.breakroom, name = "Staff breakroom", category = UpgradeCategory.site,
                    description = $"The crews wait and take their breaks in a corner by the staff door, {Welfare.BREAK_SEATS[0]} seats round one table. A proper breakroom, then a welfare suite, gives them somewhere to sit and eat: staff welfare goes up, and with it the pace of everyone's work.",
                    effect = n => $"{rooms[n - 1].name}: {rooms[n - 1].seats} seats, {rooms[n - 1].blurb}",
                    maxLevel = rooms.Count, baseCost = rooms[0].cost, costStep = 0, requiresLevel = 1,
                    requiresSize = rooms.ConvertAll(l => l.requiresSize).ToArray(),
                    levelCosts = rooms.ConvertAll(l => l.cost).ToArray(),
                    levelNames = rooms.ConvertAll(l => l.name).ToArray(),
                },
                U(UpgradeId.pedestrianBarriers, "Pedestrian barriers", UpgradeCategory.site,
                    "Guard rails and marked walkways keep people on foot apart from the forklifts, in the warehouse and across the yard. Most of the close passes that count as near misses today happen behind a rail instead, so the site is safer and fewer of them can end in someone being hurt.",
                    n => $"Near misses {MathUtil.Round((1 - SAFETY.barriersNearMiss) * 100)}% rarer; safety score +{SAFETY.barriers}", 1, 4500, 0, 1),
                U(UpgradeId.safetyTraining, "Safety training", UpgradeCategory.site,
                    "Forklift and pedestrian safety training for every crew, with every new hire briefed: drivers slow and look at the crossings, walkers wait for them. A near miss is less than half as likely to end in an accident, with its claim, its lost reputation and someone off work for a day.",
                    n => $"Accidents {MathUtil.Round((1 - SAFETY.trainingAccident) * 100)}% rarer after a near miss; safety score +{SAFETY.training}", 1, 3000, 0, 1),
            };
        }

        public static readonly Dictionary<UpgradeId, UpgradeDef> UPGRADE_BY_ID = Index();

        static Dictionary<UpgradeId, UpgradeDef> Index()
        {
            var d = new Dictionary<UpgradeId, UpgradeDef>();
            foreach (var u in UPGRADES) d[u.id] = u;
            return d;
        }

        public static double UpgradeCost(UpgradeDef def, int currentLevel) =>
            def.levelCosts != null && currentLevel >= 0 && currentLevel < def.levelCosts.Length ? def.levelCosts[currentLevel] : def.baseCost + def.costStep * currentLevel;
    }
}
