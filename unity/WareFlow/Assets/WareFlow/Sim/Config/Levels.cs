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
    /// themselves: the work comes from the contracts the player signs.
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
            public const int version = 2;
            public const double first = 3000;
            public const double growth = 2.6;
            public const double roundTo = 100;
        }

        /// <summary>Total XP for each level (level 1 first) under earlier curves, by XP_CURVE version. 1: WareFlow 1.5.2 and before.</summary>
        public static readonly Dictionary<int, double[]> PAST_LEVEL_XP = new Dictionary<int, double[]>
        {
            [1] = new double[] { 0, 1200, 3500, 8500 },
        };

        /// <summary>Total XP needed to reach `level` on the current curve.</summary>
        public static double LevelXp(int level)
        {
            if (level <= 1) return 0;
            return MathUtil.Round((XP_CURVE.first * (JsMath.Pow(XP_CURVE.growth, level - 1) - 1)) / (XP_CURVE.growth - 1) / XP_CURVE.roundTo) * XP_CURVE.roundTo;
        }

        static LevelDef L(int level, string name, string unlockText) => new LevelDef { level = level, name = name, unlockText = unlockText, xp = LevelXp(level) };

        public static readonly List<LevelDef> LEVELS = new List<LevelDef>
        {
            L(1, "Southfield Depot", "A small van unit with two docks and two forklifts, and two clients already signed."),
            L(2, "Riverside Hub", "Electronics and machine parts. Grow your unit into a warehouse (65 reputation) for lorries and medium contracts, or open Riverside Hub."),
            L(3, "Eastport Cold Chain", "Frozen food (build a cold room to take it on). Grow a warehouse into a distribution centre (75 reputation) for artics and large contracts, or open Eastport Cold Chain."),
            L(4, "Regional Distribution Center", "Major contract offers at distribution centres and hazardous goods. The Regional Distribution Center can open (82 reputation)."),
        };

        public static LevelDef LevelDef(int level) => LEVELS[Math.Max(0, Math.Min(LEVELS.Count - 1, level - 1))];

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
