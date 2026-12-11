using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    public sealed class LevelDef
    {
        public int level;
        /// <summary>Network milestone name shown in the UI.</summary>
        public string name;
        /// <summary>Total XP needed to reach this level (LevelXp).</summary>
        public double xp;
        public string unlockText;
    }

    /// <summary>
    /// Network levels (the original `config/levels.ts`). XP comes from completed shipments, mostly from on-time ones;
    /// each level opens bigger contract offers, new kinds of goods and the next site. Levels never add traffic by
    /// themselves: the work comes from the contracts the player signs. Round 7 adds levels 5 to 10, the national stage
    /// (NATIONAL_XP; what each opens: UiModel/CareerViews), and a perk point with every level from 2 (Config/Perks).
    /// </summary>
    public static class Levels
    {
        /// <summary>XP per pallet of a completed shipment (late ones earn a quarter), half as much again for rush orders.</summary>
        public static class XP_PER_PALLET
        {
            public const double onTime = 12;
            public const double late = 3;
            public const double rushMult = 1.5;
        }

        /// <summary>
        /// The XP each level asks for. Level 2 takes `first`; each step after that is `growth` times the one before.
        /// `version` is written into each career (Progress.xpCurve); when the numbers change, bump it and add the
        /// totals it replaces to PAST_LEVEL_XP.
        /// </summary>
        public static class XP_CURVE
        {
            public const int version = 3;
            public const double first = 3000;
            public const double growth = 2.6;
            public const double roundTo = 100;
        }

        /// <summary>
        /// Total XP for each level (level 1 first) under earlier curves, by XP_CURVE version. 1: WareFlow 1.5.2 and before.
        /// 2: WareFlow 1.5.3 until audit 2.10 (the curve's levels 1 to 4, and round 7's NATIONAL_XP as it was until then).
        /// </summary>
        public static readonly Dictionary<int, double[]> PAST_LEVEL_XP = new Dictionary<int, double[]>
        {
            [1] = new double[] { 0, 1200, 3500, 8500 },
            [2] = new double[] { 0, 3000, 10800, 31100, 70000, 120000, 185000, 265000, 360000, 480000 },
        };

        /// <summary>The levels the curve sets (1 to 4, one for each site); the national stage's come from NATIONAL_XP.</summary>
        public const int CURVE_LEVELS = 4;

        /// <summary>
        /// Round 7, the national stage: the total XP for levels 5 to 10. A table, not the curve, whose 2.6 times a step would
        /// put level 10 past thirty million XP: each step here is longer than the one before, so a network of two to four sites
        /// takes about a week of game days a level, the last ones more. Audit 2.10 (ECON-XP): the table was 70,000 / 120,000 /
        /// 185,000 / 265,000 / 360,000 / 480,000 until 2.10, and the career's players (`wareflow-sim career`, 4 seeds, 14,000
        /// to 18,000 XP a day from level 5) went up a national level every 3 to 8 days and reached level 10 by day 32 to 36;
        /// with this table every 5 to 12 days, level 10 near day 50. Levels 1 to 4 are the curve's, as before; a career saved
        /// under the old table keeps its level and its share of the way to the next (XP_CURVE.version 3, PAST_LEVEL_XP[2]).
        /// </summary>
        public static readonly double[] NATIONAL_XP = { 75000, 160000, 270000, 410000, 580000, 780000 };

        /// <summary>Total XP needed to reach `level` on the current curve (and NATIONAL_XP past CURVE_LEVELS).</summary>
        public static double LevelXp(int level)
        {
            if (level <= 1) return 0;
            if (level > CURVE_LEVELS) return NATIONAL_XP[Math.Min(NATIONAL_XP.Length, level - CURVE_LEVELS) - 1];
            return MathUtil.Round((XP_CURVE.first * (JsMath.Pow(XP_CURVE.growth, level - 1) - 1)) / (XP_CURVE.growth - 1) / XP_CURVE.roundTo) * XP_CURVE.roundTo;
        }

        static LevelDef L(int level, string name, string unlockText) => new LevelDef { level = level, name = name, unlockText = unlockText, xp = LevelXp(level) };

        public static readonly List<LevelDef> LEVELS = new List<LevelDef>
        {
            L(1, "Southfield Depot", "A small van unit with two docks and two forklifts, and two clients already signed."),
            L(2, "Riverside Hub", "Electronics and machine parts. Grow your unit into a warehouse (65 reputation) for lorries and medium contracts, or open Riverside Hub."),
            L(3, "Eastport Cold Chain", "Frozen food (build a cold room to take it on). Grow a warehouse into a distribution centre (75 reputation) for artics and large contracts, or open Eastport Cold Chain."),
            L(4, "Regional Distribution Center", "Major contract offers at distribution centres and hazardous goods. The Regional Distribution Center can open (82 reputation)."),
            // round 7, the national stage: no new site each, but what CareerViews.Unlocks lists (bigger contracts, the Premier
            // division, a second company focus, a fourth offer, the hall of fame) and a perk point (Config/Perks) with each
            L(5, "National Network", "National contract offers at distribution centres: bigger and better paid than major ones, on tighter windows. The second row of perks opens, with a perk point to spend (Goals tab)."),
            L(6, "Premier Operator", "The Premier Logistics League from the next month: the country's best firms and the biggest prizes. A perk point to spend (Goals tab)."),
            L(7, "Logistics Group", "The research programme takes a second company focus, with its follow-on. A perk point to spend (Goals tab)."),
            // audit 2.10 (ECON-L9): the fourth offer at level 8 and flagship contracts at level 9 (Contracts.FOUR_OFFERS_LEVEL, FLAGSHIP_LEVEL)
            L(8, "Market Leader", "Every site keeps four contract offers open at a time instead of three. The top row of perks opens, with a perk point to spend (Goals tab)."),
            L(9, "Industry Champion", "Flagship contract offers at distribution centres, the largest the trade has. A perk point to spend (Goals tab)."),
            L(10, "Hall of Fame", "The top of the career: a place in the trade's hall of fame, and the last perk point (Goals tab)."),
        };

        public static LevelDef LevelDef(int level) => LEVELS[Math.Max(0, Math.Min(LEVELS.Count - 1, level - 1))];

        /// <summary>
        /// Round 8: the hall of fame's stars past the top level. Each STAR_XP of XP past level 10 is a star, paying its prize
        /// (StarPrize) and, while the perk board has perks left, a perk point (Perks.STAR_POINTS); Network.CheckHallStars tells
        /// each once. STAR_XP stays as it was when the levels' XP rose in audit 2.10, so a hall of fame career's stars and perk
        /// points carry over exactly (CarryXp keeps the XP past the top as it is).
        /// </summary>
        public const double STAR_XP = 60000;

        /// <summary>
        /// A star's prize: STAR_PRIZE_SHARE of the company's revenue in the last month of the site calendar (every site
        /// together, as the board's targets pay: Board.REWARD_SHARE), rounded to $250 and at least STAR_PRIZE_MIN. Audit 2.10
        /// (ECON-RUNAWAY): a flat $25,000 until 2.10, the one flat prize that kept paying a company past level 10 however rich.
        /// </summary>
        public const double STAR_PRIZE_SHARE = 0.015;
        public const double STAR_PRIZE_MIN = 5000;

        /// <summary>The prize a star pays after a month with this revenue (STAR_PRIZE_SHARE).</summary>
        public static double StarPrize(double lastMonthRevenue) => Math.Max(STAR_PRIZE_MIN, JsMath.Round(lastMonthRevenue * STAR_PRIZE_SHARE / 250) * 250);

        /// <summary>The ledger label's start for a star's prize (FinanceViews.IsReward counts it).</summary>
        public const string STAR_REWARD = "Hall of fame star ";

        /// <summary>Total XP that earns star `n` (1-based).</summary>
        public static double StarXp(int n) => LevelXp(LEVELS.Count) + STAR_XP * n;

        /// <summary>Stars earned at this level and XP (none below the top level).</summary>
        public static int HallStars(int level, double xp) =>
            level < LEVELS.Count ? 0 : Math.Max(0, (int)Math.Floor((xp - LevelXp(LEVELS.Count)) / STAR_XP));

        /// <summary>
        /// A career's XP carried over from the curve `from` (totals per level) to the current one. It keeps its level
        /// and the same share of the way to the next level, so its bar stands where it did; at the top level the XP
        /// past the top total carries over as it is. A level the old totals have no entry for keeps its XP.
        /// </summary>
        public static double CarryXp(int level, double xp, double[] from)
        {
            int lvl = Math.Max(1, Math.Min(LEVELS.Count, (int)MathUtil.Round(level)));
            if (lvl - 1 >= from.Length) return xp;
            double oldFrom = from[lvl - 1];
            double newFrom = LevelXp(lvl);
            bool hasTo = lvl < from.Length;
            double oldTo = hasTo ? from[lvl] : 0;
            if (lvl >= LEVELS.Count || !hasTo || oldTo <= oldFrom) return Math.Max(newFrom, newFrom + (xp - oldFrom));
            double share = Math.Max(0, Math.Min(1, (xp - oldFrom) / (oldTo - oldFrom)));
            return MathUtil.Round(newFrom + share * (LevelXp(lvl + 1) - newFrom));
        }

        /// <summary>
        /// Bring a saved career's XP onto the current curve, once: a career without Progress.xpCurve was earned under
        /// version 1. Returns true when it changed anything.
        /// </summary>
        public static bool UpgradeXpCurve(Progress progress)
        {
            int v = progress.xpCurve ?? 1;
            if (v == XP_CURVE.version) return false;
            if (PAST_LEVEL_XP.TryGetValue(v, out var from)) progress.xp = CarryXp(progress.level, progress.xp, from);
            progress.xpCurve = XP_CURVE.version;
            return true;
        }
    }
}
