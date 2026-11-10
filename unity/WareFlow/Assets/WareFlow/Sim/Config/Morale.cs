namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Experts who may leave (systems/MoraleSystem), the gentle way: only Experts on the floor feel it, only a site that
    /// looks after its crews badly strains them (welfare well below neutral: people parking on the road, too few seats on
    /// break; or an accident on the floor), and one who has had enough hands in a day's notice that a rest day or a raise
    /// withdraws. Welfare at or above MORALE.good (a manager, a breakroom) eases them. Units: welfare points, game hours,
    /// dollars per hour.
    /// </summary>
    public static class Morale
    {
        public static class MORALE
        {
            /// <summary>The first game day anyone is strained (the first days of a career stay calm).</summary>
            public const int firstDay = 4;
            /// <summary>The crew on shift is looked at this many hours into its shift (day 10:00, evening 18:00, night 02:00).</summary>
            public const double lookAfterHours = 4;
            /// <summary>
            /// Welfare below this strains an Expert one step: four or more people parked on the road all day, or a crowded break
            /// area with someone on the road, at a site with neither an operations manager nor a breakroom. (A site as built
            /// with a couple of cars on the road, at 54, is not strained.)
            /// </summary>
            public const double poor = 50;
            /// <summary>Below this, a second step (a crowded break area and a full road at once).</summary>
            public const double bad = 40;
            /// <summary>At or above this (an operations manager, a breakroom) a shift with nothing else wrong eases them a step.</summary>
            public const double good = 66;
            /// <summary>An accident on the floor this recently strains the crew a step.</summary>
            public const double accidentHours = 8;
            /// <summary>Strain at which an Expert hands in their notice.</summary>
            public const int notice = 3;
            /// <summary>Each raise holds them this many steps longer.</summary>
            public const int raiseHolds = 2;
            /// <summary>A raise, in dollars per hour before the shift premium.</summary>
            public const double raise = 3;
            /// <summary>Strain left after a rest day (a raise takes it all away).</summary>
            public const int afterRest = 1;
        }
    }
}
