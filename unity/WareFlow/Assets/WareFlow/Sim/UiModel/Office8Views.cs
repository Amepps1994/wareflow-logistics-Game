using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Briefings;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.UiModel
{
    /// <summary>The briefings switch and what it does now (Staff tab → Shift leads, round 8).</summary>
    public sealed class BriefingView
    {
        public bool on;
        /// <summary>The shifts that hold one (those with a lead), as their labels; empty with none.</summary>
        public List<string> shifts = new List<string>();
        /// <summary>A line under the switch: what happens now, or why nothing does.</summary>
        public string text;
        /// <summary>A briefing under way now: "The evening shift's briefing with Nora, until 14:00" (null with none).</summary>
        public string now;
        public string blurb;
    }

    /// <summary>One person on the Absence and wellbeing board: who, why, until when.</summary>
    public sealed class AbsenceRow
    {
        public string id, name;
        /// <summary>"Dock checker · evening"</summary>
        public string who;
        public StaffRole role;
        /// <summary>What it is ("Off sick", "Rest day", "On a course", "Off after an accident", "Rest day booked", "Resigned") and until when.</summary>
        public string what;
        public Tone tone;
    }

    /// <summary>A strained Expert: how strained, why, and whether a rest day can be given now.</summary>
    public sealed class StrainRow
    {
        public string id, name, who;
        public StaffRole role;
        public int strain, threshold;
        public bool notice;
        public string text;
        public Tone tone;
        /// <summary>A rest day can be given now (BriefingSystem.RestBlock is null); the button's hint.</summary>
        public bool canRest;
        public string restHint;
        public bool lead;
    }

    /// <summary>
    /// The Staff tab's Absence and wellbeing board (round 8): who is away and when they are back, shifts off booked, who
    /// has resigned, agency temps standing in and posts being recruited for, and the Experts wearing down with what weighs
    /// on them, each with a rest day to give before they hand in their notice. A view of its own, read from the state as it
    /// stands (nothing is kept for it), so the staff view the tests compare stays as it was.
    /// </summary>
    public sealed class AbsenceBoard
    {
        public List<AbsenceRow> away = new List<AbsenceRow>();
        public List<AbsenceRow> booked = new List<AbsenceRow>();
        public List<AbsenceRow> leaving = new List<AbsenceRow>();
        public List<StrainRow> strained = new List<StrainRow>();
        /// <summary>Agency temps and vacancies, one line each ("2 agency temps on the night shift for sick calls, until 06:00").</summary>
        public List<string> cover = new List<string>();
        /// <summary>What weighs on the crews now ("people parking on the road", ...); empty when nothing does.</summary>
        public List<string> reasons = new List<string>();
        /// <summary>"2 away · 1 booked · 3 Experts strained", or "Everyone is in and holding up".</summary>
        public string summary;
        public int experts;
    }

    public static class Office8Views
    {
        const double HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        public static BriefingView Briefing(GameState s)
        {
            var v = new BriefingView { on = BriefingSystem.On(s), blurb = Blurb };
            foreach (var sh in SHIFT_IDS)
                if (LeadSystem.LeadOf(s, sh) != null) v.shifts.Add(SHIFT_BY_ID[sh].label);
            string list = v.shifts.Count == 0 ? null : v.shifts.Count == 1 ? $"the {v.shifts[0].ToLowerInvariant()} shift" : $"the {Join(v.shifts.ConvertAll(x => x.ToLowerInvariant()))} shifts";
            if (!v.on) v.text = list == null ? "Off. A shift needs a lead to hold a briefing." : $"Off. With them on, {list} would hold one.";
            else v.text = list == null ? "On, but no shift has a lead yet: make one above." : $"On: {list} {(v.shifts.Count == 1 ? "holds" : "hold")} a briefing, the crew called in {Js.S(BRIEFING.minutes)} minutes early.";
            var under = BriefingSystem.UnderWay(s);
            if (under != null)
            {
                var lead = LeadSystem.LeadOf(s, under.Value);
                v.now = $"The {SHIFT_BY_ID[under.Value].label.ToLowerInvariant()} shift's briefing{(lead != null ? $" with {lead.name.Split(' ')[0]}" : "")} is under way, until {Format.ClockString(NextShiftChange(s.time).at)}.";
            }
            return v;
        }

        static string Join(List<string> parts) => parts.Count <= 1 ? (parts.Count == 1 ? parts[0] : "") : $"{string.Join(", ", parts.GetRange(0, parts.Count - 1))} and {parts[parts.Count - 1]}";

        static string A(string words) => ("aeiou".IndexOf(char.ToLowerInvariant(words[0])) >= 0 ? "an " : "a ") + words;

        static string Who(StaffMember m) => $"{ROLE_LABEL[m.role]} · {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()}";

        /// <summary>"back for the evening shift tomorrow" from when they are off until.</summary>
        static string Back(GameState s, StaffMember m, double until)
        {
            // the first start of their shift at or after `until`
            double t = WarningSystem.TimeAt(Format.DayOf(until), SHIFT_BY_ID[m.shift].start);
            while (t < until - 1) t += 24 * HOUR;
            return $"back {MoraleSystem.When(s, t)}";
        }

        public static AbsenceBoard Board(GameState s)
        {
            var b = new AbsenceBoard();
            if (s.staff == null) return b;
            foreach (var m in StaffSystem.Members(s))
            {
                if (m.dismissed) continue;
                var row = new AbsenceRow { id = m.id, name = m.name, who = Who(m), role = m.role };
                if (SafetySystem.Injured(s, m))
                {
                    row.what = $"Off after an accident, {Back(s, m, m.injuredUntil.Value)}";
                    row.tone = Tone.bad;
                    b.away.Add(row);
                }
                else if (WarningSystem.Away(s, m))
                {
                    string what = m.off == StaffOff.rest ? "Rest day" : m.off == StaffOff.course ? "On a course" : "Off sick";
                    row.what = $"{what}, {Back(s, m, m.offUntil.Value)}";
                    row.tone = m.off == StaffOff.sick ? Tone.warn : Tone.info;
                    b.away.Add(row);
                }
                else if (WarningSystem.OffBooked(s, m))
                {
                    string what = m.off == StaffOff.course ? "Course booked" : "Rest day booked";
                    row.what = m.offFrom != null ? $"{what}: the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift from {MoraleSystem.When(s, m.offFrom.Value)}" : what;
                    row.tone = Tone.info;
                    b.booked.Add(row);
                }
                if (m.leavesAt != null)
                    b.leaving.Add(new AbsenceRow { id = m.id, name = m.name, who = Who(m), role = m.role, what = $"Resigned: leaves {MoraleSystem.When(s, m.leavesAt.Value)}", tone = Tone.warn });
                if (!MoraleSystem.Counts(m)) continue;
                b.experts++;
                int strain = m.strain ?? 0;
                if (strain <= 0 && m.noticeUntil == null) continue;
                int threshold = MoraleSystem.Threshold(m);
                var sr = new StrainRow
                {
                    id = m.id, name = m.name, who = Who(m), role = m.role, strain = strain, threshold = threshold, notice = m.noticeUntil != null, lead = m.lead == true,
                    tone = m.noticeUntil != null || strain >= threshold - 1 ? Tone.bad : Tone.warn,
                };
                sr.text = sr.notice ? $"Handed in their notice: leaves {MoraleSystem.When(s, m.noticeUntil.Value)}" : $"Strained {strain} of {threshold}: at {threshold} they hand in their notice";
                string block = BriefingSystem.RestBlock(s, m);
                sr.canRest = block == null;
                sr.restHint = block ?? (sr.notice
                    ? "Free: they stay, take their next shift off, and the crew runs a person short"
                    : $"Free: their next shift off (the crew a person short), easing them {Js.S(BriefingSystem.REST_EASE)} step{(BriefingSystem.REST_EASE == 1 ? "" : "s")}");
                b.strained.Add(sr);
            }
            b.strained.Sort((x, y) => x.notice != y.notice ? (x.notice ? -1 : 1) : y.strain != x.strain ? y.strain - x.strain : string.CompareOrdinal(x.id, y.id));
            var cover = s.staffing?.cover;
            if (cover != null)
                foreach (var c in cover)
                    if (c.until > s.time)
                        b.cover.Add($"{(c.count == 1 ? "An agency temp" : $"{c.count} agency temps")} ({ROLE_LABEL[StaffRoles.Of(c.role)].ToLowerInvariant()}) on the {SHIFT_BY_ID[c.shift].label.ToLowerInvariant()} shift for a sick call, until {Format.ClockString(c.until)}");
            var vacancies = s.staffing?.vacancies;
            if (vacancies != null)
                foreach (var v in vacancies)
                    b.cover.Add($"Recruiting {A(Office.RoleWords(ROLE_LABEL[v.role]))} for the {SHIFT_BY_ID[v.shift].label.ToLowerInvariant()} shift: starts {MoraleSystem.When(s, v.readyAt)}");
            b.reasons = MoraleSystem.Reasons(s);
            var parts = new List<string>();
            if (b.away.Count > 0) parts.Add($"{b.away.Count} away");
            if (b.booked.Count > 0) parts.Add($"{b.booked.Count} booked off");
            if (b.leaving.Count > 0) parts.Add($"{b.leaving.Count} leaving");
            int strained = b.strained.Count;
            if (strained > 0) parts.Add($"{strained} Expert{(strained == 1 ? "" : "s")} strained");
            b.summary = parts.Count > 0 ? string.Join(" · ", parts) : "everyone in and holding up";
            return b;
        }
    }
}
