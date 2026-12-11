using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim
{
    /// <summary>
    /// Round 8, levels and progression, checked once a sim second like the goals: the board's monthly targets (tick slot
    /// 25, after the daily target's 23 so a month's last daily target is judged before the month is), and the hall of
    /// fame's stars past network level 10 (slot 9). The goals chapter for the national stage is paid with the goals
    /// (CheckGoals) and opens on the tick the company reaches level 5 (OpenNation). None of them writes anything until it
    /// has something to keep, and none runs in a challenge career or during the guided shift.
    /// </summary>
    public sealed partial class Network
    {
        /// <summary>The ledger label's start for the board's rewards (FinanceViews.IsReward counts them).</summary>
        public const string BOARD_REWARD = "Board: ";

        /// <summary>The round 8 checks, on tick slots of their own (Tick).</summary>
        void CheckProgression8(long t)
        {
            if (progress.nation == null && progress.level >= Goals.NATION_LEVEL && progress.challenge == null) OpenNation(false);
            if (t == 9) CheckHallStars();
            else if (t == 25) CheckBoard();
        }

        // -------------------------------------------------------------------------------------------------------------
        // The board's month
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The board's month: from the career's second month, set the month's three targets as it begins (with the last
        /// month's verdict in the same notice); while it runs, pay each target the moment it is met (the ones about keeping
        /// something up all month at its end) and the bonus once all three are; once its last day has closed and its last
        /// daily target is judged, judge the rest and keep the verdict.
        /// </summary>
        public void CheckBoard()
        {
            var lead = Active.state;
            if (lead.gameOver || lead.tutorial.active || progress.challenge != null) return;
            var b = progress.board;
            var m = b?.current;
            int month = League.MonthOf(lead.day);
            BoardResult closed = null;
            int? lastAccidents = null;
            if (m != null)
            {
                m.repBest = Math.Max(m.repBest, lead.reputation);
                bool over = lead.day > m.toDay && (progress.daily == null || progress.daily.day > m.toDay);
                PayBoard(m, over);
                if (!over) return;
                double paid = 0;
                foreach (var t in m.targets) if (t.met) paid += t.cash;
                if (BoardSystem.Met(m) == m.targets.Count) paid += m.bonus;
                // each target's figure as the month closed, kept with the verdict
                var states = States;
                var figures = BoardSystem.Figures(states, m.fromDay, m.toDay);
                var values = new List<double>();
                foreach (var t in m.targets) values.Add(BoardSystem.Value(states, progress, m, t, figures));
                closed = BoardSystem.Close(b, m, paid, values);
                lastAccidents = Math.Max(0, BoardSystem.Accidents(states) - m.accidentsAt);
            }
            if (month < Board.FIRST_MONTH) return;
            // a month already judged is not set again
            if (b != null && b.history.Count > 0 && b.history[b.history.Count - 1].month >= month) return;
            b = progress.board ??= new BoardState();
            m = BoardSystem.MakeMonth(States, progress, month, lead.time, CareerSeed, lastAccidents);
            b.current = m;
            var ctx = LeadContext();
            var titles = new List<string>();
            foreach (var t in m.targets) titles.Add(Board.Title(t).ToLowerInvariant());
            string list = titles.Count == 3 ? $"{Challenges.Cap(titles[0])}, {titles[1]} and {titles[2]}" : Challenges.Cap(string.Join(", ", titles));
            string before = closed != null
                ? $"{League.MonthName(closed.month)}: the board is {Board.Verdict(closed.met).ToLowerInvariant()}, {closed.met} of {closed.kinds.Count} met{(closed.met == closed.kinds.Count ? " and its bonus paid" : "")}. "
                : "";
            string pay = $"Each pays {Format.FmtMoney(m.targets[0].cash)} and {Format.FmtInt(m.targets[0].xp)} XP, and all three the board's bonus of as much again";
            string cut = m.late == true ? " Set part-way through the month, so the counts are cut to the days left." : "";
            Helpers.Notify(ctx, NotificationSeverity.info, $"{League.MonthName(m.month)}: the board's targets", $"{before}This month: {list}. {pay} (Goals tab).{cut}", null, true, NotificationLink.goals);
            ctx.fx.Add(new SoundEffect { id = SoundId.chime });
        }

        /// <summary>Pay each target met now (those judged at the month's end only once it is `over`), and the bonus once all are met.</summary>
        void PayBoard(BoardMonth m, bool over)
        {
            var states = States;
            SpanFigures f = null;
            var lead = Active.state;
            SimContext ctx = null;
            var b = progress.board;
            foreach (var t in m.targets)
            {
                if (t.met || (Board.AtMonthEnd(t.kind) && !over)) continue;
                if (BoardSystem.ReadsDays(t.kind)) f ??= BoardSystem.Figures(states, m.fromDay, m.toDay);
                double v = BoardSystem.Value(states, progress, m, t, f);
                if (!BoardSystem.Meets(t, v, f)) continue;
                t.met = true;
                t.metAt = lead.time;
                ctx ??= LeadContext();
                lead.economy.cash += t.cash;
                progress.xp += t.xp;
                b.met++;
                b.paid += t.cash;
                b.xpPaid += t.xp;
                string title = Board.Title(t);
                Helpers.AddLedger(ctx, LedgerKind.revenue, t.cash, $"{BOARD_REWARD}{title}");
                int met = BoardSystem.Met(m);
                Helpers.Notify(ctx, NotificationSeverity.success, $"Board target met: {title}", $"{Format.FmtMoney(t.cash, true)} and +{Format.FmtInt(t.xp)} XP. {met} of {m.targets.Count} of {League.MonthName(m.month)}'s targets met.", null, true, NotificationLink.goals);
                if (met == m.targets.Count)
                {
                    lead.economy.cash += m.bonus;
                    progress.xp += m.bonusXp;
                    b.paid += m.bonus;
                    b.xpPaid += m.bonusXp;
                    Helpers.AddLedger(ctx, LedgerKind.revenue, m.bonus, $"{BOARD_REWARD}{League.MonthName(m.month)} bonus");
                    Helpers.Notify(ctx, NotificationSeverity.success, "The board is delighted", $"All three of {League.MonthName(m.month)}'s targets met: the board's bonus of {Format.FmtMoney(m.bonus, true)} and +{Format.FmtInt(m.bonusXp)} XP.", null, true, NotificationLink.goals);
                }
            }
            if (ctx == null) return;
            ctx.fx.Add(new SoundEffect { id = SoundId.cash });
            Settle();
        }

        // -------------------------------------------------------------------------------------------------------------
        // Lead the nation
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The goals chapter for the national stage opens (network level 5): on the tick a career reaches the level, told and
        /// paid with the goals; for a save from before it that is past the level already (`carry`, on load), the goals it has
        /// met count as done without a reward, as goals met before goals existed did.
        /// </summary>
        void OpenNation(bool carry)
        {
            if (progress.challenge != null) return;
            progress.nation = true;
            if (carry)
            {
                var done = progress.goals ??= new List<string>();
                foreach (var id in Goals.NationMet(States, progress))
                {
                    if (done.Contains(id)) continue;
                    done.Add(id);
                    (progress.goalsCarried ??= new List<string>()).Add(id);
                }
                return;
            }
            var ctx = LeadContext();
            Helpers.Notify(ctx, NotificationSeverity.success, $"A new chapter of goals: {Goals.NATION_CHAPTER}", $"{Goals.NATION.Count} goals for the national stage, from national contracts to the hall of fame, each with its reward (Goals tab).", null, true, NotificationLink.goals);
        }

        /// <summary>Pay any goal of the national stage's chapter met since the last check (CheckGoals).</summary>
        void PayNation()
        {
            if (progress.nation != true) return;
            var done = progress.goals ??= new List<string>();
            var facts = Goals.NationFactsOf(States, progress);
            var met = Goals.NATION.Filter(g => !done.Contains(g.id) && Goals.GoalStatus(g, facts).done);
            if (met.Count == 0) return;
            foreach (var g in met) done.Add(g.id);
            var next = Goals.NATION.FindFirst(x => !done.Contains(x.id));
            var s = Active.state;
            var ctx = SimContext.Make(s, Active.effects, Balance.TICK);
            for (int i = 0; i < met.Count; i++)
            {
                var g = met[i];
                s.economy.cash += g.reward;
                Helpers.AddLedger(ctx, LedgerKind.revenue, g.reward, $"Goal: {g.title}");
                string after = i < met.Count - 1 ? "" : next != null ? $" Next: {next.title}." : $" Every goal of {Goals.NATION_CHAPTER} is done.";
                Helpers.Notify(ctx, NotificationSeverity.success, $"Goal complete: {g.title}", $"{Format.FmtMoney(g.reward, true)} to the company.{after}", null, true, NotificationLink.goals);
            }
            ctx.fx.Add(new SoundEffect { id = SoundId.success });
            Settle();
        }

        // -------------------------------------------------------------------------------------------------------------
        // The hall of fame's stars
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Past network level 10, each Levels.STAR_XP of XP more is a hall of fame star: its prize to the company and, while
        /// the perk board has perks left, a perk point (PerkSystem.Points reads the stars from the XP). Told once each.
        /// </summary>
        public void CheckHallStars()
        {
            var lead = Active.state;
            if (lead.gameOver || lead.tutorial.active || progress.challenge != null) return;
            int stars = Levels.HallStars(progress.level, progress.xp);
            int had = progress.hallStars ?? 0;
            if (stars <= had) return;
            var ctx = LeadContext();
            // audit 2.10: a share of the last month's revenue, no longer a flat sum (Levels.StarPrize)
            double prize = Levels.StarPrize(BoardSystem.LastMonthRevenue(States, lead.day));
            for (int n = had + 1; n <= stars; n++)
            {
                lead.economy.cash += prize;
                Helpers.AddLedger(ctx, LedgerKind.revenue, prize, $"{Levels.STAR_REWARD}{n}");
                string point = n <= Perks.STAR_POINTS ? " and a perk point to spend (Goals tab)" : "";
                Helpers.Notify(ctx, NotificationSeverity.success, $"Hall of fame: star {n}", $"{Format.FmtMoney(prize, true)} to the company{point}. The next star comes at {Format.FmtInt(Levels.StarXp(n + 1))} XP.", null, true, NotificationLink.goals);
            }
            progress.hallStars = stars;
            ctx.fx.Add(new SoundEffect { id = SoundId.success });
            Settle();
        }
    }
}
