using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Morale;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Experts who may leave (config/Morale), the gentle way. Four hours into each shift, from MORALE.firstDay, the site's
    /// welfare and safety are looked at for the Experts on the floor of the crew at work: welfare well below neutral, or an
    /// accident in the last hours, strains them a step or two; a site that looks after them well (welfare at MORALE.good)
    /// eases them a step. At MORALE.notice steps (more after a raise) an Expert hands in their notice on a card: they leave
    /// once home at the end of their next shift, unless the player gives them a rest day (a shift off, staggered with their
    /// crew's others: RestStart; the crew a person short) or a raise (MORALE.raise an hour; it takes more to strain them
    /// again), from the card or their panel. A
    /// leaver is struck off and the roster takes on a rookie in their place. One notice stands at a time at a site (the next
    /// Expert past their strain waits for it to be settled). Nothing is drawn at random; a site with no
    /// strained Expert keeps nothing new in its state. Runs after the staff and safety systems.
    /// </summary>
    public static class MoraleSystem
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        /// <summary>Strain at which this person hands in their notice (MORALE.notice, and more for each raise).</summary>
        public static int Threshold(StaffMember m) => MORALE.notice + MORALE.raiseHolds * (int)JsMath.Round((m.raise ?? 0) / MORALE.raise);

        /// <summary>An Expert on the floor, on the payroll for good (not an agency temp, not let go): the people who may leave.</summary>
        public static bool Counts(StaffMember m) => StaffRoles.IsFloor(m.role) && !m.dismissed && m.agency != true && SkillLevel(m.xp) >= 3;

        /// <summary>The next time this shift starts after now.</summary>
        public static double NextStart(GameState s, ShiftId shift)
        {
            double t = WarningSystem.TimeAt(Format.DayOf(s.time), SHIFT_BY_ID[shift].start);
            while (t <= s.time) t += 24 * HOUR;
            return t;
        }

        /// <summary>
        /// The shift a rest day is taken on: their next one on which nobody else of their role and shift is off already (a
        /// rest day, a course, a sick call), so that rest days given one after another are staggered, as a shift manager
        /// would, and never leave a crew with none of a role (three evening operators all resting the same evening stopped
        /// every forklift for the shift). A week ahead at most; failing that, their next shift.
        /// </summary>
        public static double RestStart(GameState s, StaffMember m)
        {
            double first = NextStart(s, m.shift);
            for (int d = 0; d < 7; d++)
            {
                double start = first + d * 24 * HOUR;
                bool spare = true;
                foreach (var o in StaffSystem.Members(s))
                    if (o != m && o.shift == m.shift && o.role == m.role && !o.dismissed && (o.offUntil ?? -1) > start && (o.offFrom ?? double.NegativeInfinity) < start + 8 * HOUR)
                    {
                        spare = false;
                        break;
                    }
                if (spare) return start;
            }
            return first;
        }

        /// <summary>When someone handing in their notice now leaves: the end of their next shift.</summary>
        public static double LeaveAt(GameState s, StaffMember m) => NextStart(s, m.shift) + 8 * HOUR;

        /// <summary>"today 14:00", "tomorrow 22:00" or "day 9 06:00".</summary>
        public static string When(GameState s, double t)
        {
            int days = Format.DayOf(t) - Format.DayOf(s.time);
            string day = days == 0 ? "today" : days == 1 ? "tomorrow" : $"day {Format.DayOf(t)}";
            return $"{day} {Format.ClockString(t)}";
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.staff == null || s.gameOver) return;
            double look = ShiftStartedAt(s.time) + MORALE.lookAfterHours * HOUR;
            if (s.time >= look && s.time - ctx.dt < look) Look(ctx, ShiftAt(s.time));
            if (s.tick % 30 != 7) return;
            Leavers(ctx);
            Notices(ctx);
        }

        /// <summary>What weighs on the crews now, in words ("people parking on the road", ...); empty when nothing does.</summary>
        public static List<string> Reasons(GameState s)
        {
            var o = new List<string>();
            var w = StaffSystem.SiteWelfare(s);
            foreach (var r in w.reasons)
            {
                if (r.delta >= 0) continue;
                if (r.label.Contains("on the road")) o.Add("people parking on the road");
                else if (r.label.Contains("on break")) o.Add("too few seats on break");
            }
            if (RecentAccident(s)) o.Add("an accident on the floor");
            return o;
        }

        static bool RecentAccident(GameState s) => s.safety != null && s.safety.accidents > 0 && s.time - s.safety.lastAccidentAt <= MORALE.accidentHours * HOUR;

        /// <summary>Four hours into a shift: strain or ease the Experts of the crew at work.</summary>
        static void Look(SimContext ctx, ShiftId shift)
        {
            var s = ctx.s;
            if (Format.DayOf(s.time) < MORALE.firstDay || s.tutorial.active) return;
            double score = StaffSystem.SiteWelfare(s).score;
            int delta = (score < MORALE.poor ? 1 : 0) + (score < MORALE.bad ? 1 : 0) + (RecentAccident(s) ? 1 : 0);
            if (delta == 0 && score >= MORALE.good) delta = -1;
            // round 7: an HR advisor in the office, or the shift's lead at work, eases a shift with nothing wrong from
            // MORALE.poor up (without either, only from MORALE.good)
            if (delta == 0 && score >= MORALE.poor && (OfficeEffects.Of(s).hr || LeadSystem.AtWork(s, shift))) delta = -1;
            if (delta == 0) return;
            foreach (var m in StaffSystem.Members(s))
            {
                if (m.shift != shift || !Counts(m) || m.status == StaffStatus.offsite || m.noticeUntil != null) continue;
                // a lead is not worn down while they lead (round 7)
                if (delta > 0 && m.lead == true) continue;
                int v = Math.Max(0, (m.strain ?? 0) + delta);
                m.strain = v == 0 ? (int?)null : v;
            }
        }

        static string Join(List<string> parts) => parts.Count <= 1 ? (parts.Count == 1 ? parts[0] : "") : $"{string.Join(", ", parts.GetRange(0, parts.Count - 1))} and {parts[parts.Count - 1]}";

        /// <summary>One Expert past their strain hands in their notice, on a card (when no other decision is open).</summary>
        static void Notices(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tutorial.active || s.events.Any(e => !e.resolved)) return;
            // one notice at a time at a site: the next Expert past their strain waits until this one has gone or stayed
            if (StaffSystem.Members(s).Any(m => m.noticeUntil != null)) return;
            foreach (var m in StaffSystem.Members(s))
            {
                if (!Counts(m) || (m.strain ?? 0) < Threshold(m)) continue;
                HandInNotice(ctx, m);
                return;
            }
        }

        /// <summary>They hand in their notice now: it runs to the end of their next shift, told on a card (the caller checks no other decision is open).</summary>
        public static GameEvent HandInNotice(SimContext ctx, StaffMember m)
        {
            var s = ctx.s;
            m.noticeUntil = LeaveAt(s, m);
            string role = ROLE_LABEL[m.role].ToLowerInvariant();
            string shift = SHIFT_BY_ID[m.shift].label.ToLowerInvariant();
            var reasons = Reasons(s);
            string why = reasons.Count > 0 ? Join(reasons) : "too many hard shifts here lately";
            double perDay = JsMath.Round(MORALE.raise * SHIFT_BY_ID[m.shift].premium * 8);
            return EventSystem.RaiseCard(
                ctx,
                EventKind.staffNotice,
                $"{m.name} hands in their notice",
                $"{m.name}, an Expert {role} on the {shift} shift, has had enough of {why}. They leave at the end of their next shift ({When(s, m.noticeUntil.Value)}) unless you give them a rest day or a raise. A rookie would take their place.",
                EventSeverity.warning,
                new List<EventOption>
                {
                    EventSystem.Option("rest", "Give a rest day", OptionTone.primary, $"Free; they take a shift off (their next, unless another of their crew is off then) and the {shift} shift runs one short"),
                    EventSystem.Option("raise", $"Give a raise · +${Js.S(MORALE.raise)}/h", OptionTone.primary, $"About ${Js.S(perDay)} a day more; it takes longer to wear them down again"),
                    EventSystem.Option("later", "Decide later", OptionTone.neutral, "Their panel keeps both offers until they go"),
                },
                "later",
                new EntityRef(EntityKind.staff, m.id),
                new EventData { staffId = m.id });
        }

        /// <summary>Leavers whose notice has run out go once they are home: struck off, and a rookie is taken on in their place.</summary>
        static void Leavers(SimContext ctx)
        {
            var s = ctx.s;
            List<StaffMember> gone = null;
            foreach (var m in StaffSystem.Members(s))
                if (m.noticeUntil != null && s.time >= m.noticeUntil.Value && m.status == StaffStatus.offsite) (gone ??= new List<StaffMember>()).Add(m);
            if (gone == null) return;
            foreach (var m in gone)
            {
                s.staff.Remove(m.id);
                StaffSystem.PayrollChanged(s);
                string role = ROLE_LABEL[m.role].ToLowerInvariant();
                // (a career that keeps the real books recruits for the post: BusinessStaff.Recruit)
                string after = Business.On(s) ? "the roster recruits for the post." : "a rookie takes their place.";
                Helpers.Notify(ctx, NotificationSeverity.warning, $"{m.name} has left", $"An Expert {role} gone from the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift: {after}", null, true, NotificationLink.staff);
            }
            StaffSystem.SyncRoster(s);
        }

        /// <summary>The overtaken notice card: its Expert is gone, or kept already.</summary>
        public static bool Overtaken(GameState s, GameEvent ev)
        {
            var m = s.staff?[ev.data.staffId ?? ""];
            return m == null || m.noticeUntil == null;
        }

        /// <summary>The player's answer to a notice card (or its default, which leaves the notice standing).</summary>
        public static void Resolve(SimContext ctx, GameEvent ev, string optionId)
        {
            var m = ctx.s.staff?[ev.data.staffId ?? ""];
            if (m == null || m.noticeUntil == null) return;
            if (optionId == "rest") Keep(ctx, m, false);
            else if (optionId == "raise") Keep(ctx, m, true);
        }

        /// <summary>Keep someone who handed in their notice: a rest day (their next shift off) or a raise.</summary>
        public static void Keep(SimContext ctx, StaffMember m, bool raise)
        {
            var s = ctx.s;
            m.noticeUntil = null;
            string shift = SHIFT_BY_ID[m.shift].label.ToLowerInvariant();
            if (raise)
            {
                m.raise = (m.raise ?? 0) + MORALE.raise;
                m.strain = null;
                Helpers.Record(ctx, NotificationSeverity.success, $"{m.name} stays", $"A raise of ${Js.S(MORALE.raise)} an hour: now paid ${Js.Fixed(MemberWage(m), 2)} an hour on the {shift} shift.", new EntityRef(EntityKind.staff, m.id), NotificationLink.staff);
            }
            else
            {
                double start = RestStart(s, m);
                m.offFrom = start;
                m.offUntil = start + 8 * HOUR;
                m.off = StaffOff.rest;
                m.strain = MORALE.afterRest;
                Helpers.Record(ctx, NotificationSeverity.success, $"{m.name} stays", $"A rest day: they take the {shift} shift from {When(s, start)} off and are back for the one after.", new EntityRef(EntityKind.staff, m.id), NotificationLink.staff);
            }
        }
    }
}
