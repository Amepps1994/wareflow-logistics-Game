namespace WareFlow.Sim.Config
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 8: gameplay feature enhancements: more work to choose, and somewhere to put the stock when the racks are full.
    // Each is the player's choice: a site that never switches spot work on and never sends a pallet to the overflow store
    // plays and saves exactly as before, and nothing here draws from the game's random stream.
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Spot work (Systems/SpotWork), the Contracts tab's choice. Besides their contracts, 3PLs take one-off work at short
    /// notice: a client's urgent extra order, a few more pallets on an order before its truck comes, a load to take in and
    /// send on the same day, pallets to keep for a day or two. Brokers and clients ring round the warehouses with spare
    /// room and doors; the ones who say yes are paid over the contract rates for it. With spot work on, a site is offered
    /// such a job every so often (about one every `slotMinutes`, open for a while), and the player takes it or leaves it.
    /// Taken, it books its trucks at their times and pays as the work is done; done late, it costs as any late work does.
    /// The quiet hours have the most room, so night work pays more.
    /// </summary>
    public static class SPOT
    {
        /// <summary>Game minutes between the moments a new offer may come in, and the chance that one does.</summary>
        public const double slotMinutes = 100;
        public const double offerChance = 0.65;
        /// <summary>Open offers at once; a further one waits for a slot after one goes.</summary>
        public const int maxOpen = 3;
        /// <summary>How often each kind comes up: urgent order, add-on, through load, storage (in SpotKind's order).</summary>
        public static readonly double[] kindWeights = { 0.25, 0.25, 0.3, 0.2 };

        /// <summary>Urgent order: pallets (as many as are free, within this), the truck due this many game minutes after the offer comes, and the offer closing this long before it.</summary>
        public static readonly int[] urgentPallets = { 2, 5 };
        public static readonly double[] urgentDueMinutes = { 55, 75 };
        public const double urgentCloseBefore = 25;
        /// <summary>What an urgent order pays over the client's express rate.</summary>
        public const double urgentPay = 1.35;

        /// <summary>Add-on: pallets added to a client's order with nothing aboard its truck yet, at this much over its rate, offered for this long.</summary>
        public static readonly int[] addOnPallets = { 1, 3 };
        public const double addOnPay = 1.3;
        public const double addOnOpenMinutes = 40;
        /// <summary>The order must still have this many game minutes to its leave-by time for its client to ask, and to say yes.</summary>
        public const double addOnLeaveMinutes = 35;

        /// <summary>Through load: pallets in, arriving this long after the offer comes, and out again this long after that.</summary>
        public static readonly int[] throughPallets = { 4, 10 };
        public static readonly double[] throughInMinutes = { 95, 130 };
        public static readonly double[] throughStayMinutes = { 90, 150 };
        /// <summary>What a through load pays over the spot rates for its pallets in and out.</summary>
        public const double throughPay = 1.25;

        /// <summary>Storage: pallets in (as for a through load), kept for one or two days, collected in the day shift.</summary>
        public static readonly int[] storagePallets = { 6, 14 };
        public static readonly int[] storageDays = { 1, 2 };
        /// <summary>The hours of the day a stored load is collected in.</summary>
        public static readonly double[] storageCollectHours = { 9, 16 };
        /// <summary>What storage pays over the spot rates in and out, and the rent of a rack position a pallet a day.</summary>
        public const double storagePay = 1.1;
        public const double storagePerPalletDay = 20;
        /// <summary>A through load or storage offer stays open this long.</summary>
        public const double openMinutes = 120;
        /// <summary>The going truck of a through load or of storage is booked this long before it is due (its picks start then).</summary>
        public const double leadMinutes = 40;
        /// <summary>Rack positions free for the product beyond the job's own, for a through load or storage to be offered and taken.</summary>
        public const int roomMargin = 2;

        /// <summary>
        /// An urgent order or an add-on is turned down while this many client orders here are running late (audit 2.10,
        /// SpotWork.InTimeRefusal). Measured with the round 8 player on 6 pharma and 3 spot market seeds: of 29 offers the
        /// rule would have turned down at the moment they were taken, 23 ended late and 5 in time (all taken: 58 of 140 late).
        /// </summary>
        public const int lateOrders = 2;
        /// <summary>... or while the forklifts' work due by its truck's leave-by would end less than this many game minutes before it.</summary>
        public const double workMargin = 10;

        /// <summary>Work in the night (from `nightFrom` to `nightTo` o'clock, by its truck's time) pays this much more.</summary>
        public const double nightPay = 1.25;
        public const double nightFrom = 22;
        public const double nightTo = 6;

        /// <summary>Finished jobs the Contracts tab keeps listed.</summary>
        public const int keepDone = 8;

        /// <summary>
        /// Goods an outside firm's through load or storage can be (one no client here keeps): the everyday ones, car parts,
        /// sweets and phones (an outside firm needs no accreditation to have a load handled), frozen food only where there is
        /// a cold room; never cleaning solvent or batteries (dangerous goods) nor frozen vaccines.
        /// </summary>
        public static readonly string[] products = { "BX-M", "WTR-24", "GLV-N", "PLC-40", "TPE-48", "HLM-Y", "ELC-T", "MCH-P", "AUT-P", "CNF-S", "PHN-X", "PEA-F" };
    }

    /// <summary>
    /// The overflow store (Systems/OverflowStore), the Stock tab's choice. When the racks fill, warehouses send slow stock to a
    /// nearby third-party store for a while and call it back when it is wanted: the room it frees lets deliveries unload
    /// instead of queueing in the yard. A trip either way costs a haulage fee and so much a pallet, every pallet there pays
    /// rent each night, and a pallet called back takes a while to come. With the automatic call-back on, a product an order
    /// is short of comes back from the store by itself. Pallets of a product no client here keeps any more go back to their
    /// owner from the store.
    /// </summary>
    public static class OVERFLOW
    {
        /// <summary>The store, and the game minutes its trucks take on the road from the site.</summary>
        public const string store = "Hillside Storage";
        public const string place = "Hillside";
        public const double transitMinutes = 25;
        /// <summary>Pallets a send may take (as many as are free, within each).</summary>
        public static readonly int[] sizes = { 4, 8, 16 };
        /// <summary>A send's truck comes this many game minutes after it is booked; a call-back's truck arrives this long after.</summary>
        public const double sendMinutes = 30;
        public const double recallMinutes = 75;
        /// <summary>The haulage fee for a trip either way, and the handling a pallet, paid when it is booked.</summary>
        public const double tripFee = 120;
        public const double perPallet = 6;
        /// <summary>Rent a pallet in the store pays each night (charged at midnight).</summary>
        public const double perPalletNight = 9;
        /// <summary>Pallets the store keeps for a site at most (in it and on their way to it).</summary>
        public const int capacity = 60;
        /// <summary>The automatic call-back brings back at least this many pallets (or all there are), and looks every this many ticks.</summary>
        public const int autoMin = 4;
        public const int checkTicks = 60;
    }
}
