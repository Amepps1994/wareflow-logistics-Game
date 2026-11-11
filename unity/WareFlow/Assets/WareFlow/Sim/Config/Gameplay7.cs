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
}
