using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    /// <summary>One firm's figures for a league month, so far or in full.</summary>
    public sealed class LeagueFigures
    {
        public int shipments;
        public int late;
        public double reputation;
        public int accidents;
        /// <summary>
        /// A rival's month so far keeps its whole month's share on time (a few shipments into a month would round it to
        /// 100% or 75%); null for the company and for whole months, whose share is their shipments and late ones.
        /// </summary>
        public double? onTime;

        /// <summary>The month's volume against the division's, 0-1 (League.Volume): its pace so far while it runs.</summary>
        public double volume;

        public double OnTimeShare => onTime ?? (shipments > 0 ? Math.Max(0, shipments - late) / (double)shipments : 0);
        public double Score => League.ScoreOf(OnTimeShare, reputation, accidents, volume);
    }

    /// <summary>
    /// The trade league's arithmetic (Config/League): the rivals' months, made from the career's seed alone (a hash, never
    /// the game's random numbers, so the league moves nothing else), the company's months from its day records, the
    /// standings of a month so far, and closing a month: its places, its prizes and every third month the awards
    /// (Network.CheckLeague does the paying and the telling).
    /// </summary>
    public static class LeagueSystem
    {
        /// <summary>How the books name the league's prizes and awards ("Prize: Regional Logistics League, March, 1st").</summary>
        public const string PRIZE = "Prize: ";

        /// <summary>The company's name in the league table and the trade's notices.</summary>
        public const string COMPANY = "WareFlow Logistics";

        /// <summary>A number in [0, 1) from the seed and three indices: the same numbers every time (a 32-bit mix).</summary>
        public static double Hash01(int seed, int a, int b, int c)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u;
                h ^= (uint)a * 0x85EBCA77u;
                h = (h << 13) | (h >> 19);
                h ^= (uint)b * 0xC2B2AE3Du;
                h = (h << 17) | (h >> 15);
                h ^= (uint)c * 0x27D4EB2Fu;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h / 4294967296.0;
            }
        }

        /// <summary>A number in [-1, 1).</summary>
        static double Signed(int seed, int a, int b, int c) => Hash01(seed, a, b, c) * 2 - 1;

        /// <summary>A rival's form in a month, -1 to 1: most of this month's luck and some of last month's.</summary>
        public static double Form(int seed, int division, int rival, int month) =>
            0.65 * Signed(seed, division * 16 + rival, month, 1) + 0.35 * Signed(seed, division * 16 + rival, month - 1, 1);

        /// <summary>A rival's whole month.</summary>
        public static LeagueFigures RivalMonth(int seed, int division, int rival, int month)
        {
            var div = League.DIVISIONS[division];
            var r = div.rivals[rival];
            int key = division * 16 + rival;
            double form = Form(seed, division, rival, month);
            double onTime = Math.Max(0.6, Math.Min(0.995, r.onTime + r.swing * form));
            double reputation = Math.Max(30, Math.Min(99, r.reputation + 4 * form + 2 * Signed(seed, key, month, 2)));
            int shipments = (int)JsMath.Round(div.volume * r.size * Math.Pow(1 + r.growth, Math.Min(month, 24)) * (1 + 0.12 * Signed(seed, key, month, 3)));
            int late = (int)JsMath.Round(shipments * (1 - onTime));
            int accidents = 0;
            for (int k = 0; k < 4; k++)
                if (Hash01(seed, key, month, 10 + k) < r.accidents / 4) accidents++;
            return new LeagueFigures { shipments = shipments, late = late, reputation = JsMath.Round(reputation * 10) / 10, accidents = accidents, volume = League.Volume(shipments, division) };
        }

        /// <summary>A rival's month so far, `share` of the way through it (0-1): its shipments and accidents in proportion.</summary>
        public static LeagueFigures RivalSoFar(int seed, int division, int rival, int month, double share)
        {
            var m = RivalMonth(seed, division, rival, month);
            if (share >= 1) return m;
            share = Math.Max(0, share);
            int shipments = (int)Math.Floor(m.shipments * share);
            return new LeagueFigures
            {
                shipments = shipments,
                late = (int)JsMath.Round(shipments * (1 - m.OnTimeShare)),
                reputation = m.reputation,
                accidents = (int)Math.Floor(m.accidents * share + 1e-9),
                onTime = m.OnTimeShare,
                // its pace: the whole month's volume share
                volume = m.volume,
            };
        }

        /// <summary>
        /// The division `month` is played in: the one set when the month before it closed (the network level then); with
        /// none set, the local league for a career's first month (every career starts at level 1, and a level-up in it
        /// is a promotion for the next), else the network level now (a career from before the league).
        /// </summary>
        public static int DivisionNow(Progress p, int month) => p.league?.division ?? (month == 0 ? 0 : League.DivisionOf(p.level));

        /// <summary>The seed the league's rivals are made from: the career's (its first site's).</summary>
        public static int SeedOf(IList<GameState> states) => states.Count > 0 ? states[0].seed : 0;

        /// <summary>
        /// The company's figures for a month: every site's closed days in it (their day records), and today's work so far
        /// when today is in it; its reputation now; its accidents (the sites keep the days of their last few).
        /// </summary>
        public static LeagueFigures CompanyMonth(IList<GameState> states, int month)
        {
            int first = League.FirstDay(month), last = League.LastDay(month);
            var f = new LeagueFigures { reputation = states.Count > 0 ? states[0].reputation : 0 };
            foreach (var s in states)
            {
                foreach (var d in s.economy.days)
                {
                    if (d.day < first || d.day > last) continue;
                    f.shipments += d.shipments;
                    f.late += d.late;
                }
                if (s.day >= first && s.day <= last)
                {
                    f.shipments += s.metrics.completedToday;
                    f.late += s.metrics.lateToday;
                }
                var acc = s.safety?.accidentDays;
                if (acc != null)
                    foreach (int d in acc)
                        if (d >= first && d <= last) f.accidents++;
            }
            return f;
        }

        /// <summary>How far through a month the clock is, 0-1.</summary>
        public static double MonthShare(int month, double time)
        {
            double start = (League.FirstDay(month) - 1) * DAY_SIM_SECONDS;
            return Math.Max(0, Math.Min(1, (time - start) / (League.MONTH_DAYS * DAY_SIM_SECONDS)));
        }

        static LeagueRow Row(string name, LeagueFigures f, bool you) => new LeagueRow
        {
            name = name,
            you = you ? true : (bool?)null,
            shipments = f.shipments,
            late = f.late,
            reputation = JsMath.Round(f.reputation * 10) / 10,
            accidents = f.accidents,
            score = f.Score,
            onTime = JsMath.Round(f.OnTimeShare * 1000) / 1000,
            volume = JsMath.Round(f.volume * 1000) / 1000,
        };

        /// <summary>
        /// A month's table, best first: the four rivals of the division and the company (`company`'s name), the company
        /// last of all while it has too few shipments to be ranked. `share` is how far through the month it is (1 once over).
        /// </summary>
        public static List<LeagueRow> Table(int seed, int division, int month, double share, LeagueFigures company, string companyName)
        {
            var rows = new List<LeagueRow>();
            var div = League.DIVISIONS[division];
            for (int i = 0; i < div.rivals.Length; i++) rows.Add(Row(div.rivals[i].name, RivalSoFar(seed, division, i, month, share), false));
            company.volume = League.Volume(company.shipments, division, share);
            var you = Row(companyName, company, true);
            rows.Sort((a, b) => b.score.CompareTo(a.score));
            if (Ranked(company)) Insert(rows, you);
            else rows.Add(you);
            return rows;
        }

        /// <summary>The company row goes above every rival it ties or beats.</summary>
        static void Insert(List<LeagueRow> rows, LeagueRow you)
        {
            int at = rows.FindIndex(r => you.score >= r.score);
            if (at < 0) rows.Add(you);
            else rows.Insert(at, you);
        }

        public static bool Ranked(LeagueFigures f) => f.shipments >= League.MIN_SHIPMENTS;

        /// <summary>The company's place in a table (1-based), or 0 when it is not ranked.</summary>
        public static int PlaceOf(List<LeagueRow> rows, bool ranked)
        {
            if (!ranked) return 0;
            int i = rows.FindIndex(r => r.you == true);
            return i < 0 ? 0 : i + 1;
        }

        /// <summary>"1st", "2nd", "3rd", "4th", "5th".</summary>
        public static string Ordinal(int n) => n == 1 ? "1st" : n == 2 ? "2nd" : n == 3 ? "3rd" : $"{n}th";

        // -------------------------------------------------------------------------------------------------------------
        // The quarterly awards
        // -------------------------------------------------------------------------------------------------------------

        public sealed class AwardResult
        {
            public AwardDef award;
            /// <summary>The winner's name, and whether it is the company.</summary>
            public string winner;
            public bool you;
            /// <summary>The winning figure, in words ("94.1 average", "97% on time", "no accidents", "+6.2").</summary>
            public string figure;
        }

        sealed class Contender
        {
            public string name;
            public bool you;
            public List<LeagueFigures> months;
        }

        /// <summary>
        /// The awards for the quarter ending with `lastMonth`, in the division of that month: the company's three months
        /// are the ones the league has on record (each month its own figures); the company contends only when it was ranked
        /// in at least two of them. Null when the record does not hold the quarter's last month.
        /// </summary>
        public static List<AwardResult> Awards(int seed, LeagueState lg, int lastMonth, string companyName)
        {
            var end = lg?.months?.FindLast(m => m.month == lastMonth);
            if (end == null) return null;
            int division = end.division;
            var div = League.DIVISIONS[division];
            var all = new List<Contender>();
            for (int i = 0; i < div.rivals.Length; i++)
            {
                var c = new Contender { name = div.rivals[i].name, months = new List<LeagueFigures>() };
                for (int m = lastMonth - 2; m <= lastMonth; m++) c.months.Add(RivalMonth(seed, division, i, m));
                all.Add(c);
            }
            var mine = new List<LeagueFigures>();
            int ranked = 0;
            for (int m = lastMonth - 2; m <= lastMonth; m++)
            {
                var rec = lg.months.FindLast(x => x.month == m);
                var row = rec?.rows.Find(r => r.you == true);
                if (row == null) continue;
                var f = new LeagueFigures { shipments = row.shipments, late = row.late, reputation = row.reputation, accidents = row.accidents, volume = row.volume };
                if (Ranked(f)) ranked++;
                mine.Add(f);
            }
            if (ranked >= 2) all.Insert(0, new Contender { name = companyName, you = true, months = mine });
            var o = new List<AwardResult>();
            foreach (var a in League.AWARDS)
            {
                Contender best = null;
                double bestKey = double.NegativeInfinity;
                foreach (var c in all)
                {
                    double key = AwardKey(a.id, c.months);
                    // the company first in the list, so it keeps a tie
                    if (best == null || key > bestKey + 1e-9)
                    {
                        best = c;
                        bestKey = key;
                    }
                }
                o.Add(new AwardResult { award = a, winner = best.name, you = best.you, figure = AwardFigure(a.id, best.months) });
            }
            return o;
        }

        static double AvgScore(List<LeagueFigures> ms)
        {
            double sum = 0;
            foreach (var m in ms) sum += m.Score;
            return ms.Count > 0 ? sum / ms.Count : 0;
        }

        static (int shipments, int late, int accidents) Totals(List<LeagueFigures> ms)
        {
            int s = 0, l = 0, a = 0;
            foreach (var m in ms)
            {
                s += m.shipments;
                l += m.late;
                a += m.accidents;
            }
            return (s, l, a);
        }

        /// <summary>Higher is better for every award.</summary>
        static double AwardKey(string id, List<LeagueFigures> ms)
        {
            var t = Totals(ms);
            double onTime = t.shipments > 0 ? (t.shipments - t.late) / (double)t.shipments : 0;
            switch (id)
            {
                case "operator": return AvgScore(ms);
                case "on-time": return onTime;
                case "safety": return -t.accidents * 10 + onTime;
                case "improved": return ms.Count >= 2 ? ms[ms.Count - 1].Score - ms[0].Score : double.NegativeInfinity;
                default: return 0;
            }
        }

        static string AwardFigure(string id, List<LeagueFigures> ms)
        {
            var t = Totals(ms);
            switch (id)
            {
                case "operator": return $"{Js.S(JsMath.Round(AvgScore(ms) * 10) / 10)} average score";
                case "on-time": return $"{Js.S(JsMath.Round((t.shipments > 0 ? (t.shipments - t.late) / (double)t.shipments : 0) * 1000) / 10)}% on time";
                case "safety": return t.accidents == 0 ? "no accidents" : t.accidents == 1 ? "1 accident" : $"{t.accidents} accidents";
                case "improved":
                {
                    double d = ms.Count >= 2 ? JsMath.Round((ms[ms.Count - 1].Score - ms[0].Score) * 10) / 10 : 0;
                    return $"{(d >= 0 ? "+" : "")}{Js.S(d)} points";
                }
                default: return "";
            }
        }
    }
}
