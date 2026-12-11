using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    public sealed class TierDef
    {
        public int tier;
        public string label;
        /// <summary>Deliveries or orders per day (each direction): [least, most].</summary>
        public double[] perDay;
        public int[] pallets;
        public TruckKind[] truckKinds;
        /// <summary>Multiplier on the standard windows (below 1 is tighter).</summary>
        public double slack;
        /// <summary>Multiplier on the standard pay per pallet.</summary>
        public double value;
        public double expressShare;
        /// <summary>On-time share the clients expect over their last SLA.window shipments (a whole number of them: 0.8 is 8 of 10).</summary>
        public double sla;
    }

    public sealed class StarterDef
    {
        public string client;
        public string[] skus;
        public double inPerDay;
        public double outPerDay;
    }

    public sealed class StarterSet
    {
        public int tier;
        public int termDays;
        public StarterDef[] clients;
    }

    /// <summary>
    /// Client contracts (the original `config/contracts.ts`): offer sizes by tier, how often offers come, the service
    /// level clients expect, renewals, and each site's opening clients. Units: game minutes and days, dollars, trucks
    /// per day.
    /// </summary>
    public static class Contracts
    {
        /// <summary>Pay multiplier from reputation for new offers and spot work (0.85 at 0, 1.15 at 100).</summary>
        public static double PayForReputation(double reputation) => 0.85 + (reputation / 100) * 0.3;

        /// <summary>Mean pallets on a delivery.</summary>
        public static double InboundPallets(int[] pallets) => (pallets[0] + pallets[1]) / 2.0;

        /// <summary>Mean pallets on an order (orders run about a pallet smaller than deliveries, at least 2–3).</summary>
        public static double OutboundPallets(int[] pallets) => (Math.Max(2, pallets[0] - 1) + Math.Max(3, pallets[1] - 1)) / 2.0;

        /// <summary>
        /// Stock each client keeps on site: this many hours of its orders. Deliveries grow when its stock runs below
        /// that and shrink when it piles up (and are skipped above COVER_SKIP times it), so the racks neither empty nor fill.
        /// </summary>
        public const double COVER_HOURS = 8;

        /// <summary>A client skips a routine delivery while it holds this many times its target.</summary>
        public const double COVER_SKIP = 2;

        static TierDef T(int tier, string label, double[] perDay, int[] pallets, TruckKind[] kinds, double slack, double value, double expressShare, double sla) =>
            new TierDef { tier = tier, label = label, perDay = perDay, pallets = pallets, truckKinds = kinds, slack = slack, value = value, expressShare = expressShare, sla = sla };

        /// <summary>Offer tiers; the network level is the highest tier on offer.</summary>
        public static readonly List<TierDef> TIERS = new List<TierDef>
        {
            T(1, "Small", new double[] { 5, 9 }, new[] { 3, 7 }, new[] { TruckKind.van, TruckKind.box, TruckKind.box }, 1.15, 1, 0.16, 0.8),
            T(2, "Medium", new double[] { 7, 12 }, new[] { 4, 9 }, new[] { TruckKind.van, TruckKind.box, TruckKind.box, TruckKind.semi }, 1, 1.12, 0.2, 0.8),
            T(3, "Large", new double[] { 8, 14 }, new[] { 5, 11 }, new[] { TruckKind.box, TruckKind.box, TruckKind.semi }, 0.92, 1.25, 0.24, 0.8),
            T(4, "Major", new double[] { 10, 16 }, new[] { 6, 14 }, new[] { TruckKind.box, TruckKind.semi, TruckKind.semi }, 0.85, 1.4, 0.28, 0.8),
            // round 7, the national stage (Config/Levels): only at a distribution centre, from network level 5 and 8
            // (TopTier). Bigger and better paid again, on the windows major clients give, and in fuller artics rather than
            // more trucks: as many a day as a major client sends, so the yard sees no more traffic (the round 7 calibration's
            // first try, 12-20 trucks a day each way, jammed the Regional DC's yard with three such clients). A flagship
            // client expects nine in ten on time.
            T(5, "National", new double[] { 10, 15 }, new[] { 9, 16 }, new[] { TruckKind.box, TruckKind.semi, TruckKind.semi, TruckKind.semi }, 0.85, 1.55, 0.3, 0.8),
            T(6, "Flagship", new double[] { 10, 16 }, new[] { 12, 18 }, new[] { TruckKind.semi }, 0.85, 1.72, 0.32, 0.9),
        };

        public static TierDef TierDef(int tier) => TIERS[Math.Max(0, Math.Min(TIERS.Count - 1, tier - 1))];

        /// <summary>
        /// Network level that first offers national contracts (tier 5), and flagship ones (tier 6). Audit 2.10 (ECON-L9):
        /// flagship contracts came at level 8 and the fourth offer at level 9 until 2.10, which left level 9 thin; the two
        /// have swapped, so the largest contracts are what level 9 brings.
        /// </summary>
        public const int NATIONAL_LEVEL = 5;
        public const int FLAGSHIP_LEVEL = 9;

        /// <summary>
        /// The largest contract size class the network level offers (a building's size caps it again: Warehouse.SiteTier):
        /// the level itself up to major (4), national from NATIONAL_LEVEL and flagship from FLAGSHIP_LEVEL.
        /// </summary>
        public static int TopTier(int level) => level >= FLAGSHIP_LEVEL ? 6 : level >= NATIONAL_LEVEL ? 5 : Math.Max(1, Math.Min(4, level));

        /// <summary>Network level from which each site keeps four offers open instead of OFFERS.maxOpen (round 7; level 9 until audit 2.10, FLAGSHIP_LEVEL).</summary>
        public const int FOUR_OFFERS_LEVEL = 8;

        /// <summary>Offers a site keeps open at once at this network level.</summary>
        public static int MaxOpenOffers(int level) => level >= FOUR_OFFERS_LEVEL ? OFFERS.maxOpen + 1 : OFFERS.maxOpen;

        /// <summary>Standard terms before tier and client adjustments.</summary>
        public static class STANDARD
        {
            /// <summary>Game minutes to unload a delivery after its booked arrival.</summary>
            public const double unloadWindow = 75;
            /// <summary>Game minutes for an order's loaded truck to be out of the gate after its booked pickup (it leaves the dock EXIT_ALLOWANCE sooner).</summary>
            public const double loadWindow = 42;
            /// <summary>Windows grow with the load: this many game minutes more for each pallet over `basePallets`.</summary>
            public const double perPallet = 4;
            public const double basePallets = 4;
            /// <summary>Express orders get this share of the window, and pay this much more.</summary>
            public const double expressWindow = 0.75;
            public const double expressPay = 1.35;
            /// <summary>Rush orders (decision cards) get this share of their allowance.</summary>
            public const double rushWindow = 0.65;
            public const double rateIn = 48;
            public const double rateOut = 72;
        }

        public static class OFFERS
        {
            /// <summary>First offer this long after the start (game minutes), then one every so often while fewer than `maxOpen` are open.</summary>
            public const double firstAfter = 90;
            public static readonly double[] every = { 150, 270 };
            /// <summary>How long an offer stays open (game minutes).</summary>
            public static readonly double[] expires = { 300, 480 };
            public const int maxOpen = 3;
            /// <summary>Term length in days.</summary>
            public static readonly int[] termDays = { 2, 4 };
        }

        public static class SLA
        {
            /// <summary>Outcomes the client judges (the most recent ones).</summary>
            public const int window = 10;
            /// <summary>No judgement before this many outcomes.</summary>
            public const int minShipments = 8;
            /// <summary>Outcomes after a warning before a client still unhappy walks away.</summary>
            public const int grace = 8;
            /// <summary>A site's opening clients judge nothing in their first this many game minutes.</summary>
            public const double starterGrace = 720;
            /// <summary>Reputation lost when a client ends the contract over poor service, or when you cancel one.</summary>
            public const double terminatedRep = -6;
            public const double cancelledRep = -4;
            /// <summary>Cancelling costs this share of a day's expected revenue (at least the minimum).</summary>
            public const double cancelFeeDays = 0.5;
            public const double cancelFeeMin = 1000;
        }

        /// <summary>
        /// Clients remember how they were treated (Progress.clients, ContractSystem): each term seen out on target makes a
        /// client's new offers pay a little more, and a loyal client's renewals run longer; a client that walked away or
        /// was cancelled stays away for a while and pays less when it comes back.
        /// </summary>
        public static class STANDING
        {
            /// <summary>New offers pay this much more for each term on target, up to `loyalTerms` of them.</summary>
            public const double loyalPay = 0.02;
            public const int loyalTerms = 5;
            /// <summary>From this many terms on target the client is loyal: its renewals run a day longer, up to `longestTerm` days.</summary>
            public const int loyalFrom = 2;
            public const int longestTerm = 6;
            /// <summary>New offers pay this much less for each time the client was lost, up to `lostTimes` of them.</summary>
            public const double lostPay = 0.05;
            public const int lostTimes = 2;
            /// <summary>Game days a client stays away after walking out, and after the company cancelled it.</summary>
            public const double awayDaysWalked = 4;
            public const double awayDaysCancelled = 2;
        }

        /// <summary>
        /// Signing becomes a trade-off (the proposal's deeper-management item 10): an offer can be signed as it stands
        /// (the tier's service level), on strict terms (a higher on-time share for more pay) or on relaxed ones (a lower share
        /// for less). The express clients pay most for strict terms, the bulk clients least.
        /// </summary>
        public static class OFFER_TERMS
        {
            public const double strictSla = 0.9;
            public const double strictPay = 1.12;
            public const double strictPayExpress = 1.15;
            public const double strictPayBulk = 1.08;
            public const double relaxedSla = 0.7;
            public const double relaxedPay = 0.9;
        }

        /// <summary>
        /// One counter-offer an offer (ContractSystem.CounterOffer): the chance the client meets it grows with reputation and
        /// the client's record; what it meets, and how soon an offer whose client says no wants an answer.
        /// </summary>
        public static class COUNTER
        {
            /// <summary>The chance at 60 reputation with no record, and what each point of reputation over 60 adds (or under it takes).</summary>
            public const double baseChance = 0.35;
            public const double perReputation = 0.01;
            /// <summary>What each term on target adds, and each time the client was lost takes away.</summary>
            public const double perGoodTerm = 0.06;
            public const double perLost = 0.2;
            public const double minChance = 0.1;
            public const double maxChance = 0.85;
            /// <summary>Beyond the chance of a yes, this much more chance the client meets it half way.</summary>
            public const double halfChance = 0.25;
            /// <summary>The pay a yes adds, and a half way.</summary>
            public const double ask = 1.08;
            public const double half = 1.04;
            /// <summary>Game minutes left on an offer whose client says no (if it had more).</summary>
            public const double noAnswerMinutes = 60;
        }

        public static class RENEWAL
        {
            /// <summary>A client in good standing offers to renew this long before the term ends (game minutes).</summary>
            public const double lead = 240;
            /// <summary>
            /// Renewals ask for a little more work and pay a little more. Audit 2.10 (ECON-RUNAWAY): the pay was 1.04 until
            /// 2.10, and renewals chain without a cap (a client renewed four times paid 17 % more a pallet), so the
            /// company's cash ran away from level 6; a renewal now adds a per cent (a dollar a pallet or none, as the
            /// rates round), and the extra work is what grows the client's worth.
            /// </summary>
            public const double volume = 1.1;
            public const double pay = 1.01;
        }

        /// <summary>A newly signed client's first delivery comes in this many game minutes; its first order once some stock is in.</summary>
        public static readonly double[] FIRST_DELIVERY = { 12, 25 };
        public static readonly double[] FIRST_ORDER = { 150, 210 };

        /// <summary>
        /// Traffic over the day, relative to normal hours: the rush hours bring a quarter more trucks, the night much
        /// fewer. Clients book their stated trucks a day on average, so the rush hours run about 40% above the day's
        /// average (PEAK_LOAD): what the workload bars show.
        /// </summary>
        public static class TRAFFIC
        {
            public const double rush = 1.25;
            public const double night = 1 / 1.7;
            public static readonly double[][] rushHours = { new[] { 9.0, 11.5 }, new[] { 14.0, 16.5 } };
            /// <summary>Night from…to (wrapping midnight).</summary>
            public static readonly double[] nightHours = { 20, 6 };
        }

        /// <summary>Booking rate at an hour of the day (0–24), relative to normal hours.</summary>
        public static double RateAt(double hour)
        {
            foreach (var r in TRAFFIC.rushHours)
                if (hour >= r[0] && hour < r[1]) return TRAFFIC.rush;
            if (hour >= TRAFFIC.nightHours[0] || hour < TRAFFIC.nightHours[1]) return TRAFFIC.night;
            return 1;
        }

        /// <summary>The day's average of RateAt (so a contract books its stated trucks per day).</summary>
        public static readonly double RATE_MEAN = RateMean();

        static double RateMean()
        {
            double sum = 0;
            for (int i = 0; i < 24 * 4; i++) sum += RateAt(i / 4.0);
            return sum / (24 * 4);
        }

        /// <summary>Load in the rush hours relative to the day's average.</summary>
        public static readonly double PEAK_LOAD = TRAFFIC.rush / RATE_MEAN;

        /// <summary>
        /// Workload estimate (shown when weighing an offer). Forklift capacity grows a little less than the fleet: lanes
        /// and aisles take one forklift at a time. Calibrated against saturated runs of the simulation.
        /// </summary>
        public static class WORKLOAD
        {
            public const double movesPerHour = 14;
            public const double fleetExponent = 0.62;
            /// <summary>Pallet moves per outbound pallet (pick to the staging lane, then load).</summary>
            public const double outboundMoves = 1.6;
            /// <summary>Pallet moves per inbound pallet at a site with a sorting area (unload into a sort lane, then put away from it).</summary>
            public const double sortedInboundMoves = 2;
            /// <summary>Dock minutes per truck: manoeuvres plus time per pallet at the door (a conveyor door unloads far quicker: no forklift trips).</summary>
            public const double dockBase = 6;
            public const double dockPerPallet = 3.5;
            public const double conveyorPerPallet = 0.8;
            /// <summary>Door minutes per truck at a parcel hub, measured with the workload audit on the hub (docs/workload-forecast-calibration.md, section 8).</summary>
            public const double hubLoadBase = 7.5;
            public const double hubLoadPerPallet = 4.4;
            public const double hubUnloadBase = 9.5;
            /// <summary>Share of the day a dock can realistically be in use.</summary>
            public const double dockUsable = 0.8;
        }

        /// <summary>The door minutes an order takes at a site: a hub's loading doors are weighed by the hub's own measurement.</summary>
        public static double LoadMinutes(bool hub, double pallets) =>
            hub ? WORKLOAD.hubLoadBase + pallets * WORKLOAD.hubLoadPerPallet : WORKLOAD.dockBase + pallets * WORKLOAD.dockPerPallet;

        /// <summary>The door minutes a delivery takes at a site, at `perPallet` a pallet (by the share of conveyor doors): a hub's inbound door is held for the drive round too.</summary>
        public static double UnloadMinutes(bool hub, double pallets, double perPallet) => (hub ? WORKLOAD.hubUnloadBase : WORKLOAD.dockBase) + pallets * perPallet;

        /// <summary>
        /// The capacity forecast's figures for the limits the 1.12 estimate left out (systems/capacityForecast): how long
        /// a forklift stays in a one-forklift lane per visit (sim seconds, by job), how fast sorters scan, the energy a
        /// move takes. Measured in the simulation with the workload audit (docs/workload-forecast-calibration.md).
        /// </summary>
        public static class CAPACITY
        {
            /// <summary>Sim seconds in a game hour.</summary>
            public const double simSecondsPerHour = 360;
            /// <summary>Share of an hour a one-forklift lane can be in use.</summary>
            public const double laneUsable = 0.75;
            /// <summary>In the sorting area: dropping a delivery into a sort lane, and taking a sorted pallet out to the racks (14–21 s measured).</summary>
            public const double sortDropSeconds = 17;
            public const double sortTakeSeconds = 17;
            /// <summary>In a door's lane: per pallet unloaded, and per visit for an order, picked into staging and then loaded (12–16 s measured).</summary>
            public const double doorInSeconds = 14;
            public const double doorOutSeconds = 13.5;
            public const double doorOutVisits = 2;
            /// <summary>The busiest door against an even share.</summary>
            public const double doorSkew = 1.2;
            /// <summary>Pallets a sorter scans, checks and labels in a game hour, walking between the lanes included.</summary>
            public const double sorterPerHour = 60;
            /// <summary>A hub's sorter, who pushes each cage from the chute bank to a holding row as well (8.4 an hour measured in the grow career).</summary>
            public const double hubSorterPerHour = 9;
            /// <summary>Battery % a pallet move takes, driving there and back and the queueing on the way included (5–16 measured; 9 typical).</summary>
            public const double energyPerMove = 9;
            /// <summary>Share of an hour a charger is charging (the next forklift needs a moment to come in).</summary>
            public const double chargerUsable = 0.85;
            /// <summary>An estimate names the bottleneck over a modelled limit only when it is this much tighter (its figure is weighted by this).</summary>
            public const double estimateWeight = 0.9;
            /// <summary>Charging from this battery level or higher sends forklifts to the chargers often: a risk note.</summary>
            public const double highThreshold = 50;
        }

        static StarterDef S(string client, string[] skus, double inPerDay, double outPerDay) => new StarterDef { client = client, skus = skus, inPerDay = inPerDay, outPerDay = outPerDay };

        /// <summary>
        /// A new career's small unit at Southfield: two van clients for goods and the post (sacks of mail and parcels),
        /// sized so the two doors and two forklifts run at about half their rush-hour capacity.
        /// </summary>
        public static readonly StarterSet UNIT_STARTERS = new StarterSet
        {
            tier = 1,
            termDays = 3,
            clients = new[]
            {
                S("Northgate Retail", new[] { "WTR-24", "BX-M", "PLC-40" }, 8, 9),
                S("Metro Builders", new[] { "GLV-N", "HLM-Y", "TPE-48" }, 7, 8),
                S("Larkspur Post", new[] { "MAIL-B", "PCL-M" }, 5, 5),
            },
        };

        /// <summary>
        /// Each site's opening clients (tier-1 terms at Southfield, the site's own tier elsewhere), sized so a newly
        /// opened site runs at about three quarters of its rush-hour capacity.
        /// </summary>
        public static readonly Dictionary<string, StarterSet> STARTERS = new Dictionary<string, StarterSet>
        {
            ["southfield"] = new StarterSet
            {
                tier = 1, termDays = 3,
                clients = new[]
                {
                    S("Northgate Retail", new[] { "WTR-24", "BX-M", "PLC-40" }, 12, 13),
                    S("Metro Builders", new[] { "GLV-N", "HLM-Y", "TPE-48" }, 11, 12),
                },
            },
            ["riverside"] = new StarterSet
            {
                tier = 2, termDays = 3,
                clients = new[]
                {
                    S("Summit Electronics", new[] { "ELC-T", "BX-M" }, 9, 10),
                    S("Lakeview Hardware", new[] { "MCH-P", "TPE-48", "GLV-N" }, 8, 9),
                    S("Oakridge Market", new[] { "WTR-24", "TPE-48" }, 5, 5),
                },
            },
            ["eastport"] = new StarterSet
            {
                tier = 3, termDays = 3,
                clients = new[]
                {
                    S("Polar Farms", new[] { "PEA-F", "WTR-24" }, 9, 10),
                    S("Sunvale Grocers", new[] { "WTR-24", "BX-M", "PLC-40" }, 8, 9),
                },
            },
            ["regional"] = new StarterSet
            {
                tier = 4, termDays = 3,
                clients = new[]
                {
                    S("Chemco Solutions", new[] { "SLV-H", "PLC-40" }, 3, 3),
                    S("Kingsport Packaging", new[] { "BX-M", "TPE-48", "PLC-40" }, 5, 5),
                    S("Clearwater Clinic", new[] { "GLV-N", "HLM-Y" }, 4, 4),
                    S("Brightline Components", new[] { "ELC-T", "MCH-P" }, 3, 3),
                    S("Harbor & Co.", new[] { "PEA-F", "WTR-24" }, 3, 4),
                },
            },
        };
    }
}
