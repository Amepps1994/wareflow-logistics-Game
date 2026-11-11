using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The Company tab (round 3, new game elements): a challenge's stars and clock when the career is one, the research
    /// programme (the project in hand, then every tier's projects with Start), the trade league's table for the month so
    /// far with the last result, and the trophies. Every figure and sentence comes from Sim/UiModel/ElementsViews.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>A research project waiting for the second press of its Start (it costs money and cannot be taken back).</summary>
        readonly ConfirmGate researchConfirm = new ConfirmGate();

        /// <summary>The Company tab's count: projects the company could start and pay for now, while none is in hand.</summary>
        int CompanyBadge(GameState s)
        {
            if (s.progress.research?.current != null || (s.tutorial != null && s.tutorial.active)) return 0;
            int n = 0;
            foreach (var d in Research.PROJECTS)
                if (ResearchSystem.Blocker(s, d) == null) n++;
            return n;
        }

        void CompanyPage(VisualElement c, GameState s)
        {
            var net = runner.Net;
            var ch = ElementsViews.Challenge(net.States, net.progress, s);
            if (ch != null) ChallengeSection(c, ch);
            // the company's accounts, in a career that keeps the real books (HudFinance)
            AccountsSections(c, s);
            // the league's table first (short, and it moves every day), then the programme, then the cabinet
            var league = LeagueSection(c, net, s);
            ResearchSection(c, s);
            // the site on screen's accreditations and audits (round 5: HudAccreditation)
            AccreditationSection(c, s);
            if (league != null) TrophySection(c, league);
            // a classic career's offer to keep real books (HudFinance)
            RealBusinessOfferSection(c, s);
        }

        // ------------------------------------------------------------------------------------------------- challenge

        static VisualElement StarRow(int earned, int of, int size)
        {
            var row = Ui.Row(2);
            for (int i = 0; i < of; i++) row.Add(StyleOv.T(i < earned ? "★" : "☆", size, i < earned ? Theme.Amber500 : Theme.Ink300, 700, false));
            return row;
        }

        void ChallengeSection(VisualElement c, ChallengeView v)
        {
            var body = Ui.Section(c, "Challenge", v.over ? "Over" : null);
            var box = StylePa.Box(Theme.Amber50, Theme.Amber100);
            StylePa.Pad(box, 11, 12, 11, 12);
            var head = Ui.Row(8);
            Ui.Kids(head, Ui.Grow(StylePa.Text(v.title, Theme.FsSub, Theme.Ink900, 800)), StarRow(v.stars, v.targets.Count, 20));
            box.Add(head);
            var brief = StylePa.Text(v.briefing, Theme.FsCaption, Theme.Ink600);
            brief.style.marginTop = 4;
            box.Add(brief);
            foreach (var t in v.targets)
            {
                var row = Ui.Row(6);
                row.style.marginTop = 6;
                Ui.Kids(row, t.done ? OvCircleCheck(Theme.Green600, 15) : OvRing(false, 13), Ui.Grow(StylePa.Text(t.text, Theme.FsMeta, t.done ? Theme.Green700 : Theme.Ink800, t.done ? 700 : 600)));
                box.Add(row);
            }
            var now = StylePa.Text($"Now: {v.now}. Best so far: {v.best}.", Theme.FsMeta, Theme.Ink700, 600);
            now.style.marginTop = 8;
            box.Add(now);
            // the clock: how much of its time has gone, and what is left (or how it ended)
            var bar = Ui.Bar(v.share, v.over ? Tone.neutral : Tone.warn, -1, 5);
            bar.style.marginTop = 8;
            box.Add(bar);
            var left = StylePa.Text(v.left, Theme.FsCaption, Theme.Ink500, 600);
            left.style.marginTop = 3;
            box.Add(left);
            body.Add(box);
        }

        // ------------------------------------------------------------------------------------------------- research

        void ResearchSection(VisualElement c, GameState s)
        {
            var v = ElementsViews.Research(s);
            var body = Ui.Section(c, "Research programme", $"{v.done} of {v.total} finished");
            var intro = StylePa.Text($"One project at a time for the whole company, paid when it starts. A finished project works at every site, for good.{(v.focus != null ? $" Company focus: {v.focus}." : "")}", Theme.FsCaption, Theme.Ink500);
            body.Add(intro);
            if (v.closed != null)
            {
                var closed = StylePa.Text(v.closed, Theme.FsMeta, Theme.Ink600, 600);
                closed.style.marginTop = 6;
                body.Add(closed);
                return;
            }
            if (v.current != null)
            {
                // the project in hand: the money card's pale blue, its progress and when it is ready
                var box = StylePa.Box(StylePa.MoneyWash, Theme.Blue100);
                StylePa.Pad(box, 10, 12, 10, 12);
                box.style.marginTop = 8;
                var head = Ui.Row(8);
                Ui.Kids(head, new FloorGlyph("flask", Theme.Blue600, 16), Ui.Grow(StylePa.Text($"In progress: {v.current}", Theme.FsBody, Theme.Ink900, 700)));
                box.Add(head);
                var fx = StylePa.Text(v.currentEffect ?? "", Theme.FsCaption, Theme.Ink600);
                fx.style.marginTop = 2;
                box.Add(fx);
                var bar = Ui.Row(8);
                bar.style.marginTop = 6;
                Ui.Kids(bar, Ui.Bar(v.share, Tone.info, -1, 6), StylePa.Text($"{Js.S(JsMath.Round(v.share * 100))}%", Theme.FsCaption, Theme.Ink600, 700, false));
                box.Add(bar);
                var ready = StylePa.Text(v.ready, Theme.FsCaption, Theme.Ink500);
                ready.style.marginTop = 3;
                box.Add(ready);
                body.Add(box);
            }
            foreach (var tier in v.tiers)
            {
                var h = StyleOv.T($"LEVEL {tier.tier} · {tier.name.ToUpperInvariant()}", Theme.FsCaption, tier.open ? Theme.Violet500 : Theme.Ink400, 700, false);
                h.style.letterSpacing = Theme.FsCaption * 0.08f;
                h.style.marginTop = 14;
                body.Add(h);
                if (tier.note != null)
                {
                    var note = StylePa.Text(tier.note, Theme.FsCaption, Theme.Ink500);
                    note.style.marginTop = 2;
                    body.Add(note);
                }
                foreach (var card in tier.cards) ResearchCardView(body, s, card);
            }
        }

        void ResearchCardView(VisualElement parent, GameState s, ResearchCard card)
        {
            bool done = card.state == ResearchCardState.done;
            bool locked = card.state == ResearchCardState.locked;
            if (done)
            {
                // a finished project folds to one line: its name and what it does now, on the pale ink
                var line = StylePa.Box(Theme.Ink50, Theme.Ink100);
                StylePa.Pad(line, 6, 12, 6, 12);
                line.style.marginTop = 4;
                var row = Ui.Row(6, false);
                Ui.Kids(row, OvCircleCheck(Theme.Green600, 14), Ui.Grow(StylePa.Text($"{StylePa.Strong(card.title, Theme.Ink700)}  {card.effect}", Theme.FsCaption, Theme.Ink500)));
                line.Add(row);
                parent.Add(line);
                return;
            }
            var box = StylePa.Box(Theme.Paper, card.state == ResearchCardState.current ? Theme.Blue300 : Theme.Ink150);
            StylePa.Pad(box, 9, 12, 9, 12);
            box.style.marginTop = 6;
            if (locked) box.style.opacity = 0.72f;
            box.Add(StylePa.Text(card.title, Theme.FsBody, done ? Theme.Ink600 : Theme.Ink900, 700));
            var blurb = StylePa.Text(card.blurb, Theme.FsCaption, Theme.Ink500);
            blurb.style.marginTop = 2;
            box.Add(blurb);
            var bottom = Ui.Row(6);
            bottom.style.marginTop = 6;
            var fx = StylePa.Text(done ? $"✓ {card.effect}" : card.effect, Theme.FsMeta, done ? Theme.Ink500 : Theme.Green700, 600);
            Ui.Kids(bottom, Ui.Grow(fx));
            if (card.state == ResearchCardState.current) bottom.Add(StylePa.Text("In progress", Theme.FsCaption, Theme.Blue600, 700, false));
            else if (card.state == ResearchCardState.open)
            {
                var price = StylePa.Text($"{Format.FmtMoney(card.cost)} · {Js.S(card.hours)} h", Theme.FsMeta, card.affordable ? Theme.Ink900 : Theme.Red700, 800, false);
                price.style.marginLeft = 8;
                bool armed = researchConfirm.Armed(card.id, Time.unscaledTime);
                string id = card.id;
                var start = StylePa.Btn(armed ? "Confirm" : "Start", () => StartResearch(id), armed ? StylePa.Kind.Danger : card.affordable ? StylePa.Kind.Primary : StylePa.Kind.Secondary, card.reason == null,
                    card.reason ?? (armed ? $"Press again to pay {Format.FmtMoney(card.cost)} and start" : $"Start for {Format.FmtMoney(card.cost)}: ready in {Js.S(card.hours)} game hours"));
                start.style.marginLeft = 8;
                bottom.Add(price);
                bottom.Add(start);
            }
            box.Add(bottom);
            if (locked && card.reason != null)
            {
                var r = Ui.Row(5);
                r.style.marginTop = 4;
                Ui.Kids(r, LockIcon(Theme.Ink500), Ui.Grow(StylePa.Text(card.reason, Theme.FsCaption, Theme.Ink500)));
                box.Add(r);
            }
            else if (card.state == ResearchCardState.open && card.reason != null)
            {
                var r = StylePa.Text(card.reason, Theme.FsCaption, Theme.Red700);
                r.style.marginTop = 3;
                box.Add(r);
            }
            parent.Add(box);
        }

        /// <summary>Start: the first press arms it (it spends money and cannot be undone), the second starts it.</summary>
        void StartResearch(string id)
        {
            panelDirty = true;
            if (!researchConfirm.Press(id, Time.unscaledTime)) return;
            Run(() => Warned(runner.Commands.StartResearch(id)));
        }

        // ------------------------------------------------------------------------------------------------- league

        /// <summary>The league's table and where the company stands; the view back for the trophies (null in a challenge career).</summary>
        LeagueView LeagueSection(VisualElement c, Network net, GameState s)
        {
            var v = ElementsViews.League(net.States, net.progress, s);
            var body = Ui.Section(c, "Trade league", v.month);
            if (v.closed != null)
            {
                body.Add(StylePa.Text(v.closed, Theme.FsCaption, Theme.Ink500));
                return null;
            }
            var div = StylePa.Text(v.division, Theme.FsBody, Theme.Ink900, 700);
            body.Add(div);
            var when = StylePa.Text(v.when, Theme.FsCaption, Theme.Ink500);
            when.style.marginTop = 2;
            body.Add(when);
            // the table: place, firm, score, on time, reputation, accidents
            var table = StylePa.Box(Theme.Paper, Theme.Ink150);
            StylePa.Pad(table, 6, 10, 6, 10);
            table.style.marginTop = 8;
            table.Add(LeagueLine("#", "Firm", "Score", "On time", "Rep.", "Acc.", Theme.Ink400, 700, false));
            foreach (var r in v.rows)
            {
                var line = LeagueLine(r.place > 0 ? r.place.ToString() : "–", r.you ? $"{r.name} (you)" : r.name, Js.S(r.score), r.shipments > 0 ? $"{Js.S(r.onTime)}%" : "–", Js.S(r.reputation), r.accidents.ToString(), r.you ? Theme.Blue700 : Theme.Ink800, r.you ? 800 : 600, r.you);
                if (r.style != null) line.tooltip = r.style;
                table.Add(line);
            }
            body.Add(table);
            var standing = StylePa.Text(v.standing, Theme.FsMeta, Theme.Ink700, 600);
            standing.style.marginTop = 6;
            body.Add(standing);
            if (v.last != null)
            {
                var last = StylePa.Text($"Last month: {v.last}", Theme.FsCaption, Theme.Ink600);
                last.style.marginTop = 4;
                body.Add(last);
            }
            var prizes = StylePa.Text($"{v.prizes} {v.awards}", Theme.FsCaption, Theme.Ink500);
            prizes.style.marginTop = 4;
            body.Add(prizes);
            return v;
        }

        /// <summary>The trophy cabinet: every league month won and trade award, newest first (the last twelve).</summary>
        void TrophySection(VisualElement c, LeagueView v)
        {
            var cab = Ui.Section(c, "Trophies", v.trophies.Count > 0 ? $"{v.trophies.Count} won" : null);
            if (v.trophies.Count == 0)
            {
                cab.Add(StylePa.Text("None yet: win a month of the league or one of the trade awards to start the cabinet.", Theme.FsCaption, Theme.Ink500));
                return;
            }
            int shown = 0;
            foreach (var t in v.trophies)
            {
                if (shown++ >= 12) break;
                var row = Ui.Row(8);
                row.style.marginTop = 4;
                Ui.Kids(row, new FloorGlyph("trophy", t.kind == "league" ? Theme.Amber600 : Theme.Violet500, 16), Ui.Grow(StylePa.Text(t.title, Theme.FsMeta, Theme.Ink800, 600)), StylePa.Text($"Day {t.day}", Theme.FsCaption, Theme.Ink400, 400, false));
                cab.Add(row);
            }
        }

        static VisualElement LeagueLine(string place, string name, string score, string onTime, string rep, string acc, Color ink, int weight, bool you)
        {
            var row = Ui.Row(6);
            row.style.paddingTop = 4;
            row.style.paddingBottom = 4;
            if (you)
            {
                row.style.backgroundColor = Theme.Blue50;
                Ui.Round(row, 6);
            }
            VisualElement Cell(string text, float width, bool grow = false, TextAnchor anchor = TextAnchor.MiddleRight)
            {
                var t = StylePa.Text(text, Theme.FsMeta, ink, weight, false);
                t.style.unityTextAlign = anchor;
                if (grow) Ui.Grow(t);
                else
                {
                    t.style.width = width;
                    t.style.flexShrink = 0;
                }
                return t;
            }
            Ui.Kids(row, Cell(place, 18, false, TextAnchor.MiddleLeft), Cell(name, 0, true, TextAnchor.MiddleLeft), Cell(score, 46), Cell(onTime, 58), Cell(rep, 38), Cell(acc, 32));
            return row;
        }
    }
}
