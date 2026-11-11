namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Shift leads (round 7, the staff side): one person on each floor shift can be promoted to lead it, as a warehouse's
    /// working team leaders do: they keep their own post and run the shift round it, the go-between with the office. A
    /// lead is paid a little more; while they are at work their shift's floor crew works a little faster, keeps to the
    /// walkways (near misses rarer), and a shift with nothing else wrong eases its Experts' strain, as HR does on the
    /// day shift. Being made lead is a promotion: it lifts the person's own strain, takes back a notice they handed in,
    /// and they are not worn down while they lead. Nothing is drawn at random; a site with no lead keeps nothing new in
    /// its state and works exactly as before. Units: dollars per game hour before the shift premium.
    /// </summary>
    public static class Leads
    {
        public static class LEADS
        {
            /// <summary>What leading pays on top of their own wage, per game hour before the shift premium.</summary>
            public const double pay = 3;
            /// <summary>The lowest skill level a lead can be promoted from (2: Skilled).</summary>
            public const int minLevel = 2;
            /// <summary>How much faster their shift's floor crew works while the lead is at work (on top of skill, trait and welfare).</summary>
            public const double pace = 1.03;
            /// <summary>The time before someone of their shift can be in another near miss grows by this factor while the lead is at work.</summary>
            public const double nearMissCooldown = 1.3;
        }

        /// <summary>One line for the Staff tab and the person panel on what a lead does.</summary>
        public static string Blurb =>
            $"A shift lead keeps their own post and runs the shift round it: ${Js.S(LEADS.pay)}/h more, their crew works {Js.S(JsMath.Round((LEADS.pace - 1) * 100))}% faster and keeps to the walkways while they are at work, and a shift with nothing else wrong eases its Experts' strain. One per shift, Skilled or Expert.";
    }
}
