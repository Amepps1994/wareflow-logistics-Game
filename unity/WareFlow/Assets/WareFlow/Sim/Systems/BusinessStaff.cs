using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Business;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The real business's people (Config/Business TURNOVER and RECRUIT). People resign, as they do in every warehouse:
    /// each midnight everyone on the payroll has a small chance to hand in their notice (higher on low pay, poor welfare,
    /// nights and for rookies), and they leave at the end of their next shift. A post the roster needs and the site has
    /// nobody for is recruited for: a fee, then a new hire some hours later, with an agency temp covering a floor post
    /// meanwhile (unless the player turns agency cover off, when the shift runs short). An office desk waits for its hire.
    /// The roster's sync (StaffSystem.SyncRoster) calls Recruit in a real career; every roll is a hash.
    /// </summary>
    public static class BusinessStaff
    {
        const double HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

        /// <summary>Office staff resign less often than the floor (desk jobs turn over at about half the rate).</summary>
        const double OFFICE_TURNOVER = 0.5;

        /// <summary>At most this many people resign at one site in a day.</summary>
        const int MAX_A_DAY = 2;

        /// <summary>People on the payroll for good who may resign: not agency temps, not let go, not already leaving.</summary>
        public static bool MayResign(StaffMember m) => !m.dismissed && m.agency != true && m.leavesAt == null && m.noticeUntil == null;

        /// <summary>This person's chance of resigning on a given day (Config/Business TURNOVER).</summary>
        public static double QuitChance(GameState s, StaffMember m)
        {
            double h = 1 - JsMath.Pow(1 - TURNOVER.perYear, 1 / YEAR_DAYS);
            var pay = Pay.Of(s).id;
            if (pay == PayLevel.below) h *= TURNOVER.payBelow;
            else if (pay == PayLevel.above) h *= TURNOVER.payAbove;
            double welfare = StaffSystem.SiteWelfare(s).score;
            if (welfare < Morale.MORALE.poor) h *= TURNOVER.welfarePoor;
            else if (welfare >= Morale.MORALE.good) h *= TURNOVER.welfareGood;
            if (m.shift == ShiftId.night && StaffRoles.IsFloor(m.role)) h *= TURNOVER.night;
            h *= TURNOVER.skill[SkillLevel(m.xp) - 1];
            if (Office.IsOfficeRole(m.role)) h *= OFFICE_TURNOVER;
            // (fewer with an HR advisor in the office: round 7)
            h *= OfficeEffects.Of(s).quit;
            return Math.Min(TURNOVER.maxPerDay, h);
        }

        /// <summary>A day closed at the site: each person may resign (a hashed roll), at most MAX_A_DAY of them.</summary>
        public static void Resignations(SimContext ctx, int closingDay)
        {
            var s = ctx.s;
            var b = s.progress.business;
            if (b == null || s.staff == null || s.tutorial.active || closingDay < TURNOVER.firstDay) return;
            List<StaffMember> quit = null;
            foreach (var m in StaffSystem.Members(s))
            {
                if (!MayResign(m)) continue;
                if (Roll(b.seed, $"quit:{s.siteId}:{m.id}:{closingDay}") >= QuitChance(s, m)) continue;
                (quit ??= new List<StaffMember>()).Add(m);
                if (quit.Count >= MAX_A_DAY) break;
            }
            if (quit == null) return;
            var names = new List<string>();
            foreach (var m in quit)
            {
                m.leavesAt = MoraleSystem.LeaveAt(s, m);
                names.Add($"{m.name} ({ROLE_LABEL[m.role].ToLowerInvariant()}, {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift, leaves {MoraleSystem.When(s, m.leavesAt.Value)})");
            }
            bool cover = b.noAgencyCover != true;
            Helpers.Notify(
                ctx,
                NotificationSeverity.info,
                quit.Count == 1 ? $"{quit[0].name} has resigned" : $"{quit.Count} people have resigned",
                $"{string.Join("; ", names)}. Warehouses lose about two people in five a year; pay and welfare move it. The roster recruits {(quit.Count == 1 ? "a replacement" : "replacements")} (about {Js.S(RECRUIT.floorHours)} h and {Format.FmtMoney(RECRUIT.floorFee)} a floor post){(cover ? ", with agency temps covering meanwhile" : "; with agency cover off, the shift runs short meanwhile")}.",
                quit.Count == 1 ? new EntityRef(EntityKind.staff, quit[0].id) : null,
                true,
                NotificationLink.staff);
        }

        /// <summary>Resigned people whose notice has run go once they are home: struck off, and the roster recruits.</summary>
        public static void Leavers(SimContext ctx)
        {
            var s = ctx.s;
            if (s.staff == null) return;
            List<StaffMember> gone = null;
            foreach (var m in StaffSystem.Members(s))
                if (m.leavesAt != null && s.time >= m.leavesAt.Value && m.status == StaffStatus.offsite) (gone ??= new List<StaffMember>()).Add(m);
            if (gone == null) return;
            foreach (var m in gone)
            {
                s.staff.Remove(m.id);
                StaffSystem.PayrollChanged(s);
                Helpers.Record(ctx, NotificationSeverity.info, $"{m.name} has left", $"Their last {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift as a {ROLE_LABEL[m.role].ToLowerInvariant()} is over.", null, NotificationLink.staff);
            }
            StaffSystem.SyncRoster(s);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Recruitment (the roster's sync, in a real career)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Game hours to fill a post in this role at this site: an operations manager runs recruitment quicker.</summary>
        public static double LeadHours(GameState s, StaffRole role)
        {
            double h = Office.IsOfficeRole(role) ? RECRUIT.officeHours : RECRUIT.floorHours;
            if (OfficeEffects.Of(s).staffed.Get(OfficeRole.manager) > 0) h *= 1 - RECRUIT.managerCut;
            // (an HR advisor runs it quicker still: round 7)
            h *= OfficeEffects.Of(s).recruit;
            return h;
        }

        public static double Fee(StaffRole role) => Office.IsOfficeRole(role) ? RECRUIT.officeFee : RECRUIT.floorFee;

        /// <summary>The site's open vacancies in one shift and role, soonest first.</summary>
        public static List<Vacancy> Open(GameState s, ShiftId shift, StaffRole role)
        {
            var o = new List<Vacancy>();
            if (s.staffing?.vacancies == null) return o;
            foreach (var v in s.staffing.vacancies) if (v.shift == shift && v.role == role) o.Add(v);
            o.StableSort((a, b) => a.readyAt - b.readyAt);
            return o;
        }

        /// <summary>
        /// One shift and role of the roster's sync in a real career: people let go are brought back first (as ever), a
        /// vacancy whose hire is ready brings in a new permanent member, vacancies are opened (each with its fee) or closed so
        /// they match the permanent posts still unfilled, and agency temps make up the rest: the roster's own agency places
        /// (the peak's crews, a sick call's cover) and, for a floor post, one for each vacancy unless agency cover is off.
        /// Anyone over the roster is let go by the caller, agency temps first.
        /// </summary>
        public static void Recruit(GameState s, ShiftId shift, StaffRole role, int want, int own, List<StaffMember> list)
        {
            // people let go a day ago or less come back first, the most experienced first: the site's own to its own posts
            var back = StaffSystem.Members(s).Filter(m => m.shift == shift && m.role == role && m.dismissed && m.leavesAt == null);
            back.StableSort((a, b) => b.xp - a.xp);
            int perm = list.Count(m => m.agency != true && m.leavesAt == null);
            foreach (var m in back)
            {
                if (m.agency == true || perm >= own || list.Count >= want) continue;
                m.dismissed = false;
                m.dismissedAt = -1;
                list.Add(m);
                perm++;
            }
            int gap = Math.Max(0, own - perm);
            var open = Open(s, shift, role);
            // hires ready to start
            foreach (var v in open)
            {
                if (gap <= 0 || v.readyAt > s.time) continue;
                var m = StaffSystem.Hire(s, role, shift);
                list.Add(m);
                s.staffing.vacancies.Remove(v);
                gap--;
                // the recruitment fee is paid when the hire starts (a post given up while recruiting costs nothing)
                BusinessSystem.Charge(s, Fee(role), BizLine.recruitment, $"Recruitment: {m.name}, {ROLE_LABEL[role].ToLowerInvariant()} ({SHIFT_BY_ID[shift].label.ToLowerInvariant()} shift)");
            }
            open = Open(s, shift, role);
            // posts no longer wanted: their recruitment stops
            for (int i = open.Count - 1; i >= gap && i >= 0; i--) s.staffing.vacancies.Remove(open[i]);
            // posts still to fill: recruited for
            for (int i = open.Count; i < gap; i++) (s.staffing.vacancies ??= new List<Vacancy>()).Add(new Vacancy { shift = shift, role = role, readyAt = s.time + LeadHours(s, role) * HOUR });
            if (s.staffing.vacancies != null && s.staffing.vacancies.Count == 0) s.staffing.vacancies = null;
            // agency temps: the roster's agency places, and cover for the floor posts being recruited for
            bool cover = s.progress.business.noAgencyCover != true && StaffRoles.IsFloor(role);
            int agencyWanted = Math.Max(0, want - own) + (cover ? gap : 0);
            int agencyHave = list.Count(m => m.agency == true);
            // temps let go lately come back before new ones are sent
            foreach (var m in back)
            {
                if (m.agency != true || !m.dismissed || agencyHave >= agencyWanted || list.Count >= want) continue;
                m.dismissed = false;
                m.dismissedAt = -1;
                list.Add(m);
                agencyHave++;
            }
            for (int k = agencyHave; k < agencyWanted && list.Count < want; k++)
            {
                var m = StaffSystem.Hire(s, role, shift);
                m.agency = true;
                list.Add(m);
            }
        }

        /// <summary>Every vacancy at the site, soonest first (for the Staff tab).</summary>
        public static List<Vacancy> AllOpen(GameState s)
        {
            var o = new List<Vacancy>(s.staffing?.vacancies ?? new List<Vacancy>());
            o.StableSort((a, b) => a.readyAt - b.readyAt);
            return o;
        }
    }
}
