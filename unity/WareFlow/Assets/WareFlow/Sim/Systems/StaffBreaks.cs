using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Operations;
using static WareFlow.Sim.Config.Staff;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Rest breaks and the small hours (Config.Operations BREAKS and SMALL_HOURS; the realistic operations pass). Every
    /// member of the floor crews takes one break a shift, BREAKS.minutes long, in the break area. The supervisor staggers
    /// them: no more than a share of a role's crew on duty is away at once (at least one), and a break starts in a quiet
    /// moment from BREAKS.windowStart hours into the shift, or as soon as the person is free from BREAKS.firmFrom. An
    /// operator parks the forklift (or leaves it on its charger, where the charge carries on) and climbs off; a spare
    /// operator of the shift may take it over meanwhile, and they take a free forklift when they come back. A dock checker
    /// takes theirs while no truck needs them, a gate clerk while the gate is quiet (the booth goes to the kiosk, or the
    /// other clerk, meanwhile), a sorter between pallets. The office takes its own lunch at its desks and is left out.
    /// </summary>
    public static partial class StaffSystem
    {
        const double BREAK_MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>On their rest break right now.</summary>
        public static bool OnBreak(GameState s, StaffMember m) => m.restUntil != null && m.restUntil.Value > s.time;

        /// <summary>Have they had their break in the shift under way?</summary>
        public static bool BreakTaken(GameState s, StaffMember m) => m.restedAt != null && m.restedAt.Value >= ShiftStartedAt(s.time);

        /// <summary>Game hours since the shift under way started.</summary>
        static double HoursIntoShift(GameState s) => Format.GameMinutes(s.time - ShiftStartedAt(s.time)) / 60;

        /// <summary>How many of a role's crew on duty may be on a break at once.</summary>
        public static int BreakAllowance(int onDuty) => Math.Max(1, (int)Math.Floor(onDuty * BREAKS.staggerShare));

        /// <summary>Is the floor quiet enough for an operator to go now: no job left waiting for a forklift that another free one could not take?</summary>
        static bool FloorQuiet(GameState s, Forklift mine)
        {
            int pending = 0;
            foreach (var k in s.tasks.ValuesInPlace) if (k.status == TaskStatus.pending && !k.manual && string.IsNullOrEmpty(k.forkliftId)) pending++;
            int free = 0;
            foreach (var f in s.forklifts.ValuesInPlace) if (f != mine && TaskSystem.ForkliftAvailable(s, f)) free++;
            return pending <= free;
        }

        /// <summary>Is the gate quiet: no truck at the barrier or waiting to check in?</summary>
        static bool GateQuiet(GameState s)
        {
            if (!string.IsNullOrEmpty(s.gate.entryTruck)) return false;
            foreach (var t in s.trucks.ValuesInPlace) if (t.status == TruckStatus.waitingAtGate) return false;
            return true;
        }

        /// <summary>Is the sorting area quiet: no more deliveries waiting in the sort lanes than sorters to scan them?</summary>
        static bool SortQuiet(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            int waiting = 0;
            foreach (var p in s.pallets.ValuesInPlace)
                if (p.sorted != true && p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.sort) waiting++;
            return waiting <= Math.Max(1, SortersOnDuty(s) - 1);
        }

        /// <summary>Free to go on a break right now (not in the middle of something), and, before BREAKS.firmFrom, at a quiet moment.</summary>
        static bool ReadyForBreak(SimContext ctx, StaffMember m, bool firm)
        {
            var s = ctx.s;
            switch (m.role)
            {
                case StaffRole.@operator:
                {
                    if (m.status != StaffStatus.working || !(m.post is PostForklift pf)) return false;
                    var f = s.forklifts[pf.id];
                    if (f == null || f.driverId != m.id || !FreeForHandover(f) || f.manual || f.brokenUntil > s.time || PreUseCheck.Checking(s, f)) return false;
                    // parked in a bay or plugged in, out of everyone's way
                    if (string.IsNullOrEmpty(f.parkedAt) && string.IsNullOrEmpty(f.chargerId)) return false;
                    if (f.locks.Count > 0 || !string.IsNullOrEmpty(f.waitingFor)) return false;
                    return firm || FloorQuiet(s, f);
                }
                case StaffRole.checker:
                    // in the break area already, with no truck needing them
                    return (m.status == StaffStatus.idle || m.status == StaffStatus.walking) && (m.post == null || m.post is PostBreak);
                case StaffRole.clerk:
                    if (!(m.post is PostGate) || m.status != StaffStatus.working) return false;
                    return firm || GateQuiet(s);
                case StaffRole.sorter:
                    if (!(m.post is PostSort || m.post is PostRepack) || m.status != StaffStatus.working) return false;
                    if (!string.IsNullOrEmpty(m.sorting) || !string.IsNullOrEmpty(m.pushing) || (m.gathered?.Count ?? 0) > 0 || (m.train?.Count ?? 0) > 0) return false;
                    return firm || SortQuiet(ctx);
            }
            return false;
        }

        /// <summary>Start someone's break: an operator climbs off their forklift first; anyone else walks to the break area.</summary>
        static void StartBreak(SimContext ctx, StaffMember m)
        {
            var s = ctx.s;
            m.restedAt = s.time;
            m.restUntil = s.time + BREAKS.minutes * BREAK_MIN;
            s.metrics.breaksToday = (s.metrics.breaksToday ?? 0) + 1;
            if (m.post is PostForklift pf)
            {
                var f = s.forklifts[pf.id];
                if (f != null && f.driverId == m.id)
                {
                    // the alighting beat sends them to the break area, not home (Step); the forklift waits for them
                    Alight(s, m, f);
                    f.breakOf = m.id;
                    return;
                }
            }
            if (!(m.post is PostBreak)) GoTo(s, ctx.L, m, new PostBreak(BreakSlot(s, m)));
        }

        /// <summary>
        /// Every quarter of a sim second (with the posts): breaks that are over, and the ones that start. Their crew's
        /// breaks stagger by role, in the order of their staff numbers.
        /// </summary>
        static void RestBreaks(SimContext ctx, ShiftId cur)
        {
            var s = ctx.s;
            foreach (var m in Members(s))
            {
                if (m.restUntil == null || m.restUntil.Value > s.time) continue;
                m.restUntil = null;
                // a clerk back from a break waits for the next gate post, as one arriving does
                if (m.role == StaffRole.clerk && m.post is PostBreak) m.post = null;
            }
            double into = HoursIntoShift(s);
            // (the guided first shift keeps its crew at their posts for the player)
            if (into < BREAKS.windowStart || into >= BREAKS.lastStart || s.tutorial.active) return;
            bool firm = into >= BREAKS.firmFrom;
            foreach (var role in BREAK_ROLES)
            {
                var crew = new List<StaffMember>();
                int away = 0;
                foreach (var m in Members(s))
                {
                    // (one climbing off a forklift for their break counts: they are on it)
                    if (m.role != role || m.shift != cur || m.dismissed || !(Present(m.status) || m.status == StaffStatus.alighting)) continue;
                    crew.Add(m);
                    if (OnBreak(s, m)) away++;
                }
                int allowed = BreakAllowance(crew.Count);
                foreach (var m in crew)
                {
                    if (away >= allowed) break;
                    if (BreakTaken(s, m) || OnBreak(s, m) || !ReadyForBreak(ctx, m, firm)) continue;
                    StartBreak(ctx, m);
                    away++;
                }
            }
        }

        static readonly StaffRole[] BREAK_ROLES = { StaffRole.@operator, StaffRole.checker, StaffRole.clerk, StaffRole.sorter };

        /// <summary>The operator on a rest break who parked this forklift, while they are on it (null otherwise).</summary>
        public static StaffMember OnBreakFrom(GameState s, Forklift f)
        {
            if (string.IsNullOrEmpty(f.breakOf) || !string.IsNullOrEmpty(f.driverId)) return null;
            var m = s.staff?[f.breakOf];
            return m != null && OnBreak(s, m) ? m : null;
        }

        /// <summary>
        /// The small hours (SMALL_HOURS): floor staff work a little slower in the circadian trough, a night owl as well as
        /// ever. 1 at any other hour, and for the office.
        /// </summary>
        /// <summary>
        /// What the hour and the shift's lead do to someone's own work: the small hours (SmallHours) and, while their shift's
        /// lead is on site, LEADS.pace (round 7, LeadSystem), and a briefed shift's BRIEFING.pace (round 8, BriefingSystem).
        /// Exactly the small hours at a site with no lead.
        /// </summary>
        public static double ShiftPace(GameState s, StaffMember m) => SmallHours(s, m) * LeadSystem.Pace(s, m) * BriefingSystem.Pace(s, m);

        public static double SmallHours(GameState s, StaffMember m)
        {
            if (m == null || !StaffRoles.IsFloor(m.role)) return 1;
            double h = Format.HourOf(s.time);
            if (h < SMALL_HOURS.from || h >= SMALL_HOURS.to) return 1;
            return m.trait == StaffTraitId.nightOwl || m.course == StaffTraitId.nightOwl ? 1 : SMALL_HOURS.pace;
        }
    }
}
