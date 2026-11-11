using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The research programme (Config/Research): starting a project (paid at once, from the company's cash), finishing it
    /// when its hours are up (Network.CheckResearch), and the effects of the projects finished. Each effect is one figure the
    /// simulation already uses, read through the helpers below; with nothing finished every helper gives back exactly 1
    /// (or the modifiers as they were), so a career that never researches plays exactly as before. Round 7's perks
    /// (Systems/PerkSystem) multiply into the same helpers, so the systems read one figure for both.
    /// </summary>
    public static class ResearchSystem
    {
        /// <summary>The project is finished (for the whole company: every site shares the progress record).</summary>
        public static bool Has(Progress p, string id) => p?.research?.done != null && p.research.done.Contains(id);

        static bool Has(GameState s, string id) => Has(s?.progress, id);

        /// <summary>The company's focus (a finished tier-3 project's id, or the one in hand), or null; with two (round 7), the first taken.</summary>
        public static string Focus(Progress p)
        {
            var all = Focuses(p);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>
        /// Every focus the company has taken: finished ones in the order they finished, then the one in hand. One, as a rule;
        /// two from Research.SECOND_FOCUS_LEVEL (round 7).
        /// </summary>
        public static List<string> Focuses(Progress p)
        {
            var o = new List<string>();
            var r = p?.research;
            if (r == null) return o;
            foreach (var id in r.done)
                if (Research.ById(id)?.focus == true) o.Add(id);
            if (r.current != null && Research.ById(r.current)?.focus == true && !o.Contains(r.current)) o.Add(r.current);
            return o;
        }

        /// <summary>The company can still take this focus: it has none yet, or one and the level for a second (round 7).</summary>
        public static bool FocusOpen(Progress p, ResearchDef d)
        {
            if (!d.focus) return true;
            var taken = Focuses(p);
            if (taken.Contains(d.id) || taken.Count == 0) return true;
            return taken.Count == 1 && (p?.level ?? 1) >= Research.SECOND_FOCUS_LEVEL;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Effects
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The weight of the damaged-pallet card in the random draw.</summary>
        public static double DamagedWeight(GameState s) => (Has(s, "wrap") ? Research.WRAP_DAMAGED : 1) * PerkSystem.DamagedWeight(s);

        /// <summary>The weight of the forklift-breakdown card in the random draw.</summary>
        public static double BreakdownWeight(GameState s) => (Has(s, "maintenance") ? Research.MAINTENANCE_BREAKDOWN : 1) * PerkSystem.BreakdownWeight(s);

        /// <summary>The weight of the rush-order card in the random draw.</summary>
        public static double RushWeight(GameState s) => Has(s, "same-day") ? Research.SAME_DAY_RUSH : 1;

        /// <summary>The chance of an accident at a near miss.</summary>
        public static double AccidentFactor(GameState s) => (Has(s, "near-miss") ? Research.NEAR_MISS_ACCIDENTS : 1) * PerkSystem.AccidentFactor(s);

        /// <summary>The reputation a late shipment costs.</summary>
        public static double LateReputationFactor(GameState s) => (Has(s, "eta-alerts") ? Research.ETA_LATE_REPUTATION : 1) * PerkSystem.LateReputationFactor(s);

        /// <summary>The reputation an on-time shipment builds.</summary>
        public static double OnTimeReputationFactor(GameState s) => (Has(s, "guarantee") ? Research.GUARANTEE_ON_TIME_REPUTATION : 1) * PerkSystem.OnTimeReputationFactor(s);

        /// <summary>The share an on-time shipment earns on top of its revenue (ECONOMY.onTimeBonusShare).</summary>
        public static double OnTimeBonusFactor(GameState s) => (Has(s, "focus-quality") ? Research.QUALITY_ON_TIME_BONUS : 1) * PerkSystem.OnTimeBonusFactor(s);

        /// <summary>The price of an express or rush order booked now (standard orders are not changed).</summary>
        public static double PriorityPayFactor(GameState s, Priority priority) => (priority != Priority.standard && Has(s, "focus-express") ? Research.EXPRESS_PAY : 1) * PerkSystem.PriorityPayFactor(s, priority);

        /// <summary>
        /// The site's modifiers with the finished projects' effects on them (SimContext.Make): check-in, docking, detention,
        /// scans and paperwork, handling, and the weather's slow-down. The same object back, untouched, with none finished.
        /// </summary>
        public static Modifiers Perked(GameState s, Modifiers m)
        {
            var done = s?.progress?.research?.done;
            if (done == null || done.Count == 0) return m;
            if (done.Contains("gate-cameras")) m.checkIn *= Research.GATE_CHECK_IN;
            if (done.Contains("yard-planning"))
            {
                m.checkIn *= Research.YARD_PLANNING_CHECK_IN;
                m.docking *= Research.YARD_PLANNING_DOCKING;
            }
            if (done.Contains("scanners")) m.scanPace *= Research.SCANNERS_PACE;
            if (done.Contains("dock-lights")) m.docking *= Research.DOCK_LIGHTS_DOCKING;
            if (done.Contains("booking-portal")) m.detention *= Research.PORTAL_DETENTION;
            if (done.Contains("focus-lean")) m.handling *= Research.LEAN_HANDLING;
            if (done.Contains("all-weather"))
            {
                // the weather's own factors are already in the modifiers: keep only part of each slow-down
                var wx = WeatherSystem.WeatherEffects(s);
                double Soften(double f) => f > 0 && f < 1 ? (1 - (1 - f) * Research.ALL_WEATHER_KEEPS) / f : 1;
                m.yardSpeed *= Soften(wx.yard);
                m.docking *= Soften(wx.docking);
                m.walk *= Soften(wx.walk);
            }
            return m;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Starting and finishing
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>What a project says while another is in hand (one project at a time).</summary>
        public const string WAITS = "Waits for the project in hand: one project at a time.";

        /// <summary>
        /// Why this project cannot be started now, or null when it can: finished already, in hand, another in hand, its
        /// network level, a focus already chosen, the focus it follows on from, the guided shift, or cash.
        /// </summary>
        public static string Blocker(GameState s, ResearchDef d)
        {
            var p = s.progress;
            var r = p.research;
            if (r != null && r.done.Contains(d.id)) return "Finished.";
            if (r?.current == d.id) return "In progress.";
            if (s.tutorial != null && s.tutorial.active) return "Opens once the guided shift is over.";
            string level = Blockers.LevelBlocker(p.level, d.tier);
            if (level != null) return level;
            string focus = Focus(p);
            if (!FocusOpen(p, d))
                return Focuses(p).Count >= 2
                    ? "The company has two focuses already: no more can be researched."
                    : $"Your company's focus is {Research.ById(focus).title}: only one focus can be researched before network level {Research.SECOND_FOCUS_LEVEL}.";
            if (d.needs != null && !Has(p, d.needs))
            {
                var need = Research.ById(d.needs);
                return focus != null && !Focuses(p).Contains(d.needs) ? $"Follows on from {need.title}, another focus." : $"Follows on from {need.title} (Company focus).";
            }
            if (r?.current != null) return WAITS;
            return Blockers.CashBlocker(s.economy.cash, d.cost, d.title);
        }

        /// <summary>Projects the company could take up at its level (not finished, not shut out by another focus); cash aside.</summary>
        public static int Open(Progress p)
        {
            int n = 0;
            foreach (var d in Research.PROJECTS)
            {
                if (Has(p, d.id) || p?.research?.current == d.id || d.tier > (p?.level ?? 1)) continue;
                if (!FocusOpen(p, d)) continue;
                if (d.needs != null && !Has(p, d.needs)) continue;
                n++;
            }
            return n;
        }

        /// <summary>Sim seconds a project takes.</summary>
        public static double Duration(ResearchDef d) => Format.SimSecondsFromGameMinutes(d.hours * 60);

        /// <summary>Start a project: paid now from the company's cash (a purchase), ready after its hours.</summary>
        public static string Start(SimContext ctx, string id)
        {
            var s = ctx.s;
            var d = Research.ById(id);
            if (d == null) return "Unknown project.";
            string why = Blocker(s, d);
            if (why != null) return why;
            var r = s.progress.research ??= new ResearchState();
            Helpers.Spend(ctx, d.cost, $"Research: {d.title}", LedgerKind.purchase);
            r.current = d.id;
            r.startedAt = s.time;
            r.readyAt = s.time + Duration(d);
            r.paid = d.cost;
            return null;
        }

        /// <summary>The project in hand is ready now: it joins the finished ones. Returns it, or null when none is due.</summary>
        public static ResearchDef FinishDue(Progress p, double now)
        {
            var r = p?.research;
            if (r?.current == null || r.readyAt == null || now < r.readyAt.Value) return null;
            var d = Research.ById(r.current);
            if (!r.done.Contains(r.current)) r.done.Add(r.current);
            r.current = null;
            r.startedAt = null;
            r.readyAt = null;
            r.paid = null;
            return d;
        }
    }
}
