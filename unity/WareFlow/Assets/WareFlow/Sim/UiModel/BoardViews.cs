using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.UiModel
{
    /// <summary>Where one of the board's targets stands.</summary>
    public enum BoardTargetState { met, active, atMonthEnd, missed }

    public sealed class BoardTargetRow
    {
        public BoardKind kind;
        /// <summary>"Shipments", "On time": the target's sort.</summary>
        public string name;
        public string title;
        public string detail;
        public double cash;
        public double xp;
        public BoardTargetState state;
        /// <summary>0..1 towards the target (1 once met; for clean books and safety, 1 while within it).</summary>
        public double share;
        /// <summary>"212 / 240", "93.4% / 95%", "No accident so far".</summary>
        public string progress;
    }

    /// <summary>One month gone in the board's record.</summary>
    public sealed class BoardRecordRow
    {
        public string month;
        public int met;
        public int of;
        public string verdict;
        public double paid;
        /// <summary>Each target's sort and whether it was met, in the order set.</summary>
        public List<string> kinds = new List<string>();
        public List<bool> hits = new List<bool>();
        /// <summary>Each target's figure against what it asked ("26,400 / 29,100"), or "" for a month judged before they were kept.</summary>
        public List<string> figures = new List<string>();
    }

    /// <summary>The board's month for the Goals tab and the Overview: the month in hand, its three targets and the record.</summary>
    public sealed class BoardView
    {
        /// <summary>Why there is no board (a challenge, the guided shift), or null.</summary>
        public string closed;
        /// <summary>Before the first month: when the board first meets. Null once it has.</summary>
        public string first;
        /// <summary>The month in hand ("April"), and what is left of it ("3 days left", "Its last day").</summary>
        public string month;
        public string left;
        /// <summary>Set part-way through the month (a save from before the board).</summary>
        public bool late;
        public List<BoardTargetRow> rows = new List<BoardTargetRow>();
        public int met;
        public double bonus;
        public double bonusXp;
        /// <summary>"2 of 3 met · all three bring the board's bonus of $4,500 and 900 XP".</summary>
        public string headline;
        /// <summary>The months gone, newest first, and the totals.</summary>
        public List<BoardRecordRow> record = new List<BoardRecordRow>();
        public int months;
        public int good;
        public int run;
        public int best;
        public double paid;
        /// <summary>"4 good months of 7 · run of 2 (best 3) · $38,500 from the board".</summary>
        public string recordLine;
    }

    /// <summary>The board's monthly targets as the HUD shows them (Config/Board, Systems/BoardSystem).</summary>
    public static class BoardViews
    {
        public static BoardView View(IList<GameState> states, Progress p)
        {
            var v = new BoardView();
            if (states.Count == 0) return v;
            var lead = states[0];
            if (p.challenge != null) { v.closed = "A challenge plays without the board: its stars are its targets."; return v; }
            if (lead.tutorial != null && lead.tutorial.active) { v.closed = "The board meets once the guided shift is over."; return v; }
            var b = p.board;
            var m = b?.current;
            if (b == null)
            {
                int day = League.FirstDay(Board.FIRST_MONTH);
                v.first = $"The board first meets on day {day}, as {League.MonthName(Board.FIRST_MONTH)} begins: three targets for the month, each paying cash and XP, sized from how the company did in {League.MonthName(Board.FIRST_MONTH - 1)}.";
                return v;
            }
            if (m != null)
            {
                v.month = League.MonthName(m.month);
                int daysLeft = m.toDay - lead.day + 1;
                v.left = lead.day > m.toDay ? "Over: the board is judging it" : daysLeft <= 1 ? "Its last day" : $"{daysLeft} days left";
                v.late = m.late == true;
                v.bonus = m.bonus;
                v.bonusXp = m.bonusXp;
                SpanFigures f = null;
                foreach (var t in m.targets)
                {
                    if (BoardSystem.ReadsDays(t.kind)) f ??= BoardSystem.Figures(states, m.fromDay, m.toDay);
                    double value = BoardSystem.Value(states, p, m, t, f);
                    double share = t.met ? 1
                        : t.kind == BoardKind.safety ? (value <= t.target ? 1 : 0)
                        : t.kind == BoardKind.clean ? (value <= t.target ? Math.Min(1, f.shipments / Math.Max(1.0, t.min ?? 1)) : 0)
                        : t.kind == BoardKind.onTime ? Math.Min(1, f.shipments / Math.Max(1.0, t.min ?? 1)) * (value >= t.target ? 1 : value / Math.Max(0.01, t.target))
                        : t.target > 0 ? Math.Max(0, Math.Min(1, value / t.target)) : 0;
                    // only an accident settles a target before the month is out: on time and clean books may still come right
                    var state = t.met ? BoardTargetState.met
                        : t.kind == BoardKind.safety && value > t.target ? BoardTargetState.missed
                        : Board.AtMonthEnd(t.kind) ? BoardTargetState.atMonthEnd : BoardTargetState.active;
                    v.rows.Add(new BoardTargetRow
                    {
                        kind = t.kind,
                        name = Board.KIND_NAME[t.kind],
                        title = Board.Title(t),
                        detail = Board.Detail(t),
                        cash = t.cash,
                        xp = t.xp,
                        state = state,
                        share = JsMath.Round(share * 100) / 100,
                        progress = t.met ? "Met" : BoardSystem.ProgressText(t, value),
                    });
                    if (t.met) v.met++;
                }
                v.headline = $"{v.met} of {m.targets.Count} met · all three bring the board's bonus of {Format.FmtMoney(m.bonus)} and {Format.FmtInt(m.bonusXp)} XP";
            }
            for (int i = b.history.Count - 1; i >= 0; i--)
            {
                var r = b.history[i];
                var row = new BoardRecordRow { month = League.MonthName(r.month), met = r.met, of = r.kinds.Count, verdict = Board.Verdict(r.met), paid = r.paid };
                for (int k = 0; k < r.kinds.Count; k++)
                {
                    row.kinds.Add(Board.KIND_NAME[r.kinds[k]]);
                    row.hits.Add(k < r.hits.Count && r.hits[k]);
                    row.figures.Add(k < r.values.Count && k < r.targets.Count ? BoardSystem.ProgressText(new BoardTarget { kind = r.kinds[k], target = r.targets[k] }, r.values[k]) : "");
                }
                v.record.Add(row);
            }
            v.months = b.months;
            v.good = b.good;
            v.run = b.run;
            v.best = b.best;
            v.paid = b.paid;
            if (b.months > 0)
                v.recordLine = (b.good == 0 ? $"{b.months} month{(b.months == 1 ? "" : "s")} judged, none with all three met yet" : $"{b.good} good month{(b.good == 1 ? "" : "s")} of {b.months}{(b.run > 1 ? $", {b.run} in a row" : "")}{(b.best > 1 && b.best > b.run ? $" (best run {b.best})" : "")}")
                    + $" · {Format.FmtMoney(b.paid)} and {Format.FmtInt(b.xpPaid)} XP from the board so far";
            return v;
        }
    }
}
