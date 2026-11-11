using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Leads;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.UiModel
{
    /// <summary>One shift's lead, or who could be (Staff tab → Shift leads).</summary>
    public sealed class LeadShiftRow
    {
        public ShiftId shift;
        public string label;
        public bool current;
        public string leadId, leadName;
        public int leadLevel;
        /// <summary>No lead: the shift's most experienced Skilled or Expert person, the one the button makes lead (null with none).</summary>
        public string candidateId, candidateName;
        public int candidateLevel;
        /// <summary>The raise leading pays on this shift, per hour (its premium included).</summary>
        public double pay;
    }

    public sealed class LeadsView
    {
        public List<LeadShiftRow> rows = new List<LeadShiftRow>();
        public int led;
        public string blurb;
    }

    /// <summary>What a person's panel says about leading their shift, and the button it offers.</summary>
    public sealed class PersonLeadView
    {
        public bool isLead;
        /// <summary>A line for the panel: who leads the shift, or why they cannot.</summary>
        public string text;
        /// <summary>The button: make them lead (null when they cannot be), or stand them down.</summary>
        public string action;
        public string hint;
    }

    /// <summary>Shift leads for the HUD (round 7, Config.Leads and LeadSystem).</summary>
    public static class LeadViews
    {
        /// <summary>The floor members who could lead this shift, most experienced first.</summary>
        public static List<StaffMember> Candidates(GameState s, ShiftId shift)
        {
            var o = new List<StaffMember>();
            if (s.staff == null) return o;
            foreach (var m in StaffSystem.Members(s))
                if (m.shift == shift && m.lead != true && LeadSystem.Block(s, m) == null) o.Add(m);
            o.Sort((a, b) => b.xp != a.xp ? b.xp.CompareTo(a.xp) : string.CompareOrdinal(a.id, b.id));
            return o;
        }

        public static LeadsView Of(GameState s)
        {
            var v = new LeadsView { blurb = Blurb };
            var now = ShiftAt(s.time);
            foreach (var shift in SHIFT_IDS)
            {
                var row = new LeadShiftRow { shift = shift, label = SHIFT_BY_ID[shift].label, current = shift == now, pay = LEADS.pay * SHIFT_BY_ID[shift].premium };
                var lead = LeadSystem.LeadOf(s, shift);
                if (lead != null)
                {
                    (row.leadId, row.leadName, row.leadLevel) = (lead.id, lead.name, SkillLevel(lead.xp));
                    v.led++;
                }
                else
                {
                    var c = Candidates(s, shift);
                    if (c.Count > 0) (row.candidateId, row.candidateName, row.candidateLevel) = (c[0].id, c[0].name, SkillLevel(c[0].xp));
                }
                v.rows.Add(row);
            }
            return v;
        }

        /// <summary>The lead part of a person's panel; null for someone it does not concern (the office).</summary>
        public static PersonLeadView Person(GameState s, string id)
        {
            var m = s.staff?[id ?? ""];
            if (m == null || !StaffRoles.IsFloor(m.role)) return null;
            string shift = SHIFT_BY_ID[m.shift].label.ToLowerInvariant();
            double pay = LEADS.pay * SHIFT_BY_ID[m.shift].premium;
            if (m.lead == true)
                return new PersonLeadView
                {
                    isLead = true,
                    text = $"Leads the {shift} shift: ${Js.Fixed(pay, 2)} an hour more. {(LeadSystem.AtWork(s, m.shift) ? "At work now: the crew is a little quicker and safer." : "Away now: the shift runs on its own.")}",
                    action = "Stand down as shift lead",
                    hint = "They keep their own post and pay",
                };
            string why = LeadSystem.Block(s, m);
            var lead = LeadSystem.LeadOf(s, m.shift);
            string led = lead != null ? $"{lead.name} leads the {shift} shift." : $"The {shift} shift has no lead.";
            if (why != null) return new PersonLeadView { text = $"{led} {why}" };
            return new PersonLeadView
            {
                text = led,
                action = $"Make {shift} shift lead · +${Js.Fixed(pay, 2)}/h",
                hint = lead != null ? $"{lead.name} goes back to their own post. {Blurb}" : Blurb,
            };
        }
    }
}
