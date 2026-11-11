namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Stock control, the racking and the books' last pieces (round 5, "the simulation made more real", November 2026).
    /// Each table is a practice real distribution centres follow, with the source of its numbers; the sources are in
    /// briefs/sim-5/README.md. Units: game minutes and game hours unless a name says otherwise (Balance: one sim second is
    /// ten game seconds), dollars, shares (0..1). The game's calendar runs a game week to a month, so a year is 84 game days.
    ///
    /// The floor's pieces (goods-in counts, cycle counts, short shipments, the racking) run at every site, classic or real
    /// books, as round 4's routines do; the money pieces (the shrinkage allowance, corporation tax, the insurance excess)
    /// only in a career that keeps the real books (Config/Business). None runs while the guided first shift does. Every roll
    /// is a hash of the seed and what it is about, never the game's random stream.
    /// </summary>
    public static class StockControl
    {
        /// <summary>
        /// Goods in (receiving against the advice note: the supplier's despatch note or shipping notice says what each pallet
        /// holds). Now and then a pallet comes in a few cases short of it, or one or two over. A dock checker at the door counts
        /// each pallet as it comes off and notes any difference on the delivery note before signing (the over, short and
        /// damaged, OS&amp;D, report): the records are right and the shortfall is the supplier's to make good. With nobody
        /// checking, the forklift operator scans the label and signs for it unchecked, and the records keep the advice note's
        /// count until a count finds the difference. Mail and parcels come in cages the sorters scan, so only goods.
        /// </summary>
        public static class GOODS_IN
        {
            /// <summary>The share of goods pallets that come in short of their advice note, and by how much of their units.</summary>
            public const double shortChance = 0.06;
            public const double shortMin = 0.03;
            public const double shortMax = 0.10;
            /// <summary>The share that come in over (a case or two the supplier put on too many), and by up to how many units.</summary>
            public const double overChance = 0.02;
            public const int overMax = 3;
        }

        /// <summary>
        /// Customer returns (reverse logistics: a fulfilment warehouse holding a retailer's stock takes its customers'
        /// returns back, inspects and grades every item, puts the good ones back into stock and disposes of the rest, and
        /// charges the client for it; online retail sees a fifth or more of its sales come back, high street retail far
        /// less, and returns processing is billed per item, a few dollars each). Now and then a client's inbound delivery is
        /// a load of its customers' returns: at a site with a sorting area, the sorter grades each pallet at the scan, which
        /// takes `gradeFactor` times as long, a share of its units is unsellable and goes to the client's disposal, and the
        /// client pays `fee` a pallet graded. Goods only; the share of a client's deliveries that are returns by its line
        /// of business.
        /// </summary>
        public static class RETURNS
        {
            public const double retail = 0.08;
            public const double electronics = 0.06;
            public const double hardware = 0.04;
            public const double healthcare = 0.02;
            /// <summary>Grading a returned pallet takes this many times a scan.</summary>
            public const double gradeFactor = 2;
            /// <summary>What the client pays a pallet graded.</summary>
            public const double fee = 60;
            /// <summary>The share of a returned pallet's units that are unsellable, from and to.</summary>
            public const double scrapMin = 0.05;
            public const double scrapMax = 0.3;

            /// <summary>The share of a client's deliveries that are returns, by its line of business (0 for the rest).</summary>
            public static double Share(string category)
            {
                switch (category)
                {
                    case "Retail": return retail;
                    case "Electronics": return electronics;
                    case "Hardware": return hardware;
                    case "Healthcare": return healthcare;
                    default: return 0;
                }
            }
        }

        /// <summary>
        /// Cycle counts (perpetual inventory: the warehouse system counts a few locations at a time instead of shutting the
        /// site for a yearly stock take; fast movers, the A class, more often than slow ones). The system books a count in a
        /// quiet moment, when no job waits and a forklift stands free, of the rack pallet longest uncounted for its class: a
        /// forklift drives to it and scans it, and its records are put right. At most `perHour` an hour, so counting never
        /// takes a forklift a truck needs for long. Switched off per site in the Stock tab.
        /// </summary>
        public static class COUNT
        {
            /// <summary>Counts the system starts in a game hour at most.</summary>
            public const int perHour = 3;
            /// <summary>Game hours from a pallet's put-away or its last count until it is due a count, by class (A, B, C): a game day is several real ones, so the fast movers come round every few hours.</summary>
            public static readonly double[] dueHours = { 6, 12, 24 };
            /// <summary>A count's priority in the job list: behind every other job.</summary>
            public const double priority = 12;
            /// <summary>
            /// A location with a variance on record (the inventory mismatch card, left as it was) is recounted at once, as a
            /// warehouse system locks a location with a variance until it is counted: this priority (just behind a put-away), with
            /// no wait for a quiet moment. The pallet is not allocated to an order meanwhile.
            /// </summary>
            public const double flaggedPriority = 40;
        }

        /// <summary>
        /// Shipping short (order accuracy, the "in full" of on time and in full): a pallet whose records say more than it holds
        /// goes out as the records say, and the customer finds it short. Its client charges the missing units at their value
        /// and an administration fee a pallet (retailers' chargebacks for a short or wrong delivery run $25 to $100), and it
        /// is no perfect order. WERC's order picking accuracy: median about 99.3%, best in class 99.9%.
        /// </summary>
        public static class SHORT_SHIP
        {
            public const double feePerPallet = 40;
            public const double reputation = -0.25;
        }

        /// <summary>
        /// Stock record accuracy by location (WERC's "inventory count accuracy by location": the share of locations whose
        /// count matches the system): median about 98.4%, best in class 99.5% or better.
        /// </summary>
        public static class ACCURACY
        {
            public const double median = 0.984;
            public const double bestInClass = 0.995;
        }

        /// <summary>
        /// The shrinkage allowance (the real books only): the goods a warehouse holds are its clients', and a contract lets a
        /// small share of what it handles go missing (losses found at counts, net of what turns up) before the warehouse pays
        /// for it. Contracts cite 0.5 to 2% of the inventory's value a year; the game's floor loses stock far more often than a real one (an
        /// inventory mismatch card every few hours), so this is the generous end, a share of the value of the goods received for
        /// the client in the month. Settled at each month's end on the client's invoice, at the goods' value.
        /// </summary>
        public static class ALLOWANCE
        {
            public const double share = 0.015;
        }

        /// <summary>
        /// The racking (HSG76 and SEMA's code of practice): forklifts knock the uprights now and then, mostly unreported. Damage
        /// is graded green (within limits: recorded and watched), amber (repair within four weeks; the bay is not refilled
        /// meanwhile) or red (offload the bay at once and keep it out of use until it is repaired). The person responsible for
        /// racking safety walks the racks each morning (a game week is a month, so the weekly inspection comes round daily);
        /// a driver may report a knock at once. A red bay nobody knows about and still loaded may come down. A racking
        /// contractor repairs a bay at its next routine visit, or now for a call-out fee.
        /// </summary>
        public static class RACKING
        {
            /// <summary>The chance a forklift knocks the racking when it sets down or lifts a pallet at a rack position.</summary>
            public const double strikeChance = 0.003;
            /// <summary>The driver: rookie, skilled, expert; a lead foot drives faster, an eco driver gently.</summary>
            public static readonly double[] skill = { 1.5, 1, 0.6 };
            public const double leadFoot = 1.3;
            public const double ecoDriver = 0.8;
            /// <summary>A crew rushing for the pallet bonus, the small hours (02:00 to 05:00), and safety training.</summary>
            public const double bonus = 1.4;
            public const double smallHours = 1.25;
            public const double training = 0.6;
            /// <summary>The share of knocks that are green and amber (the rest red).</summary>
            public const double green = 0.55;
            public const double amber = 0.33;
            /// <summary>The chance the driver reports a knock at once (most go unreported), and with safety training.</summary>
            public const double reported = 0.4;
            public const double reportedTrained = 0.7;
            /// <summary>The morning rack walk (the clock hour), at the start of the day shift.</summary>
            public const double walkHour = 6.5;
            /// <summary>The routine repair: game hours to the contractor's next visit, and what a bay costs then.</summary>
            public const double routineHours = 20;
            public const double routineCost = 350;
            /// <summary>A call-out: game hours until it is repaired, and what it costs.</summary>
            public const double calloutHours = 2;
            public const double calloutCost = 900;
            /// <summary>The chance a game hour that a red bay nobody knows about, with pallets in it, comes down.</summary>
            public const double collapsePerHour = 0.01;
            /// <summary>A collapse: the rebuild (on top of the bay's repair), the hours it takes, and the reputation.</summary>
            public const double collapseCost = 2500;
            public const double collapseHours = 8;
            public const double collapseReputation = -4;
        }

        /// <summary>
        /// Corporation tax (the real books only; UK figures): the main rate on the year's taxable profit, which is the operating
        /// result before depreciation, less interest, less the investment made (full expensing: plant and machinery is deducted
        /// in full the year it is bought); a loss is carried forward against later profits. The tax is set aside each month
        /// as it closes and paid each quarter, as large companies pay by quarterly instalments.
        /// </summary>
        public static class TAX
        {
            public const double rate = 0.25;
            /// <summary>The calendar months (0-based) whose first day pays the quarter's tax: January, April, July, October.</summary>
            public static readonly int[] payMonths = { 0, 3, 6, 9 };
        }

        /// <summary>
        /// Insurance (the real books only): employer's liability pays an injured worker's claim and goods-in-custody cover a
        /// racking collapse's damage, above the policy's excess, which the company pays; the claim then loads the premium
        /// (Business.FACILITY: the accident record prices each month's premium, and a collapse counts as one).
        /// </summary>
        public static class INSURANCE
        {
            public const double excess = 500;
        }
    }
}
