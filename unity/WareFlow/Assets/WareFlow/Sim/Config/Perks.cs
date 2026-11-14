using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    public sealed class PerkDef
    {
        public string id;
        /// <summary>0, 1 or 2: the board's row, opened by the network level in Perks.ROW_LEVELS.</summary>
        public int row;
        public string title;
        /// <summary>What the company does differently, in a sentence.</summary>
        public string blurb;
        /// <summary>What it changes, in a sentence with its figure (the card and the notice when it is taken).</summary>
        public string effect;
    }

    /// <summary>
    /// Perks (round 7, levels and progression): the network level's reward. Each level from 2 brings a perk point, and a
    /// point buys one perk from the board for good: a small, permanent edge for the whole company, the way management games
    /// let a rising player shape what their firm is good at. The board has three rows of five; the second opens at network
    /// level 5 and the top one at level 8, and with nine points by level 10 a career takes nine of the fifteen, so the
    /// picks say what kind of company it is. Every effect is one figure on something the simulation already does
    /// (Systems/PerkSystem applies them, beside the research programme's), and none is free money: they make the work
    /// cheaper, quicker or kinder to the company's name. Nothing changes until a perk is taken, so a career that never
    /// takes one plays exactly as before; a challenge career has none (its stars were set without them).
    /// </summary>
    public static class Perks
    {
        /// <summary>The network level that opens each row of the board (row 0 first).</summary>
        public static readonly int[] ROW_LEVELS = { 2, 5, 8 };

        /// <summary>Each row's heading.</summary>
        public static readonly string[] ROWS = { "Foundations", "Know-how", "Mastery" };

        /// <summary>Perk points a career has earned at this network level: one with each level from 2.</summary>
        public static int Points(int level) => Math.Max(0, level - 1);

        /// <summary>Round 8: hall of fame stars (Levels.HallStars) bring a perk point each until the board can be filled.</summary>
        public static int STAR_POINTS => ALL.Count - Points(Levels.LEVELS.Count);

        // the figures each perk changes (Systems/PerkSystem)
        public const double SALES_TEAM_OFFER_PACE = 0.85;
        public const double FLEET_CARE_BREAKDOWN = 0.75;
        public const double GATE_DRILL_CHECK_IN = 0.85;
        public const double GOOD_NAME_LATE_REPUTATION = 0.8;
        public const double QUICK_CHARGE_RATE = 1.25;
        public const double HARD_BARGAIN_PAY = 1.04;
        public const double SLICK_HANDLING = 0.96;
        public const double DOCK_DRILL_DOCKING = 1.15;
        public const double SAFETY_FIRST_ACCIDENTS = 0.7;
        public const double WORD_OF_MOUTH_ON_TIME_REPUTATION = 1.2;
        public const double PREMIUM_SERVICE_PAY = 1.1;
        public const double CLIENT_CARE_ON_TIME_BONUS = 1.25;
        public const double PAPERLESS_PACE = 0.8;
        public const double CARRIER_DEAL_DETENTION = 0.6;
        public const double CAREFUL_HANDS_DAMAGED = 0.6;

        static PerkDef P(string id, int row, string title, string blurb, string effect) =>
            new PerkDef { id = id, row = row, title = title, blurb = blurb, effect = effect };

        public static readonly List<PerkDef> ALL = new List<PerkDef>
        {
            // row 0, Foundations: network level 2
            P("sales-team", 0, "Sales team", "Someone whose whole job is to find the next client.", "Contract offers come 15% more often."),
            P("fleet-care", 0, "Fleet care", "Daily checks signed off by the drivers and a fitter on call.", "Forklift breakdowns come 25% less often."),
            P("gate-drill", 0, "Gate drill", "The gatehouse works from a checklist, and the paperwork is ready before the truck is.", "Trucks check in at the gate 15% quicker."),
            P("good-name", 0, "Good name", "A call to the client before they notice, every time a load runs late.", "A late shipment costs 20% less reputation."),
            P("quick-charge", 0, "Charging routine", "Batteries go on charge at every break, not when they are flat.", "Forklifts charge 25% faster."),
            // row 1, Know-how: network level 5
            P("hard-bargain", 1, "Hard bargainer", "The company knows what its service is worth and prices it so.", "New contract offers pay 4% more."),
            P("slick-handling", 1, "Slick handling", "Every move rehearsed until it is second nature.", "Picks, drops and fork moves are 4% quicker."),
            P("dock-drill", 1, "Banksman on every door", "A trained banksman waves each truck back onto its door.", "Trucks reverse onto the docks 15% quicker."),
            P("safety-first", 1, "Safety first", "Safety is the first item at every briefing, and anyone can stop the job.", "Accidents are 30% rarer."),
            P("word-of-mouth", 1, "Word of mouth", "Happy clients tell the trade, and the trade listens.", "On-time shipments build reputation 20% faster."),
            // row 2, Mastery: network level 8
            P("premium-service", 2, "Premium service", "Time-critical freight is what the company is known for.", "Rush and express orders pay 10% more."),
            P("client-care", 2, "Client care", "An account manager for every client, and a review every month.", "The on-time bonus is a quarter bigger."),
            P("paperless", 2, "Paperless floor", "Every scan, label and signature on a tablet, nothing on paper.", "Scans and paperwork are 20% quicker."),
            P("carrier-deal", 2, "Carrier partnership", "The big hauliers sign a yearly deal on waiting time.", "Detention charges are 40% lower."),
            P("careful-hands", 2, "Careful hands", "Clamps, corner boards and a pride in every pallet.", "Damaged pallets turn up 40% less often."),
        };

        static readonly Dictionary<string, PerkDef> BY_ID = Index();

        static Dictionary<string, PerkDef> Index()
        {
            var o = new Dictionary<string, PerkDef>();
            foreach (var p in ALL) o[p.id] = p;
            return o;
        }

        /// <summary>The perk with this id, or null.</summary>
        public static PerkDef ById(string id) => id != null && BY_ID.TryGetValue(id, out var d) ? d : null;
    }
}
