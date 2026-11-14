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

        /// <summary>
        /// The batch pictures' steps for round 8 (Editor/HudShot, "o8:..."): "o8:lead:evening" makes that shift's most
        /// experienced floor member (a dock checker first) an Expert and its lead, "o8:brief:on" turns briefings on,
        /// "o8:until:brief" runs on a game minute at a time until a briefing is under way with its lead at the board,
        /// "o8:board:7:200:38" puts the camera on the board (distance, yaw, pitch), "o8:who:lead" selects the lead running
        /// it, "o8:absent" sends people off sick and on a rest day and strains a few Experts for the board,
        /// "o8:vacancy" opens a post being recruited for (with the real books on: biz:on), "o8:until:courier" (candidate,
        /// auditor) runs on until such a visitor is in, not walking, and "o8:near:auditor:5:200:40" puts the camera on them.
        /// </summary>
        void ShotOffice8(string arg)
        {
            var net = runner.Net;
            var s = net.Active.state;
            var cmd = runner.Commands;
            var a = (arg ?? "").Split(':');
            string step = a.Length > 0 ? a[0] : "", x = a.Length > 1 ? a[1] : "";
            float F(int i, float d) => a.Length > i && float.TryParse(a[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : d;
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            void Look(double px, double pz, float y, float dist, float yaw, float pitch)
            {
                if (rig == null) return;
                Select(null);
                ClosePanel();
                rig.follow = null;
                rig.target = new Vector3((float)px, y, -(float)pz);
                rig.distance = dist;
                rig.yaw = yaw;
                rig.pitch = pitch;
            }
            int minute = (int)System.Math.Round(Sim.Config.Balance.SIM_SECONDS_PER_GAME_MINUTE / Sim.Config.Balance.TICK);
            string what = "nothing";
            switch (step)
            {
                case "lead":
                {
                    var shift = System.Enum.TryParse<ShiftId>(x, out var sh) ? sh : ShiftId.evening;
                    StaffMember pick = null;
                    foreach (var m in Sim.Systems.StaffSystem.Members(s))
                        if (m.shift == shift && StaffRoles.IsFloor(m.role) && !m.dismissed && m.agency != true && (pick == null || m.role == StaffRole.checker && pick.role != StaffRole.checker)) pick = m;
                    if (pick != null)
                    {
                        pick.xp = System.Math.Max(pick.xp, Sim.Config.Staff.SKILL.xpFor[2]);
                        what = cmd.MakeLead(pick.id).message;
                    }
                    break;
                }
                case "brief":
                    what = cmd.SetBriefings(x != "off").message;
                    break;
                case "until":
                {
                    for (int k = 0; k < 24 * 60; k++)
                    {
                        s = net.Active.state;
                        if (x == "brief")
                        {
                            var under = Sim.Systems.BriefingSystem.UnderWay(s);
                            var lead = under != null ? Sim.Systems.LeadSystem.LeadOf(s, under.Value) : null;
                            int there = 0;
                            foreach (var m in Sim.Systems.StaffSystem.Members(s)) if (Sim.Systems.BriefingSystem.InBriefing(s, m)) there++;
                            if (lead != null && Sim.Systems.BriefingSystem.Running(s, lead) && there >= 4)
                            {
                                what = $"{Format.ClockString(s.time)}: {lead.name} briefing {there - 1}";
                                break;
                            }
                        }
                        else if (x == "interview")
                        {
                            var found = Sim.Systems.OfficeVisitors.At(s, s.time).Find(o => o.kind == Sim.Systems.VisitorKind.candidate && o.atTable);
                            if (found.id != null)
                            {
                                what = $"{Format.ClockString(s.time)}: {found.id} {found.doing}";
                                break;
                            }
                        }
                        else if (System.Enum.TryParse<Sim.Systems.VisitorKind>(x, out var kind))
                        {
                            var found = Sim.Systems.OfficeVisitors.At(s, s.time).Find(o => o.kind == kind && !o.walking);
                            if (found.id != null)
                            {
                                what = $"{Format.ClockString(s.time)}: {found.id} {found.doing}";
                                break;
                            }
                        }
                        runner.FastForward(minute);
                    }
                    break;
                }
                case "board":
                {
                    var spot = Sim.Layout.Walkways.BreakSlotAt(Sim.Layout.Site.GetLayout(s), Sim.Config.Briefings.LEAD_SLOT);
                    Look(spot.x - 1.6, spot.z, (float)Sim.Layout.Site.FLOOR_Y + 1.0f, F(1, 7), F(2, 200), F(3, 38));
                    what = $"board at {spot.x:0.0}, {spot.z:0.0}";
                    break;
                }
                case "who":
                {
                    var under = Sim.Systems.BriefingSystem.UnderWay(s);
                    var lead = under != null ? Sim.Systems.LeadSystem.LeadOf(s, under.Value) : Sim.Systems.LeadSystem.LeadOf(s, Sim.Config.Staff.ShiftAt(s.time));
                    if (lead != null) Select(new EntityRef(EntityKind.staff, lead.id));
                    what = lead != null ? $"{lead.name}: {Sim.Systems.StaffSystem.StaffActivity(s, lead)}" : "no lead";
                    break;
                }
                case "absent":
                {
                    var crew = new System.Collections.Generic.List<StaffMember>();
                    foreach (var m in Sim.Systems.StaffSystem.Members(s)) if (StaffRoles.IsFloor(m.role) && !m.dismissed && m.agency != true && m.status == StaffStatus.offsite && m.lead != true) crew.Add(m);
                    crew.Sort((p, q) => string.CompareOrdinal(p.id, q.id));
                    double hour = 60 * Sim.Config.Balance.SIM_SECONDS_PER_GAME_MINUTE;
                    if (crew.Count >= 5)
                    {
                        (crew[0].off, crew[0].offUntil, crew[0].offFrom) = (StaffOff.sick, s.time + 9 * hour, null);
                        double rest = Sim.Systems.MoraleSystem.RestStart(s, crew[1]);
                        (crew[1].off, crew[1].offFrom, crew[1].offUntil) = (StaffOff.rest, rest, rest + 8 * hour);
                        (crew[2].xp, crew[2].strain) = (Sim.Config.Staff.SKILL.xpFor[2], 2);
                        (crew[3].xp, crew[3].strain) = (Sim.Config.Staff.SKILL.xpFor[2], 1);
                        crew[4].xp = Sim.Config.Staff.SKILL.xpFor[2];
                        what = $"{crew[0].name} sick, {crew[1].name} rest booked, {crew[2].name} and {crew[3].name} strained";
                    }
                    panelDirty = true;
                    break;
                }
                case "audit":
                {
                    // an announced audit today, 08:00 to 16:00 (the auditor's day), for the pictures
                    var book = net.progress.accreditation ??= new AccreditationBook();
                    int day = Format.DayOf(s.time);
                    double at = Sim.Systems.WarningSystem.TimeAt(day, 8);
                    book.audits.RemoveAll(au => au.site == s.siteId);
                    book.audits.Add(new Audit { id = "AU-shot", site = s.siteId, scheme = "iso9001", at = at, until = at + 8 * 60 * Sim.Config.Balance.SIM_SECONDS_PER_GAME_MINUTE, fee = 0, bookedDay = day });
                    what = $"audit today {Format.ClockString(at)}";
                    break;
                }
                case "vacancy":
                {
                    // one more dock checker on the evening shift: the real books recruit for the post (BusinessStaff.Recruit)
                    int n = s.staffing.roster.counts[ShiftId.evening].TryGetValue(FloorRole.checker, out var c) ? c : 0;
                    what = cmd.SetStaffCount(ShiftId.evening, FloorRole.checker, n + 1).message;
                    runner.FastForward(minute);
                    s = net.Active.state;
                    what += $"; {s.staffing.vacancies?.Count ?? 0} vacancies";
                    break;
                }
                case "near":
                {
                    if (System.Enum.TryParse<Sim.Systems.VisitorKind>(x, out var kind))
                    {
                        var found = Sim.Systems.OfficeVisitors.At(s, s.time).Find(o => o.kind == kind);
                        if (found.id != null)
                        {
                            Look(found.x, found.z, (float)Sim.Layout.OfficeDesks.OFFICE_BLOCK.floorY + 0.9f, F(2, 6), F(3, 200), F(4, 42));
                            what = $"{found.id} at {found.x:0.0}, {found.z:0.0}: {found.doing}";
                        }
                    }
                    break;
                }
            }
            Debug.Log($"WareFlow HUD shot: o8:{arg} -> {what}");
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
