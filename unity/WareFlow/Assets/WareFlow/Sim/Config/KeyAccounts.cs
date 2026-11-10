namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Key accounts (gameplay depth, round 3; Contracts tab → a client's card): the clients a site puts first, as every
    /// 3PL ranks its accounts. A key account's work (the picks and loads of its orders, the unloading and put-away of its
    /// deliveries) goes ahead of other clients' at the same urgency, so a client on a strict on-time share, or one that has
    /// warned about the service, can be protected; the price is paid by the others, whose work waits behind it on a busy
    /// evening. A site may name KEY.base key accounts, and one more for each account manager in its office, up to KEY.max.
    /// Units: dispatch priority points (a rush order is 30, an express one 10).
    /// </summary>
    public static class KeyAccounts
    {
        public static class KEY
        {
            /// <summary>What a key account's jobs gain in the forklifts' dispatch.</summary>
            public const double boost = 14;
            /// <summary>Key accounts a site may name, more for each account manager in the office, and the most.</summary>
            public const int @base = 1;
            public const int perAccountManager = 1;
            public const int max = 3;
        }
    }
}
