namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Pay and the crews' pallet bonus (gameplay depth, round 3; Staff tab → Pay and bonus). Wages are a site's biggest
    /// running cost, so pay is a lever with two ends: below the local market the site saves a tenth of its own staff's
    /// wages but its crews feel it (welfare, and with it their pace and how long its Experts stay), more of them call in
    /// sick, and a cut stings its Experts at once; above it the site pays a tenth more and gets a steadier crew, fewer sick
    /// calls and better hires. The pallet bonus pays a shift's crew for every pallet it moves: they work faster, and rush
    /// into more near misses. Agency temps are paid by their agency, so neither touches them. Units: dollars, welfare
    /// points, sim seconds.
    /// </summary>
    public static class Pay
    {
        public sealed class PayDef
        {
            public PayLevel id;
            public string label;
            /// <summary>One line for the Staff tab.</summary>
            public string blurb;
            /// <summary>Multiplier on the site's own staff's wages.</summary>
            public double wages;
            /// <summary>What it adds to staff welfare (Config.Welfare).</summary>
            public double welfare;
            /// <summary>Multiplier on the weight of a sick call among the warned incidents (Config.Warnings).</summary>
            public double sick;
            /// <summary>Hours of experience a new hire joins with (the better applicants a better wage draws).</summary>
            public double hireXp;
        }

        public static readonly PayDef BELOW = new PayDef { id = PayLevel.below, label = "Below market", blurb = "A tenth off your own staff's wages. Welfare suffers, more sick calls, and Experts wear down sooner.", wages = 0.9, welfare = -10, sick = 1.6, hireXp = 0 };
        public static readonly PayDef MARKET = new PayDef { id = PayLevel.market, label = "Market rate", blurb = "What the other warehouses round here pay.", wages = 1, welfare = 0, sick = 1, hireXp = 0 };
        public static readonly PayDef ABOVE = new PayDef { id = PayLevel.above, label = "Above market", blurb = "A tenth more on your own staff's wages. Better welfare, fewer sick calls, and new hires arrive with some experience.", wages = 1.1, welfare = 8, sick = 0.5, hireXp = 8 };

        public static readonly PayDef[] LEVELS = { BELOW, MARKET, ABOVE };

        public static PayDef Of(PayLevel? p) => p == PayLevel.below ? BELOW : p == PayLevel.above ? ABOVE : MARKET;

        /// <summary>The site's pay (the market rate for a site with none set).</summary>
        public static PayDef Of(GameState s) => Of(s?.policy?.pay);

        /// <summary>
        /// What this person is paid per game hour on site at this site's pay (an agency temp is paid by the agency's rate),
        /// at the local market's pay since the real books began (Business.WageIndex: 1 on a classic career).
        /// </summary>
        public static double Wage(GameState s, StaffMember m) => Staff.MemberWage(m) * (m.agency == true ? 1 : Of(s).wages) * Business.WageIndex(s);

        /// <summary>A pay cut strains each Expert on the payroll this many steps at once (Systems.MoraleSystem).</summary>
        public const int cutStrain = 1;

        /// <summary>The pallet bonus.</summary>
        public static class BONUS
        {
            /// <summary>Dollars to the crew on shift for every pallet a forklift sets down.</summary>
            public const double perPallet = 1.5;
            /// <summary>How much faster the crew on a bonus shift works (on top of skill, trait and welfare).</summary>
            public const double pace = 1.06;
            /// <summary>
            /// People in a hurry get into scrapes: the time before someone can be in another near miss
            /// (SAFETY.cooldown) is this share of it on a bonus shift.
            /// </summary>
            public const double nearMissCooldown = 0.6;
        }
    }
}
