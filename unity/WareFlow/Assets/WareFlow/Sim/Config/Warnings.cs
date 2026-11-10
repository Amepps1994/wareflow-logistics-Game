namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Incidents that come with a warning (systems/WarningSystem): a sick call before a shift, works at a dock door and a
    /// power limit on the chargers. Each site may have one a day from WARN.firstDay, planned at WARN.planHour from the
    /// site's own rolls (a hash of its seed and the day, never the game's random stream), and told on a card an hour or so
    /// before it starts, so the player can get ready, pay to avoid it, or let it come. Units: game hours and minutes,
    /// dollars.
    /// </summary>
    public static class Warnings
    {
        public static class WARN
        {
            /// <summary>The first game day a warned incident may come (the first days of a career stay calm).</summary>
            public const int firstDay = 4;
            /// <summary>Hour of the day each site plans the day's warned incident, if it has one.</summary>
            public const double planHour = 4;
            /// <summary>Chance a site has one on a given day (Standard; the difficulty's card spacing divides it).</summary>
            public const double perDay = 0.5;
            /// <summary>How often each kind comes against the others.</summary>
            public const double sickWeight = 1.2;
            public const double worksWeight = 1;
            public const double powerWeight = 0.8;
            /// <summary>A card that cannot go up this close to the start (another decision held it back) is dropped, and the incident with it.</summary>
            public const double minLeadMinutes = 20;

            /// <summary>Sick calls come this long before the shift starts (the crew is called 12 minutes before).</summary>
            public const double sickLeadMinutes = 75;
            /// <summary>Two people call in sick (half the time) on a shift crew this big; one on a smaller crew.</summary>
            public const int sickTwoFrom = 6;
            /// <summary>The agency's call-out fee per temp; the temps are then paid the agency rate on site (Peak.PEAK.crewPremium).</summary>
            public const double coverFee = 150;

            /// <summary>Works at a dock door: told this long before, starting between these hours (on the quarter hour).</summary>
            public const double worksLeadMinutes = 60;
            public const double worksFromHour = 9;
            public const double worksToHour = 18;
            /// <summary>How long the works take: 45, 60 or 75 minutes.</summary>
            public const double worksMinutes = 45;
            public const double worksStepMinutes = 15;
            /// <summary>The yard autopilot sends no new truck to the door this long before the works are due.</summary>
            public const double worksKeepClearMinutes = 20;
            /// <summary>The contractor waits this long for a truck to leave the door, then starts with it there.</summary>
            public const double worksWaitMinutes = 30;
            /// <summary>What moving the works to the night costs (at a newly opened site; it grows with the site as the incident cards do).</summary>
            public const double worksMoveCost = 600;

            /// <summary>A power limit: told this long before, starting between these hours (on the half hour), for 90 to 150 minutes.</summary>
            public const double powerLeadMinutes = 60;
            public const double powerFromHour = 16;
            public const double powerToHour = 19;
            public const double powerMinutes = 90;
            public const double powerStepMinutes = 30;
            /// <summary>The chargers' rate under the limit.</summary>
            public const double powerFactor = 1.0 / 3;
            /// <summary>Hiring a generator for it (grows with the site as the incident cards do).</summary>
            public const double generatorCost = 900;
            /// <summary>"Top up first": until the limit starts, a free forklift below this charge goes to a charger.</summary>
            public const double topUpTo = 70;
        }
    }
}
