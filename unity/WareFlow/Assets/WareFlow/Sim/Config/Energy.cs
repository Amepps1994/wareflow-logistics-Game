namespace WareFlow.Sim.Config
{
    /// <summary>
    /// The site's electricity and when its forklifts charge (gameplay depth, round 3; Upgrades → Warehouse → Energy and
    /// charging). Real sites buy power on a flat rate or on time-of-use rates, cheap overnight and dear at the evening peak,
    /// and plan their battery charging round it. Here the chargers are the electricity that varies: on the flat rate
    /// (as built) every percent charged costs ECONOMY.energyPerPercent; on time-of-use it costs ENERGY.night of that from
    /// 22:00 to 06:00 and ENERGY.peak of it from 16:00 to 20:00, as charged. The charging rule sets when a free forklift
    /// goes to a charger: as needed (the setting's threshold, as built), topped up overnight as well (below
    /// ENERGY.topUpTo from 22:00 to 05:00, while the work is light), or that and kept off the chargers through the evening
    /// peak unless nearly flat (below ENERGY.peakFloor), which saves the dearest power but sends forklifts into the evening
    /// rush on what the night left them. The contract can be changed once a game day. Units: hours of the clock, battery %,
    /// shares of the flat rate.
    /// </summary>
    public static class Energy
    {
        public static class ENERGY
        {
            /// <summary>Time-of-use: the night rate (from nightFrom to nightTo) and the peak rate (from peakFrom to peakTo), as shares of the flat rate.</summary>
            public const double night = 0.55;
            public const double peak = 1.7;
            public const double nightFrom = 22;
            public const double nightTo = 6;
            public const double peakFrom = 16;
            public const double peakTo = 20;
            /// <summary>Night top-up: from topUpFrom to topUpTo o'clock a free forklift below this charge goes to a charger.</summary>
            public const double topUpTo = 80;
            public const double topUpFromHour = 22;
            public const double topUpToHour = 5;
            /// <summary>Avoiding the peak: from peakFrom to peakTo a forklift goes to charge only below this charge.</summary>
            public const double peakFloor = 12;
        }
    }
}
