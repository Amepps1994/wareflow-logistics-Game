namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Forklifts on hire (gameplay depth, round 3; Upgrades → Fleet → Hire a forklift): the short-term hire every busy
    /// warehouse uses for a peak or a new contract's first weeks. A hired forklift is the same machine as a bought one and
    /// needs an operator the same way, but costs nothing up front: the hire company bills a day at a time, in advance, and
    /// services it (no worn parts). It goes back whenever it stands free, with no refund for the part of a day. Buying
    /// is cheaper after about nine days; hiring is the way to cover a surge without being stuck with the machine. Hired
    /// and bought forklifts share the fleet's room (the buy upgrade's most). Units: dollars, game hours.
    /// </summary>
    public static class Hire
    {
        public static class HIRE
        {
            /// <summary>The hire company's day rate, billed a day ahead.</summary>
            public const double perDay = 420;
            /// <summary>Forklifts on hire at one site at once.</summary>
            public const int max = 3;
            /// <summary>The hire company's model plate on a hired forklift.</summary>
            public const string model = "Hired counterbalance";
        }
    }
}
