using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Courses (Config.Courses): send one person to learn a second strength on top of their trait (StaffMember.course,
    /// read through StaffSystem.EffectsOf). Without a training centre they spend their next shift at the college (their
    /// crew runs a person short); with one it is run on site, a quarter cheaper. One course per person; it eases an
    /// Expert's strain a step. Nothing is drawn at random.
    /// </summary>
    public static class CourseSystem
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>The courses open to this person's role, leaving out the one that teaches the trait they have.</summary>
        public static List<CourseDef> CoursesFor(StaffMember m)
        {
            var o = new List<CourseDef>();
            if (m == null) return o;
            foreach (var c in Courses.COURSES)
                if (System.Array.IndexOf(c.roles, m.role) >= 0 && c.teaches != m.trait) o.Add(c);
            return o;
        }

        public static CourseDef Find(StaffTraitId teaches)
        {
            foreach (var c in Courses.COURSES) if (c.teaches == teaches) return c;
            return null;
        }

        /// <summary>The site has a training centre: courses are run on site, cheaper, and nobody misses a shift.</summary>
        public static bool OnSite(GameState s) => s.upgrades.Get(UpgradeId.trainingCentre) >= 1;

        /// <summary>What this course costs here.</summary>
        public static double Cost(GameState s, CourseDef c) => JsMath.Round(c.cost * (OnSite(s) ? Courses.centreFactor : 1));

        /// <summary>Why this person cannot be sent on a course now, or null.</summary>
        public static string Block(GameState s, StaffMember m, CourseDef c)
        {
            if (m == null) return "Nobody by that name works here.";
            if (c == null || System.Array.IndexOf(c.roles, m.role) < 0) return $"That course is not for a {ROLE_LABEL[m.role].ToLowerInvariant()}.";
            if (m.course != null) return $"{m.name} has already been on a course ({Find(m.course.Value)?.label ?? "one"}): one each.";
            if (c.teaches == m.trait) return $"{m.name} has that strength already.";
            if (m.agency == true) return "Agency temps are trained by their agency.";
            if (m.dismissed) return $"{m.name} is off the roster.";
            if ((m.injuredUntil ?? -1) > s.time || WarningSystem.Away(s, m)) return $"{m.name} is away: send them once they are back.";
            if (WarningSystem.OffBooked(s, m)) return $"{m.name} has a shift off booked: send them once they are back.";
            return null;
        }

        /// <summary>
        /// Send someone on a course (the caller checks the cash): paid as a fee; their strength is theirs from now on; away
        /// from a training centre they spend their next shift at the college.
        /// </summary>
        public static ServiceResult Send(SimContext ctx, string staffId, StaffTraitId teaches)
        {
            var s = ctx.s;
            var m = s.staff?[staffId ?? ""];
            var c = Find(teaches);
            string why = Block(s, m, c);
            if (why != null) return new ServiceResult { ok = false, message = why };
            double cost = Cost(s, c);
            Helpers.Spend(ctx, cost, $"Course: {c.label} for {m.name}", LedgerKind.fee);
            m.course = teaches;
            if (m.strain != null)
            {
                int v = m.strain.Value - Courses.strainEase;
                m.strain = v <= 0 ? (int?)null : v;
            }
            StaffSystem.OfficeChanged(s);
            string strength = TRAIT_BY_ID[teaches].text;
            string away = "";
            if (!OnSite(s))
            {
                double start = MoraleSystem.NextStart(s, m.shift);
                m.offFrom = start;
                m.offUntil = start + 8 * HOUR;
                m.off = StaffOff.course;
                away = $" They spend the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift from {MoraleSystem.When(s, start)} at the college: the crew runs a person short.";
            }
            string msg = $"{m.name} is booked on {c.label} ({Format.FmtMoney(cost)}): {strength}{away}";
            Helpers.Record(ctx, NotificationSeverity.success, $"{m.name}: {c.label}", msg, new EntityRef(EntityKind.staff, m.id), NotificationLink.staff);
            return new ServiceResult { ok = true, message = msg };
        }
    }
}
