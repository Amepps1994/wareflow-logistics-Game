namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Slow stock (gameplay depth, round 3; Stock tab → Slow stock): a running client's product that has sat in the racks
    /// for a day with next to no orders for it takes rack positions other work could use. As real warehouses do with dead
    /// stock, the player may ask the client to take it back: the client sends a truck, pays the handling as a collection does
    /// (COLLECTION.feePerPallet a pallet), and the site keeps SLOW.keep pallets for the odd order. The racks are freer; the
    /// risk is the client ordering it again before its next delivery, when its orders leave short. Units: pallets, game
    /// days, picks (the slotting's demand count, which halves every few game hours).
    /// </summary>
    public static class SlowStock
    {
        public static class SLOW
        {
            /// <summary>A product is slow with at least this many pallets free in the racks...</summary>
            public const int minPallets = 6;
            /// <summary>...the oldest of them in for at least this many game days...</summary>
            public const double minDays = 1;
            /// <summary>...and fewer recent picks than this (the slotting's decaying count: none for most of a day).</summary>
            public const double demandBelow = 0.3;
            /// <summary>Pallets the site keeps when the client takes the rest back.</summary>
            public const int keep = 2;
        }
    }
}
