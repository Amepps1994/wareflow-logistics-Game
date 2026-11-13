using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD for round 8, the office and the staff: the start-of-shift briefings switch at the foot of Staff tab → Shift
    /// leads, and the Staff tab's Absence and wellbeing board. Each is drawn from a Sim/UiModel view (Office8Views) and
    /// called from its page with one line.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Shift leads' foot: start-of-shift briefings on or off, which shifts hold one, and the one under way.</summary>
        void BriefingSwitch(VisualElement body, GameState s)
        {
            var cmd = runner.Commands;
            var v = Office8Views.Briefing(s);
            // as the Roster's "Crew every forklift": the setting bold, what it means quieter under it, the toggle on the right
            var row = Ui.Row(10);
            row.style.marginTop = 12;
            var at = new VisualElement();
            at.Add(StylePa.Text("Start-of-shift briefings", Theme.FsMeta, Theme.Ink900, 700));
            at.Add(StylePa.Text(v.text, Theme.FsCaption, Theme.Ink500));
            bool on = v.on;
            var state = StylePa.Text(on ? "On" : "Off", Theme.FsCaption, on ? Theme.Blue700 : Theme.Ink500, 600, false);
            var toggle = StylePa.Switch(on, () => Quiet(() => cmd.SetBriefings(!on)), "Start-of-shift briefings: each shift with a lead holds one");
            var control = Ui.Row(6);
            Ui.Kids(control, state, toggle);
            Ui.Kids(row, Ui.Grow(at), control);
            body.Add(row);
            if (v.now != null) NoteBox(body, Tone.info, v.now);
            Hint(body, v.blurb);
        }

        /// <summary>The colour of someone's swatch: their vest on the floor, their shirt in the office.</summary>
        static string SwatchOf(StaffRole role) => StaffRoles.IsFloor(role) ? Sim.Config.Staff.VestColor(role) : Sim.Config.Staff.OFFICE_SHIRT[role];

        /// <summary>A small bold heading inside a section ("Away now").</summary>
        static void BoardHead(VisualElement body, string text, string tail = null)
        {
            var h = Ui.Row(6);
            h.style.marginTop = body.childCount > 0 ? 10 : 2;
            var l = StylePa.Text(text, Theme.FsCaption, Theme.Ink700, 700, false);
            Ui.Kids(h, l);
            if (tail != null) Ui.Kids(h, Ui.Grow(StylePa.Text(tail, Theme.FsXs, Theme.Ink500, 500, false)));
            body.Add(h);
        }

        /// <summary>One person on the board: their swatch, name (selects them), who they are and what it is, and a button at the end.</summary>
        void BoardRow(VisualElement body, string id, string name, string who, StaffRole role, string what, Tone tone, VisualElement end = null)
        {
            var r = Ui.Row(9);
            StylePa.ListRow(r, body, 38);
            var text = new VisualElement();
            var top = Ui.Row(6);
            top.style.flexWrap = Wrap.Wrap;
            Ui.Kids(top, StylePa.Text(name, Theme.FsMeta, Theme.Ink800, 600, false), StylePa.Text(who, Theme.FsXs, Theme.Ink500, 500, false));
            if (IsLead(id))
            {
                var l = StylePa.Tag("Lead", Theme.Blue100, Theme.Ink900);
                l.tooltip = "Leads the shift";
                Ui.Kids(top, l);
            }
            text.Add(top);
            var line = StylePa.Ellipsis(StylePa.Text(what, Theme.FsCaption, tone == Tone.bad ? Theme.Red700 : tone == Tone.warn ? Theme.Amber700 : Theme.Ink500, 500, false));
            line.style.marginTop = 1;
            text.Add(line);
            Ui.Kids(r, VestDot(SwatchOf(role)), Ui.Grow(text), end);
            body.Add(StylePa.Click(r, () => Select(new EntityRef(EntityKind.staff, id)), $"Show {name}", Theme.Ink50));
        }

        /// <summary>
        /// Staff tab → Absence and wellbeing (round 8): who is away and when they are back, shifts off booked, resignations,
        /// cover and vacancies, and the Experts wearing down with a rest day to give each before they hand in their notice.
        /// </summary>
        void AbsenceSection(VisualElement c, GameState s)
        {
            var cmd = runner.Commands;
            var b = Office8Views.Board(s);
            var body = Ui.Section(c, "Absence and wellbeing", b.summary);
            if (b.away.Count > 0)
            {
                BoardHead(body, "Away now", $"{b.away.Count}");
                foreach (var r in b.away) BoardRow(body, r.id, r.name, r.who, r.role, r.what, r.tone);
            }
            if (b.booked.Count > 0)
            {
                BoardHead(body, "Booked off", $"{b.booked.Count}");
                foreach (var r in b.booked) BoardRow(body, r.id, r.name, r.who, r.role, r.what, r.tone);
            }
            if (b.leaving.Count > 0)
            {
                BoardHead(body, "Leaving", $"{b.leaving.Count}");
                foreach (var r in b.leaving) BoardRow(body, r.id, r.name, r.who, r.role, r.what, r.tone);
            }
            if (b.experts > 0)
            {
                BoardHead(body, "Experts wearing down", b.strained.Count > 0 ? $"{b.strained.Count} of {b.experts}" : $"none of {b.experts}");
                foreach (var r in b.strained)
                {
                    string id = r.id;
                    var bar = Ui.Bar(Mathf.Clamp01((float)r.strain / Mathf.Max(1, r.threshold)), r.tone, 44, 4);
                    bar.tooltip = $"Strained {r.strain} of {r.threshold}";
                    var btn = StylePa.Btn("Rest day", () => Quiet(() => cmd.GiveRestDay(id)), r.canRest ? StylePa.Kind.Secondary : StylePa.Kind.Ghost, r.canRest, r.restHint);
                    var end = Ui.Row(8);
                    Ui.Kids(end, r.notice ? null : bar, btn);
                    BoardRow(body, r.id, r.name, r.who, r.role, r.text, r.tone, end);
                }
                if (b.strained.Count == 0) FloorUi.Sub(body, "Every Expert on the floor is holding up.");
            }
            if (b.cover.Count > 0)
            {
                BoardHead(body, "Cover and recruiting");
                foreach (var line in b.cover)
                {
                    var l = StylePa.Text(line, Theme.FsCaption, Theme.Ink700, 500);
                    l.style.marginTop = 3;
                    body.Add(l);
                }
            }
            if (b.away.Count == 0 && b.booked.Count == 0 && b.leaving.Count == 0 && b.experts == 0 && b.cover.Count == 0)
                FloorUi.Sub(body, "Everyone is in, nobody is booked off, and no Expert on the floor yet to wear down.");
            string weighs = b.reasons.Count > 0 ? $" Weighing on the crews now: {string.Join(", ", b.reasons)}." : "";
            Hint(body, $"Experts on the floor wear down at a site that looks after them badly and hand in their notice at their limit; a rest day given early eases them {Js.S(Sim.Systems.BriefingSystem.REST_EASE)} steps for the cost of a shift a person short.{weighs}");
        }
    }
}
