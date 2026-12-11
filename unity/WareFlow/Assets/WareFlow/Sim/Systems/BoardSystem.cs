using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;

namespace WareFlow.Sim.Systems
{
    /// <summary>A stretch of days' work, every site together: what the board's targets are sized from and measured on.</summary>
    public sealed class SpanFigures
    {
        public int shipments;
        public int late;
        public double net;
        public double revenue;
        public double penalties;
        public double xp;
        /// <summary>Days that had any record (closed, or today).</summary>
        public int days;

        public double OnTimeShare => shipments > 0 ? (shipments - late) / (double)shipments : 0;
    }

    /// <summary>
    /// The board's monthly targets (Config/Board): setting a month's three from the month before, measuring each, and
    /// judging the month. The network calls it (Network.CheckBoard); everything here reads the sites' records and the
    /// progress record, and nothing draws from the game's random stream.
    /// </summary>
    public static class BoardSystem
    {
        // -------------------------------------------------------------------------------------------------------------
        // Figures
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The XP a site's shipments earned on a day: today's running count, or the day's record.</summary>
        static double DayXp(GameState s, int day)
        {
            if (s.day == day) return s.metrics.xpToday ?? 0;
            var rec = s.economy.days.FindFirst(d => d.day == day);
            return rec?.xp ?? 0;
        }

        static bool HasDay(GameState s, int day) => s.day == day || s.economy.days.Exists(d => d.day == day);

        /// <summary>The company's work from day `from` to day `to` (both included), today's so far if it falls in them.</summary>
        public static SpanFigures Figures(IList<GameState> states, int from, int to)
        {
            var f = new SpanFigures();
            for (int day = Math.Max(1, from); day <= to; day++)
            {
                bool any = false;
                foreach (var s in states) any |= HasDay(s, day);
                if (!any) continue;
                f.days++;
                var p = Daily.DailyProgress(states, day);
                f.shipments += p.shipments;
                f.late += p.late;
                f.net += p.net;
                f.revenue += p.revenue;
                f.penalties += p.penalties;
                foreach (var s in states) f.xp += DayXp(s, day);
            }
            f.net = JsMath.Round(f.net);
            f.xp = JsMath.Round(f.xp);
            return f;
        }

        /// <summary>The company's revenue in the calendar month before the one `day` falls in, every site together (what the board's targets and a hall of fame star pay a share of).</summary>
        public static double LastMonthRevenue(IList<GameState> states, int day)
        {
            int month = League.MonthOf(day);
            return month < 1 ? 0 : Figures(states, League.FirstDay(month - 1), League.LastDay(month - 1)).revenue;
        }

        /// <summary>Upgrade levels bought, building expansions and sites open, every site together (the investment target counts their rise).</summary>
        public static int InvestCount(IList<GameState> states)
        {
            int n = states.Count;
            foreach (var s in states)
            {
                foreach (var kv in s.upgrades) n += kv.Value;
                n += s.building?.expansions ?? 0;
            }
            return n;
        }

        /// <summary>Accidents since each site opened, every site together.</summary>
        public static int Accidents(IList<GameState> states)
        {
            int n = 0;
            foreach (var s in states) n += s.safety?.accidents ?? 0;
            return n;
        }

        /// <summary>Days with an accident from day `from` to day `to`, every site together (the sites keep their last few: a board month without a closed month before it counts them).</summary>
        public static int AccidentsIn(IList<GameState> states, int from, int to)
        {
            int n = 0;
            foreach (var s in states)
                if (s.safety?.accidentDays != null)
                    foreach (var d in s.safety.accidentDays)
                        if (d >= from && d <= to) n++;
            return n;
        }

        /// <summary>Clients the player has signed since this sim time, at any site (renewals and the opening clients do not count).</summary>
        public static int SignedSince(IList<GameState> states, double at)
        {
            int n = 0;
            foreach (var s in states)
            {
                foreach (var c in s.contracts.active.ValuesInPlace) if (!c.starter && c.signedAt >= at) n++;
                foreach (var c in s.contracts.past) if (!c.starter && c.signedAt >= at) n++;
            }
            return n;
        }

        /// <summary>The cheapest upgrade any site could still buy at this network level, or null.</summary>
        static double? CheapestUpgrade(IList<GameState> states, int level)
        {
            double? best = null;
            foreach (var s in states)
                foreach (var u in Upgrades.UPGRADES)
                {
                    int have = s.upgrades.Get(u.id);
                    if (u.requiresLevel > level || have >= Sites.UpgradeLimit(u, s)) continue;
                    double cost = Upgrades.UpgradeCost(u, have);
                    if (best == null || cost < best.Value) best = cost;
                }
            return best;
        }

        static double RoundTo(double x, double step) => JsMath.Round(x / step) * step;

        // -------------------------------------------------------------------------------------------------------------
        // Setting a month
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The kinds the month takes, one of each sort: volume in turn, service and growth among those that apply now.</summary>
        public static List<BoardKind> KindsFor(IList<GameState> states, Progress p, int month, int seed)
        {
            var lead = states[0];
            int h = ((seed % 997) + 997) % 997;
            var o = new List<BoardKind> { Board.VOLUME[(month + h) % Board.VOLUME.Length] };
            var service = new List<BoardKind>();
            foreach (var k in Board.SERVICE)
            {
                if (k == BoardKind.reputation && Math.Floor(lead.reputation) + Board.REPUTATION_STEP > Board.REPUTATION_CAP) continue;
                service.Add(k);
            }
            o.Add(service[(month + h / 3) % service.Count]);
            var growth = new List<BoardKind>();
            foreach (var k in Board.GROWTH)
            {
                if (k == BoardKind.research && ResearchSystem.Open(p) == 0 && p.research?.current == null) continue;
                if (k == BoardKind.invest)
                {
                    double? cheapest = CheapestUpgrade(states, p.level);
                    if (cheapest == null || lead.economy.cash < cheapest.Value * Board.INVEST) continue;
                }
                growth.Add(k);
            }
            o.Add(growth[(month + h / 7) % growth.Count]);
            return o;
        }

        /// <summary>
        /// The board's targets for `month`, set at sim time `now` (the month's first day, or part-way through it for a save
        /// from before the board: its count targets are then cut to the share of the month left). Each is sized from the
        /// month before; each pays the same cash and XP, and all three the board's bonus of as much again.
        /// </summary>
        public static BoardMonth MakeMonth(IList<GameState> states, Progress p, int month, double now, int seed, int? lastAccidents = null)
        {
            var lead = states[0];
            int from = League.FirstDay(month), to = League.LastDay(month);
            var last = Figures(states, League.FirstDay(month - 1), League.LastDay(month - 1));
            double end = Board.DayStart(to + 1);
            double left = Math.Max(0, Math.Min(1, (end - now) / (League.MONTH_DAYS * Balance.DAY_SIM_SECONDS)));
            // set as the month begins (the first check after midnight), it asks for the whole month's worth
            bool late = left < 0.97;
            if (!late) left = 1;
            double cash = Math.Max(Board.REWARD_MIN, RoundTo(last.revenue * Board.REWARD_SHARE, 250));
            double xp = Math.Max(Board.XP_REWARD_MIN, RoundTo(last.xp * Board.XP_REWARD_SHARE, 50));
            var m = new BoardMonth
            {
                month = month, fromDay = from, toDay = to, late = late ? true : (bool?)null, bonus = cash, bonusXp = xp,
                at = now, researchAt = p.research?.done?.Count ?? 0, investAt = InvestCount(states), accidentsAt = Accidents(states),
                repAt = lead.reputation, repBest = lead.reputation,
            };
            double min = Math.Max(10, JsMath.Round(last.shipments * Board.MIN_SHARE * left));
            foreach (var k in KindsFor(states, p, month, seed))
            {
                var t = new BoardTarget { kind = k, cash = cash, xp = xp };
                switch (k)
                {
                    case BoardKind.shipments:
                        t.target = Math.Max(5, RoundTo(Math.Max(Board.MIN_SHIPMENTS, last.shipments * Board.GROW) * left, 5));
                        break;
                    case BoardKind.profit:
                        double net = last.net > 0 ? last.net * Board.GROW : Board.PROFIT_FLOOR;
                        t.target = Math.Max(500, RoundTo(net * left, 500));
                        break;
                    case BoardKind.xp:
                        t.target = Math.Max(100, RoundTo(Math.Max(Board.MIN_XP, last.xp * Board.GROW) * left, 100));
                        break;
                    case BoardKind.onTime:
                        double share = Math.Max(Board.ON_TIME_MIN, Math.Min(Board.ON_TIME_MAX, last.OnTimeShare + Board.ON_TIME_STEP));
                        t.target = JsMath.Round(share * 100) / 100;
                        t.min = min;
                        break;
                    case BoardKind.reputation:
                        t.target = Math.Min(Board.REPUTATION_CAP, Math.Floor(lead.reputation) + Board.REPUTATION_STEP);
                        break;
                    case BoardKind.clean:
                        t.target = last.revenue > 0 ? Math.Max(Board.CLEAN_MIN, Math.Min(Board.CLEAN_MAX, JsMath.Round(last.penalties / last.revenue * Board.CLEAN_CUT * 200) / 200)) : Board.CLEAN_SHARE;
                        t.min = min;
                        break;
                    case BoardKind.safety:
                        t.target = Math.Floor((lastAccidents ?? AccidentsIn(states, League.FirstDay(month - 1), League.LastDay(month - 1))) * Board.SAFETY_CUT * left);
                        break;
                    case BoardKind.sign:
                        t.target = p.level >= Board.TWO_CLIENTS_LEVEL && !late ? 2 : 1;
                        break;
                    case BoardKind.dailies:
                        t.target = Math.Max(1, Math.Min(Board.DAILIES, JsMath.Round(Board.DAILIES * left)));
                        break;
                    case BoardKind.research:
                        t.target = 1;
                        break;
                    case BoardKind.invest:
                        t.target = left < 0.5 ? 1 : Board.INVEST;
                        break;
                }
                m.targets.Add(t);
            }
            return m;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Measuring
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Does this kind read the month's day records (shipments, net, XP, on time, penalties)?</summary>
        public static bool ReadsDays(BoardKind k) => k == BoardKind.shipments || k == BoardKind.profit || k == BoardKind.xp || k == BoardKind.onTime || k == BoardKind.clean;

        /// <summary>
        /// Where a target stands now: shipments, net, XP, on-time share, the month's best reputation, the penalty share,
        /// accidents, clients signed, daily targets met, projects finished or upgrades bought this month.
        /// </summary>
        public static double Value(IList<GameState> states, Progress p, BoardMonth m, BoardTarget t, SpanFigures f = null)
        {
            switch (t.kind)
            {
                case BoardKind.reputation: return Math.Floor(m.repBest);
                case BoardKind.safety: return Math.Max(0, Accidents(states) - m.accidentsAt);
                case BoardKind.sign: return SignedSince(states, m.at);
                case BoardKind.dailies: return m.dailies;
                case BoardKind.research: return Math.Max(0, (p.research?.done?.Count ?? 0) - m.researchAt);
                case BoardKind.invest: return Math.Max(0, InvestCount(states) - m.investAt);
            }
            f ??= Figures(states, m.fromDay, m.toDay);
            switch (t.kind)
            {
                case BoardKind.shipments: return f.shipments;
                case BoardKind.profit: return f.net;
                case BoardKind.xp: return f.xp;
                case BoardKind.onTime: return f.OnTimeShare;
                case BoardKind.clean: return f.revenue > 0 ? f.penalties / f.revenue : 0;
            }
            return 0;
        }

        /// <summary>Does the figure meet the target: at least it, or for clean books and safety at most it (the on-time and clean ones with their fewest shipments).</summary>
        public static bool Meets(BoardTarget t, double value, SpanFigures f)
        {
            switch (t.kind)
            {
                case BoardKind.safety: return value <= t.target + 1e-9;
                case BoardKind.clean: return f != null && f.shipments >= (t.min ?? 0) && value <= t.target + 1e-9;
                case BoardKind.onTime: return f != null && f.shipments >= (t.min ?? 0) && value >= t.target - 1e-9;
            }
            return value >= t.target - 1e-9;
        }

        /// <summary>Targets met so far in the month.</summary>
        public static int Met(BoardMonth m)
        {
            int n = 0;
            foreach (var t in m.targets) if (t.met) n++;
            return n;
        }

        /// <summary>A daily target met for `day` counts towards the month's daily-targets aim (Network.CheckDaily).</summary>
        public static void NoteDaily(Progress p, int day)
        {
            var m = p?.board?.current;
            if (m == null || day < m.fromDay || day > m.toDay) return;
            m.dailies++;
        }

        /// <summary>The month's verdict, kept in the board's record; returns it. Runs and totals move with it.</summary>
        public static BoardResult Close(BoardState b, BoardMonth m, double paid, IList<double> values = null)
        {
            var r = new BoardResult { month = m.month, met = Met(m), paid = paid };
            for (int i = 0; i < m.targets.Count; i++)
            {
                var t = m.targets[i];
                r.kinds.Add(t.kind);
                r.hits.Add(t.met);
                r.targets.Add(t.target);
                r.values.Add(values != null && i < values.Count ? values[i] : 0);
            }
            b.history.Add(r);
            if (b.history.Count > Board.HISTORY) b.history.RemoveRange(0, b.history.Count - Board.HISTORY);
            b.months++;
            bool good = r.met == m.targets.Count && m.targets.Count > 0;
            if (good) b.good++;
            b.run = good ? b.run + 1 : 0;
            b.best = Math.Max(b.best, b.run);
            b.current = null;
            return r;
        }

        /// <summary>A target's figure in words for the card: "212 / 240", "$31.2k / $40k", "93.4% / 95%".</summary>
        public static string ProgressText(BoardTarget t, double value)
        {
            switch (t.kind)
            {
                case BoardKind.profit: return $"{Format.FmtMoney(value, false, true)} / {Format.FmtMoney(t.target, false, true)}";
                case BoardKind.onTime:
                case BoardKind.clean:
                    return $"{Js.S(Math.Floor(value * 1000) / 10)}% / {Js.S(JsMath.Round(t.target * 1000) / 10)}%";
                case BoardKind.safety: return value <= 0 ? "No accident so far" : $"{Js.S(value)} accident{(value == 1 ? "" : "s")}{(t.target > 0 ? $", {Js.S(t.target)} at most" : "")}";
            }
            return $"{Format.FmtInt(Math.Max(0, value))} / {Format.FmtInt(t.target)}";
        }
    }
}
