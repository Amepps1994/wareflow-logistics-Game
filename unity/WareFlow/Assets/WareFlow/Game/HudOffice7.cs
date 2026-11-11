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
