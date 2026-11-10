namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Clients who ask for more (gameplay depth, round 3; Contracts tab): a client whose business is growing, served well,
    /// asks mid-term to send more deliveries and orders for the rest of the term at the same rates. More revenue for the
    /// same doors and forklifts, which may not have the room: the Contracts tab shows the busiest hour with the extra work
    /// before you answer. Take it on, ask a better rate for it (the client agrees about as often as it meets a
    /// counter-offer; if not, the extra work goes elsewhere), or let it pass with no harm. Each client asks at most once a
    /// term, one ask stands at a site at a time, and the day it comes is a hash of the site's seed and the day, never the
    /// game's random stream. A career where nobody takes one plays exactly as before. Units: game days, hours, shares.
    /// </summary>
    public static class Volume
    {
        public static class VOLUME
        {
            /// <summary>
            /// The first game day a client asks: day 5, so the opening days stay as they were (and the 1.11.0 test save, which
            /// plays on through day 4, keeps its recording).
            /// </summary>
            public const int firstDay = 5;
            /// <summary>The chance a site has a client ask on a given day.</summary>
            public const double perDay = 0.4;
            /// <summary>Asks come in office hours: from this hour of the clock to that one.</summary>
            public const double fromHour = 9;
            public const double toHour = 16;
            /// <summary>How much more work it asks for: from this share to that one, in steps of a twentieth.</summary>
            public const double growMin = 0.25;
            public const double growMax = 0.4;
            /// <summary>Game hours the ask stands before the client takes the extra work elsewhere.</summary>
            public const double answerHours = 3;
            /// <summary>Asking for a better rate: this much more a pallet on the whole contract for the rest of the term.</summary>
            public const double betterRate = 1.08;
            /// <summary>The client asks only with at least this many game days of its term left.</summary>
            public const double minDaysLeft = 1;
        }
    }
}
