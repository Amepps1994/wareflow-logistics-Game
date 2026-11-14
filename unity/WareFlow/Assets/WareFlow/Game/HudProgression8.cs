using System;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// Round 8, levels and progression, in the HUD: the board's month on the Goals tab (its three targets with their
    /// progress and pay, the board's bonus and its verdicts on the months gone) and as a card on the Overview under the
    /// day's target; the Lead the nation chapter's line before it opens; and the "p8:" picture steps. Every figure and
    /// sentence comes from Sim/UiModel/BoardViews, GoalViews and CareerViews.
    /// </summary>
    public sealed partial class Hud
    {
        // ------------------------------------------------------------------------------------------------- Goals tab

        /// <summary>The Goals tab's board section: the month in hand, each target, the bonus, and the record.</summary>
        void BoardSection(VisualElement c)
        {
            var net = runner.Net;
            var v = BoardViews.View(net.States, net.progress);
            var body = Ui.Section(c, "The board", v.month != null ? $"{v.month} · {v.left}" : null);
            if (v.closed != null)
            {
                body.Add(StylePa.Text(v.closed, Theme.FsCaption, Theme.Ink500));
                return;
            }
            if (v.first != null)
            {
                body.Add(StylePa.Text(v.first, Theme.FsMeta, Theme.Ink600));
                return;
            }
            if (v.month != null)
            {
                var head = StylePa.Text(v.headline, Theme.FsMeta, v.met == v.rows.Count ? Theme.Green700 : Theme.Ink600, v.met == v.rows.Count ? 700 : 400);
                body.Add(head);
                if (v.late)
                {
                    var late = StylePa.Text("Set part-way through the month (a career saved before the board), so its counts are cut to the days that were left.", Theme.FsCaption, Theme.Ink500);
                    late.style.marginTop = 2;
                    body.Add(late);
                }
                foreach (var r in v.rows) BoardTargetBox(body, r);
            }
            else body.Add(StylePa.Text("The board is judging the month just ended: the next month's targets come within the minute.", Theme.FsCaption, Theme.Ink500));
            if (v.record.Count == 0) return;
            var h = StyleOv.T("THE BOARD'S VERDICTS", Theme.FsCaption, Theme.Violet500, 700, false);
            h.style.letterSpacing = Theme.FsCaption * 0.08f;
            h.style.marginTop = 12;
            body.Add(h);
            if (v.recordLine != null)
            {
                var line = StylePa.Text(v.recordLine, Theme.FsCaption, Theme.Ink600);
                line.style.marginTop = 2;
                body.Add(line);
            }
            int shown = 0;
            foreach (var r in v.record)
            {
                if (shown++ >= 6) break;
                var row = Ui.Row(8);
                row.style.marginTop = 5;
                var dots = Ui.Row(3);
                for (int i = 0; i < r.hits.Count; i++)
                {
                    var dot = new VisualElement();
                    dot.style.width = 9;
                    dot.style.height = 9;
                    Ui.Round(dot, 4.5f);
                    dot.style.backgroundColor = r.hits[i] ? Theme.Green500 : Theme.Ink150;
                    dot.tooltip = $"{r.kinds[i]}: {(r.hits[i] ? "met" : "missed")}{(i < r.figures.Count && r.figures[i] != "" ? $" ({r.figures[i]})" : "")}";
                    dots.Add(dot);
                }
                Color ink = r.met == r.of ? Theme.Green700 : r.met >= 2 ? Theme.Ink800 : r.met == 1 ? Theme.Amber700 : Theme.Red700;
                Ui.Kids(row, StyleOv.T(r.month, Theme.FsMeta, Theme.Ink800, 700, false), dots,
                    Ui.Grow(StyleOv.T($"{r.verdict} · {r.met} of {r.of}", Theme.FsCaption, ink, 600, false)),
                    StyleOv.T(Format.FmtMoney(r.paid), Theme.FsCaption, r.paid > 0 ? Theme.Green700 : Theme.Ink400, 700, false));
                body.Add(row);
            }
        }

        /// <summary>One of the month's targets: its sort, what it asks, its progress and its pay; green once met.</summary>
        static void BoardTargetBox(VisualElement parent, BoardTargetRow r)
        {
            bool met = r.state == BoardTargetState.met, missed = r.state == BoardTargetState.missed;
            var box = StylePa.Box(met ? Theme.Green50 : missed ? Theme.Red50 : Theme.Paper, met ? Theme.Green100 : missed ? Theme.Red100 : Theme.Ink150);
            StylePa.Pad(box, 8, 12, 9, 12);
            box.style.marginTop = 6;
            var kind = StyleOv.T(r.name.ToUpperInvariant(), Theme.FsCaption, met ? Theme.Green700 : Theme.Violet500, 700, false);
            kind.style.letterSpacing = Theme.FsCaption * 0.06f;
            var top = Ui.Row(8);
            string word = met ? "Met" : missed ? "Missed" : r.state == BoardTargetState.atMonthEnd ? "Judged at the month's end" : "";
            Ui.Kids(top, Ui.Grow(kind), word != "" ? StyleOv.T(word, Theme.FsCaption, met ? Theme.Green700 : missed ? Theme.Red700 : Theme.Ink400, 600, false) : null);
            box.Add(top);
            var title = Ui.Row(8);
            title.style.marginTop = 2;
            Ui.Kids(title, met ? OvCircleCheck(Theme.Green600, 15) : null, Ui.Grow(StylePa.Text(r.title, Theme.FsBody, met ? Theme.Ink600 : Theme.Ink900, 700)),
                StyleOv.T($"{Format.FmtMoney(r.cash)} · {Format.FmtInt(r.xp)} XP", Theme.FsMeta, met ? Theme.Ink400 : Theme.Green700, 700, false));
            box.Add(title);
            if (!met)
            {
                var detail = StylePa.Text(r.detail, Theme.FsCaption, Theme.Ink500);
                detail.style.marginTop = 2;
                box.Add(detail);
                var meter = Ui.Row(8);
                meter.style.marginTop = 5;
                meter.style.maxWidth = 340;
                Ui.Kids(meter, Ui.Bar(r.share, missed ? Tone.bad : r.share >= 1 ? Tone.good : Tone.info, -1, 5), StyleOv.T(r.progress, Theme.FsCaption, Theme.Ink600, 600, false));
                box.Add(meter);
            }
            parent.Add(box);
        }

        /// <summary>Before level 5, in place of the chapter's goals: what opens it and what it holds.</summary>
        static void NationTeaser(VisualElement c)
        {
            var line = Ui.Row(5);
            line.style.marginTop = 2;
            Ui.Kids(line, OvLock(Theme.Ink400, 13), Ui.Grow(StyleOv.T($"Opens at network level {Goals.NATION_LEVEL}: {Goals.NATION.Count} goals for the national stage, from the first national contract to the hall of fame, worth {Format.FmtMoney(NationRewards())} together.", Theme.FsMeta, Theme.Ink500)));
            c.Add(line);
        }

        static double NationRewards()
        {
            double sum = 0;
            foreach (var g in Goals.NATION) sum += g.reward;
            return sum;
        }

        // ------------------------------------------------------------------------------------------------- Overview

        /// <summary>The Overview's card for the board's month, under the day's target: each target on a line with its bar.</summary>
        void BoardCard(VisualElement c, GameState s)
        {
            var net = runner.Net;
            if ((s.tutorial != null && s.tutorial.active) || net.progress.challenge != null || net.progress.board?.current == null) return;
            var v = BoardViews.View(net.States, net.progress);
            if (v.month == null) return;
            bool all = v.met == v.rows.Count;
            var box = TintBlock(all ? Green500 : Theme.Violet500, all ? Theme.Green100 : Theme.Violet100);
            var head = Ui.Row(7);
            Ui.Kids(head, Badge("clipboard-check", all ? Theme.Green700 : Theme.Violet700, all ? Theme.Green100 : Theme.Violet100),
                Ui.Grow(Ui.T($"The board · {v.month} {Col($"· {v.left}", Theme.Ink500)}", Theme.FsMeta, Theme.Ink900, true)),
                StylePb.Text($"{v.met} of {v.rows.Count}", Theme.FsCaption, all ? Theme.Green700 : Theme.Ink700, 800, false));
            head.RegisterCallback<ClickEvent>(_ => OpenTab(HudTab.goals));
            head.tooltip = "The board's targets for the month: the Goals tab has them in full";
            box.Add(head);
            foreach (var r in v.rows)
            {
                bool met = r.state == BoardTargetState.met;
                var line = Ui.Row(8);
                line.style.marginTop = 6;
                var label = StylePb.Text(r.title, Theme.FsCaption, met ? Theme.Ink500 : Theme.Ink800, 600, false);
                label.style.width = 190;
                label.style.flexShrink = 0;
                label.style.overflow = Overflow.Hidden;
                label.style.textOverflow = TextOverflow.Ellipsis;
                label.tooltip = r.detail;
                Ui.Kids(line, label, Ui.Bar(r.share, met ? Tone.good : r.state == BoardTargetState.missed ? Tone.bad : Tone.info, -1, 4),
                    StylePb.Text(met ? "Met" : r.progress, Theme.FsCaption, met ? Theme.Green700 : Theme.Ink500, 600, false));
                box.Add(line);
            }
            c.Add(box);
        }

        // ------------------------------------------------------------------------------------------------- pictures

        /// <summary>
        /// The batch pictures' steps for round 8 (HudShotHooks "p8:…"; Editor/HudShot), each setting up a moment of a career
        /// directly: "p8:month:15" (the site's clock moved to that day's 09:00, with a closed day's record for each day before
        /// it that has none: 30 shipments, $20,000 of revenue and 4,000 XP, and the daily target set for it), "p8:board" (the
        /// board's check run now: it sets or judges the month), "p8:ship:40" (that many shipments completed today, two late),
        /// "p8:accident" (an accident at the site on screen), "p8:daily" (a daily target met for today), "p8:level:6" (the
        /// company at that level with its XP, the chapter opened as play opens it), "p8:perk:dock-drill" (a perk taken),
        /// "p8:goals" (the goals checked and paid now), "p8:stars:2" (the XP for that many hall of fame stars at level 10,
        /// told and paid). What came of each goes to the log.
        /// </summary>
        void ShotProgression8(string arg)
        {
            var net = runner.Net;
            var s = net.Active.state;
            var a = (arg ?? "").Split(':');
            string step = a.Length > 0 ? a[0] : "", x = a.Length > 1 ? a[1] : "";
            int.TryParse(x, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n);
            string what = "nothing";
            switch (step)
            {
                case "month":
                {
                    // "p8:month:15[:hour[:xp a day]]": the hour (9 unless given) and the XP of each day added (4,000 unless given)
                    double hour = a.Length > 2 && double.TryParse(a[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hh) ? hh : 9;
                    double per = a.Length > 3 && double.TryParse(a[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var xx) ? xx : 4000;
                    s.time = Board.DayStart(n) + Balance.DAY_SIM_SECONDS * hour / 24;
                    s.day = n;
                    int ships = (int)Math.Round(per / 133);
                    for (int d = 1; d < n; d++)
                        if (!s.economy.days.Exists(r => r.day == d))
                            s.economy.days.Add(new DayRecord { day = d, shipments = ships, late = 2, revenue = ships * 667, costs = ships * 417, penalties = 300, xp = per });
                    s.economy.days.Sort((p, q) => p.day.CompareTo(q.day));
                    while (s.economy.days.Count > 14) s.economy.days.RemoveAt(0);
                    s.metrics.completedToday = 0;
                    s.metrics.lateToday = 0;
                    s.metrics.xpToday = 0;
                    net.progress.daily = Daily.MakeDailyTarget(net.States, n, 15, 0, 0);
                    net.Spread(s);
                    what = $"day {n} {hour}:00, {League.MonthName(League.MonthOf(n))}";
                    break;
                }
                case "clock":
                    s.time = Board.DayStart(s.day) + Balance.DAY_SIM_SECONDS * n / 24;
                    what = $"day {s.day} {n}:00";
                    break;
                case "rep":
                    s.reputation = n;
                    net.Spread(s);
                    what = $"reputation {n}";
                    break;
                case "board":
                    net.CheckBoard();
                    var b = net.progress.board;
                    what = b?.current != null ? $"{League.MonthName(b.current.month)}: {string.Join(", ", b.current.targets.ConvertAll(t => Board.Title(t)))}; {b.months} judged" : "no month";
                    break;
                case "ship":
                    s.metrics.completedToday += n;
                    s.metrics.lateToday += Math.Min(2, n);
                    s.metrics.xpToday = (s.metrics.xpToday ?? 0) + n * 120;
                    s.economy.revenueToday += n * 667;
                    what = $"{n} shipments today";
                    break;
                case "accident":
                    s.safety.accidents++;
                    what = $"{s.safety.accidents} accidents";
                    break;
                case "daily":
                    BoardSystem.NoteDaily(net.progress, s.day);
                    what = $"daily target for day {s.day} counted";
                    break;
                case "level":
                    net.progress.level = n;
                    net.progress.xp = Math.Max(net.progress.xp, Levels.LevelXp(n) + 4000);
                    net.Spread(s);
                    net.Tick();
                    what = $"level {net.progress.level}, chapter {(net.progress.nation == true ? "open" : "shut")}";
                    break;
                case "perk":
                {
                    var r = runner.Commands.TakePerk(x);
                    what = r.message;
                    break;
                }
                case "goals":
                    net.CheckGoals();
                    what = $"{net.progress.goals?.Count ?? 0} goals done";
                    break;
                case "stars":
                    net.progress.level = Levels.LEVELS.Count;
                    net.progress.xp = Levels.StarXp(n) + 21000;
                    net.CheckHallStars();
                    what = $"{net.progress.hallStars ?? 0} stars, {PerkSystem.Free(net.progress)} perk points to spend";
                    break;
            }
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: p8:{arg}: {what}");
        }
    }
}
