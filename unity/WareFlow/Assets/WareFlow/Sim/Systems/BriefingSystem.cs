using System;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Briefings;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Start-of-shift briefings (Config.Briefings; round 8). With them on (Staffing.briefings), each floor shift with a
    /// lead is called in BRIEFING.minutes early (StaffSystem.Due): its crew waits in the break area as it always has
    /// before a shift, and its lead goes to the board on the break area's east wall (StaffSystem.BreakSlot: LEAD_SLOT)
    /// and runs the briefing until the shift starts; then everyone goes to their posts as before. While the lead is at
    /// work, the briefed shift's floor crew works a little faster (StaffSystem.ShiftPace) and keeps to the walkways
    /// (PolicySystem.NearMissCooldown). Pure reads; nothing drawn at random; a site with briefings off reads 1
    /// everywhere and calls its crews as before.
    ///
    /// Also round 8's proactive rest day (the Staff tab's Absence and wellbeing board): a strained Expert can be given a
    /// shift off before they hand in their notice, which eases them REST_EASE steps.
    /// </summary>
    public static class BriefingSystem
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Strain a rest day given before any notice takes away (a rest day given at a notice leaves MORALE.afterRest).</summary>
        public const int REST_EASE = 2;

        /// <summary>Briefings are on at this site.</summary>
        public static bool On(GameState s) => s?.staffing?.briefings == true;

        /// <summary>Does this shift hold a briefing: briefings on and a lead on its roster?</summary>
        public static bool Holds(GameState s, ShiftId shift) => On(s) && LeadSystem.LeadOf(s, shift) != null;

        /// <summary>The game minutes this person is called in earlier than usual (BRIEFING.minutes for the floor crew of a shift that holds one, else 0).</summary>
        public static double CallEarly(GameState s, StaffMember m) => On(s) && StaffRoles.IsFloor(m.role) && Holds(s, m.shift) ? BRIEFING.minutes : 0;

        /// <summary>The shift whose briefing is under way now (the last BRIEFING.minutes before it starts), or null.</summary>
        public static ShiftId? UnderWay(GameState s)
        {
            if (!On(s)) return null;
            var next = NextShiftChange(s.time);
            if (next.at - s.time > BRIEFING.minutes * MIN + 1e-6) return null;
            return Holds(s, next.shift) ? next.shift : (ShiftId?)null;
        }

        /// <summary>When the briefing under way ends (the shift's start), or null with none.</summary>
        public static double? EndsAt(GameState s) => UnderWay(s) != null ? NextShiftChange(s.time).at : (double?)null;

        /// <summary>Is this person at the briefing now: of the shift being briefed, arrived in the break area (its lead at the board)?</summary>
        public static bool InBriefing(GameState s, StaffMember m)
        {
            if (m == null || !StaffRoles.IsFloor(m.role) || m.dismissed || !(m.post is PostBreak) || m.status != StaffStatus.idle) return false;
            var sh = UnderWay(s);
            return sh != null && m.shift == sh.Value;
        }

        /// <summary>Is this person running the briefing now (its lead, at the board)?</summary>
        public static bool Running(GameState s, StaffMember m) => m?.lead == true && InBriefing(s, m);

        /// <summary>
        /// The lead of the shift about to start, coming in for its briefing: they take the place at the board
        /// (LEAD_SLOT) in the break area rather than a seat. False on their own shift (a rest break takes a seat as before).
        /// </summary>
        public static bool AtTheBoard(GameState s, StaffMember m)
        {
            if (m?.lead != true || !On(s) || !StaffRoles.IsFloor(m.role) || m.shift == ShiftAt(s.time)) return false;
            return m.shift == NextShiftChange(s.time).shift;
        }

        /// <summary>What someone at the briefing is doing, for their panel ("Running the evening shift's briefing: ...").</summary>
        public static string Doing(GameState s, StaffMember m)
        {
            string shift = SHIFT_BY_ID[m.shift].label.ToLowerInvariant();
            string until = Format.ClockString(NextShiftChange(s.time).at);
            if (m.lead == true) return $"Running the {shift} shift's briefing at the board: the plan for the shift and a safety point, until {until}";
            var lead = LeadSystem.LeadOf(s, m.shift);
            bool there = lead != null && InBriefing(s, lead);
            return there ? $"At the {shift} shift's briefing with {lead.name.Split(' ')[0]}, until {until}" : $"Waiting in the break area for the {shift} shift's briefing";
        }

        /// <summary>Was this floor member's shift briefed, its lead at work now? (Exactly false with briefings off.)</summary>
        public static bool Briefed(GameState s, StaffMember m) => On(s) && LeadSystem.Led(s, m);

        /// <summary>The pace a briefing gives its shift's floor crew while the lead is at work (1 otherwise).</summary>
        public static double Pace(GameState s, StaffMember m) => Briefed(s, m) ? BRIEFING.pace : 1;

        /// <summary>What a briefing does to the time before someone of the shift can be in another near miss (1 otherwise).</summary>
        public static double NearMissFactor(GameState s, StaffMember m) => Briefed(s, m) ? BRIEFING.nearMissCooldown : 1;

        /// <summary>Turn briefings on or off for the site.</summary>
        public static ServiceResult Set(SimContext ctx, bool on)
        {
            var s = ctx.s;
            if (s.staffing == null) return new ServiceResult { ok = false, message = "Nobody works here yet." };
            if (on == On(s)) return new ServiceResult { ok = true, message = on ? "Shift briefings are on already." : "Shift briefings are off already." };
            s.staffing.briefings = on ? true : (bool?)null;
            int led = 0;
            foreach (var sh in SHIFT_IDS) if (LeadSystem.LeadOf(s, sh) != null) led++;
            string msg = on
                ? led == 0
                    ? $"Shift briefings on: a shift holds one once it has a lead (Staff tab → Shift leads). Its crew then comes in {Js.S(BRIEFING.minutes)} minutes early."
                    : $"Shift briefings on: {(led == 1 ? "the shift with a lead holds one" : $"the {led} shifts with a lead hold one")} at the board in the break area, its crew called in {Js.S(BRIEFING.minutes)} minutes early."
                : "Shift briefings off: crews are called in at the usual time.";
            Helpers.Record(ctx, NotificationSeverity.info, on ? "Shift briefings on" : "Shift briefings off", msg, null, NotificationLink.staff);
            return new ServiceResult { ok = true, message = msg };
        }

        // ------------------------------------------------------------------------------------------- a rest day, early

        /// <summary>Why this person cannot be given a rest day for their strain now, or null.</summary>
        public static string RestBlock(GameState s, StaffMember m)
        {
            if (m == null) return "Nobody by that name works here.";
            if (!MoraleSystem.Counts(m)) return "A rest day for strain is for the floor's Experts.";
            if (m.noticeUntil == null && (m.strain ?? 0) <= 0) return $"{m.name} is holding up well: no rest day needed.";
            if (WarningSystem.Away(s, m)) return $"{m.name} is away from work already.";
            if (WarningSystem.OffBooked(s, m)) return $"{m.name} has a shift off booked already.";
            if (m.leavesAt != null) return $"{m.name} has resigned and is working their notice.";
            return null;
        }

        /// <summary>
        /// Give a strained Expert a rest day: their next shift off (staggered with their crew's others, MoraleSystem.RestStart),
        /// easing them REST_EASE steps; at a notice it is the notice card's rest day (MoraleSystem.Keep).
        /// </summary>
        public static ServiceResult GiveRestDay(SimContext ctx, string staffId)
        {
            var s = ctx.s;
            var m = s.staff?[staffId ?? ""];
            string why = RestBlock(s, m);
            if (why != null) return new ServiceResult { ok = false, message = why };
            if (m.noticeUntil != null)
            {
                MoraleSystem.Keep(ctx, m, false);
                return new ServiceResult { ok = true, message = $"{m.name} stays: a rest day." };
            }
            double start = MoraleSystem.RestStart(s, m);
            m.offFrom = start;
            m.offUntil = start + 8 * 60 * MIN;
            m.off = StaffOff.rest;
            int left = Math.Max(0, (m.strain ?? 0) - REST_EASE);
            m.strain = left == 0 ? (int?)null : left;
            string shift = SHIFT_BY_ID[m.shift].label.ToLowerInvariant();
            string msg = $"A rest day for {m.name}: they take the {shift} shift from {MoraleSystem.When(s, start)} off, and the crew runs a person short. {(left == 0 ? "It eases their strain away." : $"Strained {left} of {MoraleSystem.Threshold(m)} after it.")}";
            Helpers.Record(ctx, NotificationSeverity.success, $"{m.name}: a rest day", msg, new EntityRef(EntityKind.staff, m.id), NotificationLink.staff);
            return new ServiceResult { ok = true, message = msg };
        }
    }
}
