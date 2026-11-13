namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Start-of-shift briefings (round 8, the staff side): the short stand-up meeting most warehouses hold before each
    /// shift (a "toolbox talk" or shift huddle). The shift's lead runs it at the briefing board in the break area: the
    /// plan for the shift (which doors and loads come first, who covers whom) and a safety point. Switched on for the site
    /// (Staff tab → Shift leads), every floor shift with a lead holds one: its crew is called in BRIEFING.minutes earlier
    /// than usual and is paid for it, and the car park holds two crews that much longer. While their lead is at work, a
    /// briefed shift works a little faster and keeps to the walkways. A site without briefings, or a shift without a lead,
    /// works exactly as before. Units: game minutes.
    /// </summary>
    public static class Briefings
    {
        public static class BRIEFING
        {
            /// <summary>How long the briefing runs, up to the start of the shift (the crew is called in this much earlier).</summary>
            public const double minutes = 10;
            /// <summary>How much faster a briefed shift's floor crew works while its lead is at work (on top of the lead's own).</summary>
            public const double pace = 1.02;
            /// <summary>The time before someone of a briefed shift can be in another near miss grows by this factor (the safety point).</summary>
            public const double nearMissCooldown = 1.25;
        }

        /// <summary>The break slot the lead stands at to run the briefing: in front of the board on the break area's east wall (Layout.Walkways BREAK_SLOTS[14]).</summary>
        public const int LEAD_SLOT = 14;

        /// <summary>One line for the Staff tab and the Handbook on what a briefing does.</summary>
        public static string Blurb =>
            $"Each shift with a lead starts with a {Js.S(BRIEFING.minutes)}-minute briefing at the board in the break area: its crew comes in {Js.S(BRIEFING.minutes)} minutes earlier (paid, and two crews share the car park a little longer), then works {Js.S(JsMath.Round((BRIEFING.pace - 1) * 100))}% faster and keeps to the walkways while its lead is at work.";
    }
}
