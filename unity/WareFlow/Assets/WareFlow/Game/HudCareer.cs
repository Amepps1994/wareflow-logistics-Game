using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The Goals tab's Career section (round 7, levels and progression): the network level with its bar, what the next
    /// brings and when it should come at the company's pace; the perk board with its points, a Take on each perk that can
    /// be taken (two presses: a perk is for good); and the road of all ten levels with what each opens. Every figure and
    /// sentence comes from Sim/UiModel/CareerViews. The tab's count turns green with the perk points waiting.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>A perk waiting for the second press of its Take (it cannot be taken back).</summary>
        readonly ConfirmGate perkConfirm = new ConfirmGate();

        /// <summary>Perk points the career has to spend now (the Goals tab's count shows them).</summary>
        int PerkBadge() => runner?.Net == null || runner.Net.progress == null ? 0 : PerkSystem.Free(runner.Net.progress);

        void CareerSections(VisualElement c, GameState s)
        {
            var net = runner.Net;
            var v = CareerViews.View(net.States, net.progress);
            LevelCard(c, v);
            // round 8: the board's month (HudProgression8)
            BoardSection(c);
            PerkBoard(c, s);
            Road(c, v);
        }

        // ------------------------------------------------------------------------------------------------- the level

        void LevelCard(VisualElement c, CareerView v)
        {
            var body = Ui.Section(c, "Network level", $"Level {v.level} of {Levels.LEVELS.Count}");
            var box = StylePa.Box(StylePa.MoneyWash, Theme.Blue100);
            StylePa.Pad(box, 11, 12, 11, 12);
            var head = Ui.Row(10);
            var name = new VisualElement();
            name.Add(StylePa.Text(v.name, Theme.FsSub, Theme.Ink900, 800, false));
            name.Add(StylePa.Text(v.xpText, Theme.FsCaption, Theme.Ink600, 600, false));
            Ui.Kids(head, OvBadge(Js.S(v.level), 34), Ui.Grow(name));
            box.Add(head);
            var bar = Ui.Bar(v.share, v.nextText == null ? Tone.good : Tone.info, -1, 7);
            bar.style.marginTop = 9;
            box.Add(bar);
            if (v.nextText != null)
            {
                var next = StylePa.Text(v.nextText, Theme.FsMeta, Theme.Ink800, 700);
                next.style.marginTop = 6;
                box.Add(next);
                if (v.nextBrings != null)
                {
                    var brings = StylePa.Text($"It brings {v.nextBrings}.", Theme.FsCaption, Theme.Ink600);
                    brings.style.marginTop = 2;
                    box.Add(brings);
                }
                if (v.pace != null)
                {
                    var pace = StylePa.Text(v.pace, Theme.FsCaption, Theme.Ink500);
                    pace.style.marginTop = 2;
                    box.Add(pace);
                }
            }
            else
            {
                var top = StylePa.Text("The top of the career: the company is in the trade's hall of fame. The goals' milestones keep rising after it.", Theme.FsMeta, Theme.Ink700, 600);
                top.style.marginTop = 6;
                box.Add(top);
            }
            var how = StylePa.Text($"XP comes from shipments: {Js.S(Levels.XP_PER_PALLET.onTime)} a pallet on time, {Js.S(Levels.XP_PER_PALLET.late)} when late, half as much again for rush orders, and the daily target's bonus.", Theme.FsCaption, Theme.Ink500);
            how.style.marginTop = 6;
            box.Add(how);
            body.Add(box);
        }

        // ------------------------------------------------------------------------------------------------- perks

        void PerkBoard(VisualElement c, GameState s)
        {
            var b = CareerViews.Board(s);
            var body = Ui.Section(c, "Perks", $"{b.taken} of {Perks.ALL.Count} taken");
            if (b.closed != null)
            {
                body.Add(StylePa.Text(b.closed, Theme.FsCaption, Theme.Ink500));
                return;
            }
            var head = StylePa.Text(b.headline, Theme.FsMeta, b.free > 0 ? Theme.Green700 : Theme.Ink600, b.free > 0 ? 700 : 400);
            body.Add(head);
            foreach (var row in b.rows)
            {
                var h = StyleOv.T($"LEVEL {row.level} · {row.name.ToUpperInvariant()}", Theme.FsCaption, row.open ? Theme.Violet500 : Theme.Ink400, 700, false);
                h.style.letterSpacing = Theme.FsCaption * 0.08f;
                h.style.marginTop = 12;
                body.Add(h);
                if (!row.open)
                {
                    // a row not open yet folds to one line: what it opens at and the perks in it
                    var line = Ui.Row(5);
                    line.style.marginTop = 4;
                    Ui.Kids(line, LockIcon(Theme.Ink400), Ui.Grow(StylePa.Text($"Opens at network level {row.level}: {string.Join(", ", row.cards.Select(x => x.title))}.", Theme.FsCaption, Theme.Ink500)));
                    body.Add(line);
                    continue;
                }
                foreach (var card in row.cards) PerkCardView(body, card, b.free > 0);
            }
        }

        void PerkCardView(VisualElement parent, PerkCard card, bool pointsFree)
        {
            if (card.state == PerkState.taken)
            {
                // a taken perk folds to one line, on the pale green: its name and what it does now
                var line = StylePa.Box(Theme.Green50, Theme.Green100);
                StylePa.Pad(line, 6, 12, 6, 12);
                line.style.marginTop = 4;
                var row = Ui.Row(6, false);
                Ui.Kids(row, OvCircleCheck(Theme.Green600, 14), Ui.Grow(StylePa.Text($"{StylePa.Strong(card.title, Theme.Ink800)}  {card.effect}", Theme.FsCaption, Theme.Ink600)));
                line.Add(row);
                parent.Add(line);
                return;
            }
            if (card.state == PerkState.waiting)
            {
                // the row is open but every point is spent: one quiet line each, so the board stays short
                var line = Ui.Row(6, false);
                line.style.marginTop = 4;
                line.style.paddingLeft = 2;
                Ui.Kids(line, OvRing(false, 12), Ui.Grow(StylePa.Text($"{StylePa.Strong(card.title, Theme.Ink700)}  {card.effect}", Theme.FsCaption, Theme.Ink500)));
                if (card.reason != null) line.tooltip = card.reason;
                parent.Add(line);
                return;
            }
            var box = StylePa.Box(Theme.Paper, pointsFree ? Theme.Green100 : Theme.Ink150);
            StylePa.Pad(box, 9, 12, 9, 12);
            box.style.marginTop = 6;
            box.Add(StylePa.Text(card.title, Theme.FsBody, Theme.Ink900, 700));
            var blurb = StylePa.Text(card.blurb, Theme.FsCaption, Theme.Ink500);
            blurb.style.marginTop = 2;
            box.Add(blurb);
            var bottom = Ui.Row(6);
            bottom.style.marginTop = 6;
            Ui.Kids(bottom, Ui.Grow(StylePa.Text(card.effect, Theme.FsMeta, Theme.Green700, 600)));
            bool armed = perkConfirm.Armed(card.id, Time.unscaledTime);
            string id = card.id;
            var take = StylePa.Btn(armed ? "Confirm" : "Take", () => TakePerk(id), armed ? StylePa.Kind.Danger : StylePa.Kind.Primary, true,
                armed ? "Press again to take it: a perk is for good" : $"Spend a perk point on {card.title}");
            take.style.marginLeft = 8;
            bottom.Add(take);
            box.Add(bottom);
            parent.Add(box);
        }

        /// <summary>Take: the first press arms it (a perk point is spent for good), the second takes it.</summary>
        void TakePerk(string id)
        {
            panelDirty = true;
            if (!perkConfirm.Press(id, Time.unscaledTime)) return;
            Run(() => Warned(runner.Commands.TakePerk(id)));
        }

        // ------------------------------------------------------------------------------------------------- the road

        void Road(VisualElement c, CareerView v)
        {
            var body = Ui.Section(c, "The road", "What each level opens");
            foreach (var l in v.levels)
            {
                bool reached = l.state == LevelRowState.reached, current = l.state == LevelRowState.current, ahead = l.state == LevelRowState.ahead;
                var mark = new VisualElement();
                mark.style.width = 22;
                mark.style.height = 18;
                mark.style.flexShrink = 0;
                mark.style.alignItems = Align.Center;
                mark.style.justifyContent = Justify.Center;
                mark.Add(reached ? OvCircleCheck(Theme.Green600, 16) : current ? OvCircleCheck(Theme.Blue600, 16) : ahead ? OvLock(Theme.Ink400, 14) : OvRing(true));
                mark.tooltip = reached ? "Reached" : current ? "The company's level" : ahead ? "Ahead" : "Next";
                var text = new VisualElement();
                var title = Ui.Row(8);
                title.style.alignItems = Align.FlexEnd;
                Color ink = current ? Theme.Blue700 : reached ? Theme.Ink500 : ahead ? Theme.Ink600 : Theme.Ink900;
                Ui.Kids(title, StyleOv.T($"Level {l.level} · {l.name}", Theme.FsBody, ink, current ? 800 : 700, false), current ? StyleOv.T("You are here", Theme.FsCaption, Theme.Blue600, 600, false) : null);
                text.Add(title);
                var opens = StyleOv.T(string.Join(" · ", l.unlocks), Theme.FsCaption, reached ? Theme.Ink400 : Theme.Ink600);
                opens.style.marginTop = 2;
                text.Add(opens);
                GoalListRow(body, mark, text, StyleOv.T(l.xpText, Theme.FsMeta, current ? Theme.Blue700 : reached ? Theme.Ink400 : Theme.Ink700, 700, false));
            }
        }

        // ------------------------------------------------------------------------------------------------- pictures

        /// <summary>
        /// The batch pictures' steps for round 7 (HudShotHooks "p7:…"; Editor/HudShot), each setting up a later moment of a
        /// career directly: "p7:xp:200000" (the company's XP, and the level it earns, raised now as the progression check
        /// raises it, with the level-up card), "p7:days:6000" (three closed days of that many XP each at the site on screen,
        /// for the pace line), "p7:perk:dock-drill" (a perk taken as Take takes it), "p7:arm:sales-team" (its Take pressed
        /// once, waiting for the second), "p7:network" (the top bar's network menu open; ":off" shuts it), "p7:close" (the
        /// milestone cards waiting closed), "p7:titlescroll:900" (the title screen's card, the Challenges list, scrolled
        /// down). What came of each goes to the log.
        /// </summary>
        void ShotProgression7(string arg)
        {
            var net = runner.Net;
            var s = net.Active.state;
            var a = (arg ?? "").Split(':');
            string step = a.Length > 0 ? a[0] : "", x = a.Length > 1 ? a[1] : "";
            string what = "nothing";
            switch (step)
            {
                case "xp":
                    if (double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var xp)) net.progress.xp = xp;
                    // the level the XP earns, as ProgressionSystem raises it (the network announces it on its next tick)
                    while (net.progress.level < Levels.LEVELS.Count && net.progress.xp >= Levels.LevelXp(net.progress.level + 1)) net.progress.level++;
                    net.Spread(s);
                    what = $"level {net.progress.level}, {Format.FmtInt(net.progress.xp)} XP";
                    break;
                case "days":
                    if (double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var per))
                        for (int d = 1; d <= 3; d++)
                        {
                            var rec = s.economy.days.Find(r => r.day == s.day - d);
                            if (rec == null) s.economy.days.Add(rec = new DayRecord { day = s.day - d });
                            rec.xp = per;
                        }
                    what = $"three days of {x} XP";
                    break;
                case "perk":
                {
                    var r = runner.Commands.TakePerk(x);
                    what = r.message;
                    break;
                }
                case "arm":
                    perkConfirm.Press(x, Time.unscaledTime);
                    what = $"{x} armed";
                    break;
                case "titlescroll":
                    // the title screen's card (the Challenges list) scrolled down this far, once it is drawn
                    if (float.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var down))
                        TsScroll?.schedule.Execute(() => TsScroll.scrollOffset = new Vector2(0, down)).StartingIn(300);
                    what = $"title card scrolled {x}";
                    break;
                case "close":
                    // the milestone cards waiting closed, as their Continue closes each
                    milestoneQueue.Clear();
                    RenderMilestone();
                    what = "milestone cards closed";
                    break;
                case "network":
                    // the top bar's network menu open, with its line on the next level
                    topMenu = x == "off" ? TopMenu.none : TopMenu.site;
                    what = $"network menu {(topMenu == TopMenu.site ? "open" : "shut")}";
                    break;
            }
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: p7:{arg}: {what}");
        }
    }
}
