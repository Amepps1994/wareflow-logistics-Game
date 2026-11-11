namespace WareFlow.Sim.Config
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 7: gameplay feature enhancements to the play systems the game already has (orders, clients, docks, forklifts,
    // stock). Every one of them is the player's choice: a site that never uses one plays and saves exactly as before.
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Asking a customer for a later time (Systems/Promises). When an order is going to miss its time, a warehouse rings
    /// the customer before the truck leaves and agrees a new delivery time, usually for a discount: a customer told in
    /// good time plans round it, one let down without a word does not. The new time replaces the old: made, it is on time
    /// (the client's service level counts it so), but it earns no on-time bonus, half the reputation an on-time shipment
    /// does, and it is not a perfect order. Missed, the order is late as any other, and the discount stands.
    /// </summary>
    public static class PROMISE
    {
        /// <summary>The later times a customer can be asked for (game minutes), and the share of the order's value each takes off.</summary>
        public static readonly int[] minutes = { 30, 60 };
        public static readonly double[] discount = { 0.05, 0.10 };
        /// <summary>An express order is paid for its speed: its customer takes this many times as much off.</summary>
        public const double expressFactor = 2;
        /// <summary>Later times one client agrees to in a game day at a site; the next ask that day is refused.</summary>
        public const int perClientDay = 2;
        /// <summary>
        /// The order's panel offers the call once its leave-by time is `offerWithin` game minutes away or less with the load
        /// not finished, `heldWithin` with something holding it up (short of stock, its truck waiting), or once it is late.
        /// </summary>
        public const double offerWithin = 30;
        public const double heldWithin = 60;
        /// <summary>The share of an on-time shipment's reputation an order on time to its agreed later time earns.</summary>
        public const double reputationShare = 0.5;
    }

    /// <summary>
    /// Back orders (Systems/BackOrders), a client's choice on its card. A 3PL's client says what happens to an order the
    /// warehouse cannot fill in time: most ship what is there and drop the rest (as the game always did); many have the rest
    /// follow as a back order once the stock is in. Then the order still leaves at its time with what is ready, and the
    /// pallets it went without become a new order of their own for the same customer, booked on a second truck. The
    /// customer pays for those when they arrive; the short order costs half the reputation a short order does, and the
    /// client's service level judges it on its time alone, since the rest is on its way.
    /// </summary>
    public static class BACK_ORDER
    {
        /// <summary>The carrier's charge for the second truck, paid when the back order is booked.</summary>
        public const double fee = 250;
        /// <summary>Game minutes after the short order leaves that the back order's truck is booked, at the soonest.</summary>
        public const double soonestMinutes = 90;
        /// <summary>With the missing stock booked to come in, the truck is booked this many game minutes after its arrival.</summary>
        public const double afterStockMinutes = 45;
        /// <summary>The latest the truck is booked, in game minutes after the short order leaves.</summary>
        public const double latestMinutes = 360;
        /// <summary>The share of a short order's usual reputation loss it costs when the rest follows as a back order.</summary>
        public const double partialShare = 0.5;
    }

    /// <summary>
    /// An express door (Systems/ExpressDoor), the dock panel's choice for a door that loads orders. Yards keep a door for
    /// their hot loads, so the same-day and express trucks never queue behind a slow load: the yard autopilot sends express
    /// and rush orders and the trucks the player has prioritised there first, and lets any other truck have it only while
    /// none of those is in the yard or due at the gate within `lookaheadMinutes`. Their orders are staged at it too. The
    /// player's own door orders are not held to it.
    /// </summary>
    public static class EXPRESS_DOOR
    {
        /// <summary>How far ahead (game minutes) the yard looks for an express or rush order's truck before it lets another truck use the door.</summary>
        public const double lookaheadMinutes = 40;
        /// <summary>
        /// A yard backed up this far (trucks waiting for a door, at the gate or in staging) opens an express door to any
        /// truck (still last): a yard manager does not keep a door empty while the queue grows, which would hold the hot loads
        /// up at the gate too. Old careers run with every round 7 choice on showed small sites jamming without it.
        /// </summary>
        public const int openToQueue = 3;
        /// <summary>
        /// Doors that load orders a site needs before it can keep one for express: with fewer, the other trucks would be left
        /// too few (old careers at two-door hubs, run with an express door, lost a third of their reputation to late orders).
        /// </summary>
        public const int minDoors = 3;
        /// <summary>
        /// Choosing where an order is staged (ShipmentSystem.ChoosePlannedDock, lower is better): an express or rush order
        /// counts an express door this much better, any other order this much worse.
        /// </summary>
        public const double planFor = 10;
        public const double planAgainst = 3;
    }

    /// <summary>
    /// Forklift work roles (Systems/ForkliftRoles), the forklift panel's choice. Busy distribution centres give drivers a side:
    /// goods in (unloading, put-away, moving stock and counts) or goods out (picking and loading), so an evening's loading
    /// never waits behind a delivery's put-away and the other way round. A forklift on any work (as built) takes whatever
    /// dispatch gives it; a job the player orders a forklift to do is done whatever its role.
    /// </summary>
    public static class FORKLIFT_ROLE
    {
        /// <summary>The roles' names on the panel, in the enum's order (any work, goods in, goods out).</summary>
        public static readonly string[] names = { "Any work", "Goods in", "Goods out" };
    }

    /// <summary>
    /// Reorder levels (Systems/ReorderLevels), set product by product on the Stock tab. A warehouse system raises a
    /// replenishment as soon as a product's free stock falls below its reorder point, instead of somebody noticing the gap
    /// when an order comes up short: with a level set, the site books a delivery of the product from the client's
    /// supplier (a standard one, not the expedited reorder) whenever its free pallets fall below it and none is booked.
    /// Goods only: mail and parcels flow through a hub to their vans, and there is no stock of them to reorder.
    /// </summary>
    public static class REORDER_LEVEL
    {
        /// <summary>The levels the Stock tab offers (free pallets; 0 is off).</summary>
        public static readonly int[] levels = { 0, 2, 4, 8 };
        /// <summary>The booking fee for each delivery a level books, and how long (game minutes) it takes to come.</summary>
        public const double fee = 200;
        public const double etaMinutes = 60;
        /// <summary>A delivery brings the product up to its level and this many pallets over (within the client's usual load).</summary>
        public const int over = 4;
        /// <summary>Ticks between looks at the levels (every two sim seconds).</summary>
        public const int checkTicks = 60;
        /// <summary>
        /// A yard backed up (this many trucks or more waiting for a door, at the gate or in staging) books no more: a
        /// planner holds the replenishment rather than send more trucks into a queue. The headless play-outs showed levels on
        /// every product booking two dozen deliveries a day into a jammed yard at night without it.
        /// </summary>
        public const int holdQueue = 2;
        /// <summary>
        /// Suppliers deliver in the day: a delivery that would come between `nightFrom` and `nightTo` o'clock is booked for
        /// `nightTo` instead, when the day crews are in (the play-outs again: a hub's sort hall swamped by deliveries in the
        /// evening and the night, when fewer sorters are on).
        /// </summary>
        public const double nightFrom = 18;
        public const double nightTo = 6;
        /// <summary>The most deliveries the levels book at a site in a game day (about one a product), however many are below.</summary>
        public const int perDay = 8;
    }
}
