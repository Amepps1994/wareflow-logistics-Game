using System.Runtime.CompilerServices;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Leads;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Shift leads (Config.Leads; round 7): one member of each floor shift promoted to lead it (StaffMember.lead). While
    /// the lead is on site their shift's floor crew works a little faster (StaffSystem.ShiftPace) and keeps to the
    /// walkways (NearMissCooldown), and MoraleSystem eases the shift's Experts on a shift with nothing else wrong. Pure
    /// reads, cached for the tick (every forklift asks every tick); a site with no lead reads 1 everywhere, exactly.
    /// </summary>
    public static class LeadSystem
    {
        sealed class Cached
        {
            public long tick;
            /// <summary>Is each shift's lead at work (on site), by ShiftId.</summary>
            public bool[] atWork;
        }

        static readonly ConditionalWeakTable<GameState, Cached> cache = new ConditionalWeakTable<GameState, Cached>();

        /// <summary>A lead was made or stood down, or someone left (commands between ticks): the next read computes afresh.</summary>
        public static void Changed(GameState s) => cache.Remove(s);

        /// <summary>The lead of a shift (on the roster), or null.</summary>
        public static StaffMember LeadOf(GameState s, ShiftId shift)
        {
            if (s.staff == null) return null;
            foreach (var m in StaffSystem.Members(s))
                if (m.lead == true && m.shift == shift && !m.dismissed && StaffRoles.IsFloor(m.role)) return m;
            return null;
        }

        /// <summary>Is this shift's lead on site now?</summary>
        public static bool AtWork(GameState s, ShiftId shift)
        {
            if (s.staff == null) return false;
            if (!cache.TryGetValue(s, out var hit) || hit.tick != s.tick)
            {
                var at = new bool[3];
                foreach (var m in StaffSystem.Members(s))
                    if (m.lead == true && !m.dismissed && StaffRoles.IsFloor(m.role) && m.status != StaffStatus.offsite) at[(int)m.shift] = true;
                hit = new Cached { tick = s.tick, atWork = at };
                cache.Remove(s);
                cache.Add(s, hit);
            }
            return hit.atWork[(int)shift];
        }

        /// <summary>Is this floor member's shift led right now (their lead on site)?</summary>
        public static bool Led(GameState s, StaffMember m) => m != null && StaffRoles.IsFloor(m.role) && AtWork(s, m.shift);

        /// <summary>The pace a lead on site gives their shift's floor crew (1 otherwise).</summary>
        public static double Pace(GameState s, StaffMember m) => Led(s, m) ? LEADS.pace : 1;

        /// <summary>What a lead on site does to the time before someone of their shift can be in another near miss (1 otherwise).</summary>
        public static double NearMissFactor(GameState s, StaffMember m) => Led(s, m) ? LEADS.nearMissCooldown : 1;

        /// <summary>Why this person cannot be made lead of their shift now, or null.</summary>
        public static string Block(GameState s, StaffMember m)
        {
            if (m == null) return "Nobody by that name works here.";
            if (!StaffRoles.IsFloor(m.role)) return "Shift leads are on the floor: the office has the operations manager.";
            if (m.lead == true) return $"{m.name} leads the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift already.";
            if (m.agency == true) return "An agency temp cannot lead a shift.";
            if (m.dismissed) return $"{m.name} is off the roster.";
            if (m.leavesAt != null) return $"{m.name} has resigned and is working their notice.";
            if (SkillLevel(m.xp) < LEADS.minLevel) return $"{m.name} is a rookie: a lead is Skilled or Expert.";
            return null;
        }

        /// <summary>
        /// Make someone lead of their shift: their shift's lead until now (if any) goes back to their post alone; being
        /// promoted lifts their strain and takes back a notice they handed in.
        /// </summary>
        public static ServiceResult Promote(SimContext ctx, string staffId)
        {
            var s = ctx.s;
            var m = s.staff?[staffId ?? ""];
            string why = Block(s, m);
            if (why != null) return new ServiceResult { ok = false, message = why };
            string shift = SHIFT_BY_ID[m.shift].label.ToLowerInvariant();
            var was = LeadOf(s, m.shift);
            if (was != null) was.lead = null;
            m.lead = true;
            m.strain = null;
            bool stays = m.noticeUntil != null;
            m.noticeUntil = null;
            // a notice card still open about them is overtaken (MoraleSystem.Overtaken reads the notice gone)
            Changed(s);
            StaffSystem.PayrollChanged(s);
            string msg = $"{m.name} leads the {shift} shift: ${Js.S(LEADS.pay)} an hour more, now ${Js.Fixed(MemberWage(m), 2)}.{(was != null ? $" {was.name} goes back to their own post." : "")}{(stays ? " They take back their notice." : "")}";
            Helpers.Record(ctx, NotificationSeverity.success, $"{m.name}: {shift} shift lead", msg, new EntityRef(EntityKind.staff, m.id), NotificationLink.staff);
            return new ServiceResult { ok = true, message = msg };
        }

        /// <summary>Stand a lead down: they keep their post and their own pay.</summary>
        public static ServiceResult StandDown(SimContext ctx, string staffId)
        {
            var s = ctx.s;
            var m = s.staff?[staffId ?? ""];
            if (m == null) return new ServiceResult { ok = false, message = "Nobody by that name works here." };
            if (m.lead != true) return new ServiceResult { ok = false, message = $"{m.name} is not a shift lead." };
            m.lead = null;
            Changed(s);
            StaffSystem.PayrollChanged(s);
            string msg = $"{m.name} no longer leads the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift: back to ${Js.Fixed(MemberWage(m), 2)} an hour.";
            Helpers.Record(ctx, NotificationSeverity.info, $"{m.name} stands down", msg, new EntityRef(EntityKind.staff, m.id), NotificationLink.staff);
            return new ServiceResult { ok = true, message = msg };
        }
    }
}
