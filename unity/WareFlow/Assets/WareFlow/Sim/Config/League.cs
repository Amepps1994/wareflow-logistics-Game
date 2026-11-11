using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    /// <summary>A rival firm in a league division: what it is like, and the figures its months are made from.</summary>
    public sealed class RivalDef
    {
        public string name;
        /// <summary>What sort of firm it is, in a few words (the league table's tooltip).</summary>
        public string style;
        /// <summary>Its usual share of shipments on time, and how far a month's form moves it either way.</summary>
        public double onTime;
        public double swing;
        /// <summary>Its usual reputation.</summary>
        public double reputation;
        /// <summary>Accidents in an average month.</summary>
        public double accidents;
        /// <summary>Its shipments a month, as a share of the division's (League.DIVISIONS volume), and how much that grows a month.</summary>
        public double size;
        public double growth;
    }

    public sealed class DivisionDef
    {
        public string name;
        /// <summary>The network levels that play in it (the lowest and the highest).</summary>
        public int fromLevel;
        public int toLevel;
        /// <summary>A rival of size 1's shipments in a month.</summary>
        public double volume;
        /// <summary>What first, second and third place pay at the end of a month.</summary>
        public double[] prizes;
        /// <summary>What each quarterly award pays.</summary>
        public double award;
        public RivalDef[] rivals;
    }

    public sealed class AwardDef
    {
        public string id;
        public string title;
        /// <summary>What it is given for, in a sentence.</summary>
        public string detail;
    }

    /// <summary>
    /// The trade league (round 3, new game elements): every month of the site calendar (a game week) the company is scored
    /// against four rival firms in its division, and every three months the trade's awards are given out. A firm's score
    /// is its service and its size: the share of its shipments on time, its reputation, its safety and its volume
    /// (League.Score). The rivals are
    /// not simulated warehouses: each month's figures are made from the career's seed (never the game's own random
    /// numbers), around what that firm is like, with a form that carries from month to month. The division follows the
    /// network level at the start of each month (a company that levels up plays in the higher division from the next
    /// month), so a growing company meets stronger rivals.
    /// </summary>
    public static class League
    {
        /// <summary>Game days in a league month (a month of the site calendar).</summary>
        public const int MONTH_DAYS = Weather.CALENDAR.daysPerMonth;
        /// <summary>A company month with fewer shipments than this is not ranked.</summary>
        public const int MIN_SHIPMENTS = 25;
        /// <summary>Months kept in the record (the awards look at the last three).</summary>
        public const int KEEP_MONTHS = 12;
        /// <summary>Reputation a month's win brings, besides its prize.</summary>
        public const double WIN_REPUTATION = 1;
        /// <summary>
        /// The score's parts: on time (share), reputation (0-100), safety (none to SAFETY_ACCIDENTS accidents) and volume
        /// (shipments against the division's month, DivisionDef.volume, full marks at it or more), so a quiet month of a
        /// few shipments all on time does not top the table.
        /// </summary>
        public const double W_ON_TIME = 50;
        public const double W_REPUTATION = 25;
        public const double W_SAFETY = 10;
        public const double W_VOLUME = 15;
        public const double SAFETY_ACCIDENTS = 4;

        static RivalDef R(string name, string style, double onTime, double swing, double reputation, double accidents, double size, double growth) =>
            new RivalDef { name = name, style = style, onTime = onTime, swing = swing, reputation = reputation, accidents = accidents, size = size, growth = growth };

        public static readonly DivisionDef[] DIVISIONS =
        {
            new DivisionDef
            {
                name = "Southfield & District League", fromLevel = 1, toLevel = 1, volume = 320, prizes = new double[] { 2500, 1200, 600 }, award = 3000,
                rivals = new[]
                {
                    R("Hollins Haulage", "A family carrier with a yard by the ring road: steady, never quick.", 0.88, 0.03, 74, 1.0, 0.8, 0),
                    R("Quickstep Couriers", "Vans everywhere and promises to match; the paperwork trails behind.", 0.86, 0.04, 70, 0.7, 1.1, 0.02),
                    R("Meadow Lane Storage", "A small, tidy store with a loyal list of clients.", 0.91, 0.02, 78, 0.3, 0.6, 0),
                    R("Brightline 3PL", "A young firm in a hurry, growing month on month.", 0.87, 0.04, 72, 0.8, 0.7, 0.08),
                },
            },
            new DivisionDef
            {
                name = "Regional Logistics League", fromLevel = 2, toLevel = 3, volume = 900, prizes = new double[] { 6000, 3000, 1500 }, award = 6000,
                rivals = new[]
                {
                    R("Northgate Freight", "Big sheds by the motorway and a fleet to fill them.", 0.91, 0.03, 80, 1.2, 1.3, 0.02),
                    R("Kestrel Logistics", "The careful one: fewer clients, kept for years.", 0.94, 0.02, 85, 0.5, 0.9, 0.01),
                    R("Brightline 3PL", "Grown up fast and still hungry.", 0.92, 0.03, 82, 0.7, 1.0, 0.05),
                    R("Union Haulage", "An old name living on its contracts; good months and bad.", 0.89, 0.05, 78, 1.5, 1.2, -0.01),
                },
            },
            new DivisionDef
            {
                name = "National Logistics League", fromLevel = 4, toLevel = 5, volume = 2000, prizes = new double[] { 12000, 6000, 3000 }, award = 12000,
                rivals = new[]
                {
                    R("Atlas Distribution", "The market leader: a hundred sites and a name every client knows.", 0.95, 0.02, 88, 0.8, 1.5, 0.01),
                    R("Kestrel Logistics", "Still careful, now national.", 0.95, 0.02, 89, 0.5, 1.0, 0.01),
                    R("Meridian Supply Chain", "A newcomer with a parent company's money behind it.", 0.93, 0.03, 86, 0.9, 1.3, 0.03),
                    R("Brightline 3PL", "The upstart that never stopped growing.", 0.94, 0.03, 87, 0.6, 1.2, 0.03),
                },
            },
            // round 7, the national stage: the top flight, from network level 6 (Config/Levels). Every rival is a national name
            // at its best, the volume asks for a big network, and the prizes match.
            new DivisionDef
            {
                name = "Premier Logistics League", fromLevel = 6, toLevel = 99, volume = 3600, prizes = new double[] { 20000, 10000, 5000 }, award = 20000,
                rivals = new[]
                {
                    R("Atlas Distribution", "Still the market leader, and it means to stay there.", 0.96, 0.02, 90, 0.7, 1.4, 0.01),
                    R("Continental Freight", "Road, rail and sea under one roof: the giant from across the water.", 0.95, 0.02, 89, 0.9, 1.6, 0.02),
                    R("Kestrel Logistics", "Thirty years without losing a client it wanted to keep.", 0.97, 0.01, 91, 0.4, 0.9, 0.01),
                    R("Meridian Supply Chain", "Bought its way up and learned to run it.", 0.95, 0.03, 88, 0.8, 1.3, 0.02),
                },
            },
        };

        /// <summary>The division index of the National Logistics League (the "big league" achievement asks for it or higher).</summary>
        public const int NATIONAL_DIVISION = 2;

        /// <summary>The division a company at this network level plays in.</summary>
        public static int DivisionOf(int level)
        {
            for (int i = 0; i < DIVISIONS.Length; i++)
                if (level >= DIVISIONS[i].fromLevel && level <= DIVISIONS[i].toLevel) return i;
            return level < 1 ? 0 : DIVISIONS.Length - 1;
        }

        /// <summary>The quarterly awards, given after every third month (December, March, June and September).</summary>
        public static readonly AwardDef[] AWARDS =
        {
            new AwardDef { id = "operator", title = "Operator of the quarter", detail = "The best average league score over the three months." },
            new AwardDef { id = "on-time", title = "On-time award", detail = "The highest share of shipments on time over the three months." },
            new AwardDef { id = "safety", title = "Safety award", detail = "The fewest accidents over the three months (the better on-time share between equals)." },
            new AwardDef { id = "improved", title = "Most improved", detail = "The biggest rise in league score from the first month of the quarter to the last." },
        };

        /// <summary>
        /// A month's league score, 0-100: W_ON_TIME for every shipment on time, W_REPUTATION at a reputation of 100,
        /// W_SAFETY for a month without an accident (less a share for each, none at SAFETY_ACCIDENTS), and W_VOLUME for a
        /// month's volume of the division's size or more (`volume`, 0-1: Volume).
        /// </summary>
        public static double Score(int shipments, int late, double reputation, int accidents, double volume) =>
            ScoreOf(shipments > 0 ? Math.Max(0, shipments - late) / (double)shipments : 0, reputation, accidents, volume);

        /// <summary>The same from the share on time (0-1).</summary>
        public static double ScoreOf(double onTime, double reputation, int accidents, double volume)
        {
            double safety = Math.Max(0, 1 - accidents / SAFETY_ACCIDENTS);
            return JsMath.Round((W_ON_TIME * onTime + W_REPUTATION * Math.Max(0, Math.Min(100, reputation)) / 100 + W_SAFETY * safety + W_VOLUME * Math.Max(0, Math.Min(1, volume))) * 10) / 10;
        }

        /// <summary>
        /// A month's volume against the division's, 0-1: shipments over DivisionDef.volume, or for a month still running
        /// the pace so far (`share` of the month gone, counted from a day in, so the first hours do not swing it).
        /// </summary>
        public static double Volume(int shipments, int division, double share = 1)
        {
            double expected = DIVISIONS[division].volume * Math.Max(1.0 / MONTH_DAYS, Math.Min(1, share));
            return expected > 0 ? Math.Min(1, shipments / expected) : 0;
        }

        /// <summary>A career month (0-based) as the calendar names it: "October".</summary>
        public static string MonthName(int month) => Weather.MONTHS[(Weather.CALENDAR.startMonth + month) % 12];

        /// <summary>The first and last game day of a career month.</summary>
        public static int FirstDay(int month) => month * MONTH_DAYS + 1;
        public static int LastDay(int month) => (month + 1) * MONTH_DAYS;

        /// <summary>The career month a game day falls in.</summary>
        public static int MonthOf(int day) => Math.Max(0, day - 1) / MONTH_DAYS;

        /// <summary>A quarter ends with this month (the third of each three).</summary>
        public static bool QuarterEnds(int month) => (month + 1) % 3 == 0;

        /// <summary>"October to December" for the quarter ending with this month.</summary>
        public static string QuarterName(int lastMonth) => $"{MonthName(lastMonth - 2)} to {MonthName(lastMonth)}";
    }
}
