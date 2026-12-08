using UnityEngine;
using UnityEngine.UIElements;
using WareFlow.Sim;
using WareFlow.Sim.UiModel;

namespace WareFlow.Game
{
    /// <summary>
    /// The HUD for round 7, the office and the staff: Staff tab → Shift leads, and the lead part of a person's panel. Each
    /// is drawn from a Sim/UiModel view (LeadViews) and called from its page with one line.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Is this member of staff a shift lead (the "Lead" tag on their name)?</summary>
        bool IsLead(string id) => runner?.Net?.Active?.state?.staff?[id ?? ""]?.lead == true;

        /// <summary>Staff tab → Shift leads: each shift's lead, or a button making its most experienced Skilled or Expert person lead.</summary>
        void LeadsSection(VisualElement c, GameState s)
        {
            var cmd = runner.Commands;
            var v = LeadViews.Of(s);
            var body = Ui.Section(c, "Shift leads", $"{v.led} of {v.rows.Count} shifts led");
            foreach (var r in v.rows)
            {
                var row = Ui.Row(8);
                row.style.marginTop = 4;
                row.style.minHeight = 30;
                Ui.Pad(row, 2, 6);
                if (r.current)
                {
                    row.style.backgroundColor = Theme.Blue50;
                    Ui.Round(row, 7);
                }
                var label = StylePa.Text($"{r.label}{(r.current ? " · on duty" : "")}", Theme.FsMeta, Theme.Ink800, 600, false);
                label.style.minWidth = 118;
                VisualElement who;
                VisualElement button = null;
                if (r.leadId != null)
                {
                    string id = r.leadId;
                    who = StyleRp.Link(r.leadName, Theme.FsMeta, () => Select(new EntityRef(EntityKind.staff, id)));
                    button = StylePa.Btn("Stand down", () => Quiet(() => cmd.StandDownLead(id)), StylePa.Kind.Ghost, true, $"{r.leadName} keeps their post and their own pay");
                }
                else if (r.candidateId != null)
                {
                    string id = r.candidateId;
                    who = StylePa.Text("No lead", Theme.FsCaption, Theme.Ink500, 500, false);
                    button = StylePa.Btn($"Make {r.candidateName.Split(' ')[0]} lead · +${Js.Fixed(r.pay, 2)}/h", () => Quiet(() => cmd.MakeLead(id)), StylePa.Kind.Secondary, true,
                        $"{r.candidateName}, the {r.label.ToLowerInvariant()} shift's most experienced {(r.candidateLevel >= 3 ? "Expert" : "Skilled")} person");
                }
                else who = StylePa.Text("No lead: nobody Skilled yet", Theme.FsCaption, Theme.Ink500, 500, false);
                Ui.Kids(row, label, Ui.Grow(who), button);
                body.Add(row);
            }
            Hint(body, $"{v.blurb} Anyone else Skilled or Expert can be made lead from their panel.");
            // round 8: start-of-shift briefings, run by the leads (HudOffice8)
            BriefingSwitch(body, s);
        }

        /// <summary>
        /// The batch pictures' steps for round 7 (Editor/HudShot, "o7:..."): "o7:office:3" rents the office to that level and
        /// fills every desk, "o7:clock:8.6" runs the game on to that hour of the day (the next time it comes round),
        /// "o7:lead:day" makes one of the shift's people on site (a dock checker first, made an Expert) its lead, "o7:trophies:3" gives the
        /// company that many trophies, "o7:who:meeting" selects the first office worker doing that (OfficeDay).
        /// </summary>
        void ShotOffice7(string arg)
        {
            var net = runner.Net;
            var s = net.Active.state;
            var cmd = runner.Commands;
            var a = (arg ?? "").Split(':');
            string step = a.Length > 0 ? a[0] : "", x = a.Length > 1 ? a[1] : "";
            string what = "nothing";
            switch (step)
            {
                case "office":
                {
                    int level = int.TryParse(x, out var l) ? Mathf.Clamp(l, 1, 3) : 3;
                    s.upgrades[UpgradeId.siteOffice] = level;
                    var want = level >= 3
                        ? new[] { (OfficeRole.manager, 1), (OfficeRole.logistics, 2), (OfficeRole.accountant, 1), (OfficeRole.it, 1), (OfficeRole.sales, 2), (OfficeRole.hr, 1), (OfficeRole.safety, 1) }
                        : level == 2
                            ? new[] { (OfficeRole.manager, 1), (OfficeRole.logistics, 1), (OfficeRole.accountant, 1), (OfficeRole.sales, 1) }
                            : new[] { (OfficeRole.logistics, 1), (OfficeRole.accountant, 1) };
                    var said = new System.Collections.Generic.List<string>();
                    foreach (var (role, n) in want) said.Add(cmd.SetOfficeCount(role, n).message);
                    what = string.Join("; ", said);
                    break;
                }
                case "clock":
                {
                    double hour = double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) ? h : 8.6;
                    double at = Sim.Systems.WarningSystem.TimeAt(Format.DayOf(s.time), hour);
                    if (at <= s.time) at += Sim.Config.Balance.DAY_SIM_SECONDS;
                    int ticks = (int)System.Math.Ceiling((at - s.time) / Sim.Config.Balance.TICK);
                    runner.FastForward(ticks);
                    what = $"ran {ticks} ticks to {Format.ClockString(net.Active.state.time)}";
                    break;
                }
                case "lead":
                {
                    var shift = System.Enum.TryParse<ShiftId>(x, out var sh) ? sh : ShiftId.day;
                    StaffMember pick = null;
                    foreach (var m in Sim.Systems.StaffSystem.Members(s))
                        if (m.shift == shift && StaffRoles.IsFloor(m.role) && !m.dismissed && m.agency != true && m.status != StaffStatus.offsite && (pick == null || m.role == StaffRole.checker && pick.role != StaffRole.checker)) pick = m;
                    if (pick != null)
                    {
                        pick.xp = System.Math.Max(pick.xp, Sim.Config.Staff.SKILL.xpFor[2]);
                        what = cmd.MakeLead(pick.id).message;
                    }
                    break;
                }
                case "trophies":
                {
                    int n = int.TryParse(x, out var k) ? k : 3;
                    var league = net.progress.league ??= new LeagueState();
                    for (int i = league.trophies.Count; i < n; i++) league.trophies.Add(new Trophy { kind = "league", title = $"Trade league, month {i + 1}", month = i, day = s.day });
                    what = $"{league.trophies.Count} trophies";
                    break;
                }
                case "until":
                {
                    // run on a game minute at a time (three hours at most) until someone in the office is doing this, and select them
                    Sim.Systems.OfficeDoing doing = System.Enum.TryParse<Sim.Systems.OfficeDoing>(x, out var d0) ? d0 : Sim.Systems.OfficeDoing.visit;
                    for (int k = 0; k < 180; k++)
                    {
                        s = net.Active.state;
                        StaffMember found = null;
                        foreach (var m in Sim.Systems.OfficeEffects.OfficeStaff(s))
                            if (m.post is PostOffice && m.status == StaffStatus.working && Sim.Systems.OfficeDay.At(s, m, s.time) is var o && o.doing == doing && !o.walking)
                            {
                                found = m;
                                break;
                            }
                        if (found != null)
                        {
                            Select(new EntityRef(EntityKind.staff, found.id));
                            what = $"{Format.ClockString(s.time)} {found.name} ({found.role}): {Sim.Systems.StaffSystem.StaffActivity(s, found)}";
                            break;
                        }
                        runner.FastForward((int)System.Math.Round(Sim.Config.Balance.SIM_SECONDS_PER_GAME_MINUTE / Sim.Config.Balance.TICK));
                    }
                    break;
                }
                case "near":
                {
                    // the camera close on a shift's lead (o7:near:day:6), nothing selected
                    var shift = System.Enum.TryParse<ShiftId>(x, out var sh0) ? sh0 : ShiftId.day;
                    var lead = Sim.Systems.LeadSystem.LeadOf(s, shift);
                    var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
                    float dist = a.Length > 2 && float.TryParse(a[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : 6;
                    if (lead != null && rig != null)
                    {
                        Select(null);
                        ClosePanel();
                        var at = Describe.EntityWorldPos(s, Sim.Layout.Site.GetLayout(s), new EntityRef(EntityKind.staff, lead.id));
                        if (at != null)
                        {
                            rig.follow = null;
                            rig.target = new Vector3((float)at.Value.x, (float)at.Value.y + 0.9f, -(float)at.Value.z);
                            rig.distance = dist;
                            rig.pitch = 48;
                        }
                        what = $"{lead.name} ({lead.role}, {Sim.Systems.StaffSystem.StaffActivity(s, lead)})";
                    }
                    break;
                }
                case "who":
                {
                    if (x == "lead")
                    {
                        var lead = Sim.Systems.LeadSystem.LeadOf(s, Sim.Config.Staff.ShiftAt(s.time));
                        if (lead != null) Select(new EntityRef(EntityKind.staff, lead.id));
                        what = lead?.name ?? "no lead on shift";
                        break;
                    }
                    Sim.Systems.OfficeDoing doing = System.Enum.TryParse<Sim.Systems.OfficeDoing>(x, out var d) ? d : Sim.Systems.OfficeDoing.desk;
                    foreach (var m in Sim.Systems.OfficeEffects.OfficeStaff(s))
                        if (m.post is PostOffice && m.status == StaffStatus.working && Sim.Systems.OfficeDay.At(s, m, s.time).doing == doing)
                        {
                            Select(new EntityRef(EntityKind.staff, m.id));
                            what = $"{m.name} ({m.role}): {Sim.Systems.StaffSystem.StaffActivity(s, m)}";
                            break;
                        }
                    break;
                }
            }
            Debug.Log($"WareFlow HUD shot: o7:{arg} -> {what}");
        }

        /// <summary>A person's panel → Shift lead: who leads their shift, and making them lead or standing them down.</summary>
        void LeadSection(VisualElement c, GameState s, Sim.Commands.GameCommands cmd, string staffId)
        {
            var v = LeadViews.Person(s, staffId);
            if (v == null) return;
            var sec = Ui.Section(c, "Shift lead", v.isLead ? "leads the shift" : null);
            FloorUi.Note(sec, v.text, v.isLead ? Tone.good : Tone.info);
            if (v.action == null) return;
            bool stand = v.isLead;
            var b = StyleRp.Act(v.action, null, stand ? StyleRp.Variant.secondary : StyleRp.Variant.primary, true, v.hint);
            b.style.marginTop = 6;
            Pad(b, 4, 9);
            b.clickable.clickedWithEventInfo += evt =>
            {
                if (evt is IPointerEvent pe && pe.clickCount > 1) return;
                if (!FloorOnce($"lead:{staffId}")) return;
                Run(() => Warned(stand ? cmd.StandDownLead(staffId) : cmd.MakeLead(staffId)));
            };
            sec.Add(b);
            if (!stand) FloorUi.Hint(sec, v.hint, 3);
        }
    }
}
