using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Perks (Config/Perks, round 7): the points the network level has earned, taking a perk with one, and the effects of
    /// the perks taken. Each effect is one figure the simulation already uses, read beside the research programme's
    /// (ResearchSystem's helpers multiply these in, SimContext.Make passes the modifiers through Apply, and the contract
    /// offers read OfferPace and PayFactor); with no perk taken every helper gives back exactly 1 (or the modifiers as they
    /// were), so a career that never takes one plays exactly as before.
    /// </summary>
    public static class PerkSystem
    {
        /// <summary>The company has taken this perk (every site shares the progress record).</summary>
        public static bool Has(Progress p, string id) => p?.perks != null && p.perks.Contains(id);

        static bool Has(GameState s, string id) => Has(s?.progress, id);

        /// <summary>Perk points earned at the career's network level (none in a challenge: Config/Perks).</summary>
        public static int Points(Progress p) => p == null || p.challenge != null ? 0 : Perks.Points(p.level) + Math.Min(Perks.STAR_POINTS, Levels.HallStars(p.level, p.xp));

        /// <summary>Perks taken so far.</summary>
        public static int Taken(Progress p) => p?.perks?.Count ?? 0;

        /// <summary>Points earned and not yet spent.</summary>
        public static int Free(Progress p) => Math.Max(0, Points(p) - Taken(p));

        // -------------------------------------------------------------------------------------------------------------
        // Effects
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Weight on the damaged-pallet event.</summary>
        public static double DamagedWeight(GameState s) => Has(s, "careful-hands") ? Perks.CAREFUL_HANDS_DAMAGED : 1;

        /// <summary>Weight on the forklift-breakdown event.</summary>
        public static double BreakdownWeight(GameState s) => Has(s, "fleet-care") ? Perks.FLEET_CARE_BREAKDOWN : 1;

        /// <summary>Factor on the chance of an accident from a near miss.</summary>
        public static double AccidentFactor(GameState s) => Has(s, "safety-first") ? Perks.SAFETY_FIRST_ACCIDENTS : 1;

        /// <summary>Factor on the reputation a late shipment costs.</summary>
        public static double LateReputationFactor(GameState s) => Has(s, "good-name") ? Perks.GOOD_NAME_LATE_REPUTATION : 1;

        /// <summary>Factor on the reputation an on-time shipment builds.</summary>
        public static double OnTimeReputationFactor(GameState s) => Has(s, "word-of-mouth") ? Perks.WORD_OF_MOUTH_ON_TIME_REPUTATION : 1;

        /// <summary>Factor on the on-time bonus's share of a shipment's pay.</summary>
        public static double OnTimeBonusFactor(GameState s) => Has(s, "client-care") ? Perks.CLIENT_CARE_ON_TIME_BONUS : 1;

        /// <summary>The price of an express or rush order booked now (standard orders are not changed).</summary>
        public static double PriorityPayFactor(GameState s, Priority priority) => priority != Priority.standard && Has(s, "premium-service") ? Perks.PREMIUM_SERVICE_PAY : 1;

        /// <summary>Factor on the gap between contract offers (below 1: they come more often).</summary>
        public static double OfferPace(GameState s) => Has(s, "sales-team") ? Perks.SALES_TEAM_OFFER_PACE : 1;

        /// <summary>Factor on a new contract offer's pay per pallet.</summary>
        public static double PayFactor(GameState s) => Has(s, "hard-bargain") ? Perks.HARD_BARGAIN_PAY : 1;

        /// <summary>
        /// The site's modifiers with the perks' effects on them (SimContext.Make, after the research programme's): check-in,
        /// charging, handling, docking, scans and paperwork, detention. The same object back, untouched, with none taken.
        /// </summary>
        public static Modifiers Apply(GameState s, Modifiers m)
        {
            var taken = s?.progress?.perks;
            if (taken == null || taken.Count == 0) return m;
            if (taken.Contains("gate-drill")) m.checkIn *= Perks.GATE_DRILL_CHECK_IN;
            if (taken.Contains("quick-charge")) m.chargeRate *= Perks.QUICK_CHARGE_RATE;
            if (taken.Contains("slick-handling")) m.handling *= Perks.SLICK_HANDLING;
            if (taken.Contains("dock-drill")) m.docking *= Perks.DOCK_DRILL_DOCKING;
            if (taken.Contains("paperless")) m.scanPace *= Perks.PAPERLESS_PACE;
            if (taken.Contains("carrier-deal")) m.detention *= Perks.CARRIER_DEAL_DETENTION;
            return m;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Taking a perk
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The network level that opens a perk's row.</summary>
        public static int RowLevel(PerkDef d) => Perks.ROW_LEVELS[Math.Max(0, Math.Min(Perks.ROW_LEVELS.Length - 1, d.row))];

        /// <summary>
        /// Why this perk cannot be taken now, or null when it can: a challenge, the guided shift, taken already, its row's
        /// network level, or no point to spend.
        /// </summary>
        public static string Blocker(GameState s, PerkDef d)
        {
            var p = s.progress;
            if (p.challenge != null) return "Perks belong to careers: a challenge plays without them.";
            if (Has(p, d.id)) return "Taken.";
            if (s.tutorial != null && s.tutorial.active) return "Opens once the guided shift is over.";
            string level = Blockers.LevelBlocker(p.level, RowLevel(d));
            if (level != null) return level;
            if (Free(p) <= 0)
                return Points(p) == 0 ? "The first perk point comes with network level 2."
                    : p.level >= Levels.LEVELS.Count ? "Every perk point is spent: the top level has no more to give."
                    : $"No perk point left: the next comes with network level {p.level + 1}.";
            return null;
        }

        /// <summary>Take a perk with a perk point: for good, for the whole company. Told in the bell. Null when taken, or why not.</summary>
        public static string Take(SimContext ctx, string id)
        {
            var s = ctx.s;
            var d = Perks.ById(id);
            if (d == null) return "Unknown perk.";
            string why = Blocker(s, d);
            if (why != null) return why;
            (s.progress.perks ??= new List<string>()).Add(d.id);
            int left = Free(s.progress);
            Helpers.Notify(ctx, NotificationSeverity.success, $"Perk: {d.title}", $"{d.effect} {(left > 0 ? $"{(left == 1 ? "One perk point" : $"{left} perk points")} still to spend." : s.progress.level >= Levels.LEVELS.Count ? "Every perk point is spent." : "Every perk point is spent; the next comes with the next network level.")}", null, false, NotificationLink.goals);
            ctx.fx.Add(new SoundEffect { id = SoundId.success });
            return null;
        }
    }
}
