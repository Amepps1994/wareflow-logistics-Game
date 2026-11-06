namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Site safety (the original `config/safety.ts`): people on foot and forklifts share the floor and the yard, and
    /// where they cross paths there are near misses, and now and then an accident. Units: metres, metres per second,
    /// sim seconds, dollars, game hours.
    /// </summary>
    public static class SAFETY
    {
        /// <summary>A forklift moving faster than this (m/s) within this distance (m) of someone on the move is a near miss.</summary>
        public const double nearSpeed = 2.4;
        public const double nearDistance = 1;
        /// <summary>Someone walking slower than this (m/s) has stopped to give way, and a forklift passing them close is no near miss...</summary>
        public const double walkerSpeed = 0.3;
        /// <summary>...unless they had to stop short: a forklift that fast already within this distance (m) as they pull up is a near miss.</summary>
        public const double stopDistance = 2.2;
        /// <summary>Sim seconds before the same person can be in another near miss.</summary>
        public const double cooldown = 60;
        /// <summary>The chance a near miss is an accident: the person is struck.</summary>
        public const double accidentChance = 0.05;
        /// <summary>What an accident costs: the injury claim, the reputation lost, and the game hours the person is off work.</summary>
        public const double claim = 1500;
        public const double reputation = -2;
        public const double offHours = 24;
        /// <summary>The score: the floor as built, what each near miss today and each accident in the last few days takes off, and what the upgrades add.</summary>
        public const double @base = 80;
        public const double nearMiss = -3;
        public const double accident = -20;
        public const int accidentDays = 3;
        public const double barriers = 12;
        public const double training = 8;
        /// <summary>Pedestrian barriers: the share of close passes that still count as near misses (the rail was between them).</summary>
        public const double barriersNearMiss = 0.35;
        /// <summary>Safety training: what it does to the chance a near miss ends in an accident.</summary>
        public const double trainingAccident = 0.45;
        /// <summary>The Staff tab and Needs attention raise the alarm from this many near misses in a day, or below this score.</summary>
        public const int warnMisses = 4;
        public const double warnBelow = 60;
    }
}
