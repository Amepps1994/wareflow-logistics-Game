using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    public sealed class BreakroomLevelDef
    {
        public int level;
        public string name;
        /// <summary>Seats in the break area at this level (the room as built has BREAK_SEATS[0]).</summary>
        public int seats;
        public double cost;
        public int requiresSize;
        public string blurb;
    }

    /// <summary>
    /// Staff welfare (the original `config/welfare.ts`): how the people on site are looked after, and what it does to
    /// their work. Welfare is a score from 0 to 100, read from the site every tick (staffSystem.siteWelfare), and sets
    /// a pace multiplier for everyone's own work: neutral at 60, a few per cent either way at the extremes.
    /// </summary>
    public static class Welfare
    {
        public static readonly List<BreakroomLevelDef> BREAKROOM_LEVELS = new List<BreakroomLevelDef>
        {
            new BreakroomLevelDef { level = 1, name = "Staff breakroom", seats = 12, cost = 5000, requiresSize = 2, blurb = "a glazed room with a kitchen counter, a fridge and a vending machine" },
            new BreakroomLevelDef { level = 2, name = "Welfare suite", seats = 16, cost = 9000, requiresSize = 3, blurb = "a sofa, a television and a water cooler, lockers for every crew" },
        };

        /// <summary>Seats in the break area by breakroom level (0: the corner by the staff door as built).</summary>
        public static readonly int[] BREAK_SEATS = { 8, 12, 16 };

        public static int BreakSeats(double level) => BREAK_SEATS[Math.Max(0, Math.Min(BREAKROOM_LEVELS.Count, (int)MathUtil.Round(level)))];

        public static class WELFARE
        {
            /// <summary>The break area as built: neutral, so a new site works at the pace the game was built on.</summary>
            public const double @base = 60;
            /// <summary>What each breakroom level adds.</summary>
            public static readonly double[] breakroom = { 0, 14, 24 };
            /// <summary>An operations manager on the roster.</summary>
            public const double manager = 6;
            /// <summary>Per person who parked on the road today, and the most that takes off.</summary>
            public const double roadEach = 3;
            public const double roadCap = 12;
            /// <summary>More people on break than seats.</summary>
            public const double crowded = 10;
            /// <summary>Pace multiplier: 1 at `neutral`, this much more or less per point.</summary>
            public const double neutral = 60;
            public const double perPoint = 0.002;
            /// <summary>The pace multiplier's range.</summary>
            public const double paceMin = 0.88;
            public const double paceMax = 1.08;
        }

        /// <summary>The pace multiplier a welfare score gives.</summary>
        public static double WelfarePaceOf(double score) => Math.Max(WELFARE.paceMin, Math.Min(WELFARE.paceMax, 1 + (score - WELFARE.neutral) * WELFARE.perPoint));
    }
}
