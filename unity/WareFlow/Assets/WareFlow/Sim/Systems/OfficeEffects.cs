using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Office;

namespace WareFlow.Sim.Systems
{
    /// <summary>What the site office does for the business right now, as multipliers the other systems read.</summary>
    public sealed class OfficeFx
    {
        /// <summary>Share of each penalty, claim and detention invoice the accountants dispute (0..disputeCap).</summary>
        public double dispute;
        /// <summary>Share of the running costs they negotiate away (0..costCap).</summary>
        public double costCut;
        /// <summary>Multiplier on how often inventory mismatches turn up (1 without IT, down to mismatchFloor).</summary>
        public double mismatch = 1;
        /// <summary>Duration multiplier for the forklifts' scan and paperwork steps (1 without IT, below 1 quicker).</summary>
        public double scanPace = 1;
        /// <summary>Multiplier on the wait between contract offers (1 without account managers, down to offerFloor).</summary>
        public double offerPace = 1;
        /// <summary>Shipments an unhappy client allows after its warning, on top of the agreed grace.</summary>
        public double grace;
        /// <summary>Multiplier on the yard autopilot's reaction time (autopilotFactor with a manager).</summary>
        public double autopilot = 1;
        /// <summary>Multiplier on how fast the floor staff gain experience.</summary>
        public double learn = 1;
        /// <summary>Logistics coordinators: deliveries come with a shipping notice booked in ahead, and orders are planned before picking.</summary>
        public bool advised;
        /// <summary>Multiplier on a pre-advised delivery's check-in time at the gate (1 without logistics coordinators).</summary>
        public double checkIn = 1;
        /// <summary>Multiplier on the wait between re-slot moves that replenish the pick face (1 without logistics coordinators).</summary>
        public double replenish = 1;
        /// <summary>Share more each order earns for the tracking sent with it (0 without logistics coordinators).</summary>
        public double tracking;
        /// <summary>HR (round 7): multiplier on a sick call's weight among the warned incidents (1 without HR).</summary>
        public double sick = 1;
        /// <summary>HR: multiplier on each person's chance of resigning on the real books (1 without HR).</summary>
        public double quit = 1;
        /// <summary>HR: multiplier on the hours a post takes to fill (1 without HR).</summary>
        public double recruit = 1;
        /// <summary>HR: a shift with nothing wrong eases its Experts' strain from MORALE.poor rather than MORALE.good.</summary>
        public bool hr;
        /// <summary>Health and safety (round 7): multiplier on the time before someone can be in another near miss (1 without).</summary>
        public double nearMissCooldown = 1;
        /// <summary>Health and safety: multiplier on the chance a near miss ends in an accident (1 without).</summary>
        public double accident = 1;
        /// <summary>Health and safety: what the advisor adds to the site's safety score (0 without).</summary>
        public double safetyScore;
        /// <summary>People in each office role on the roster.</summary>
        public Dictionary<OfficeRole, int> staffed = Zeros<int>();
        /// <summary>Strength per role (people, weighted by skill and trait).</summary>
        public Dictionary<OfficeRole, double> strength = Zeros<double>();

        internal static Dictionary<OfficeRole, T> Zeros<T>()
        {
            var d = new Dictionary<OfficeRole, T>();
            foreach (var r in OFFICE_ROLES) d[r] = default;
            return d;
        }
    }

    /// <summary>
    /// What the site office does for the business right now (the original `systems/officeEffects.ts`), read from the
    /// payroll: every office role on the roster counts, scaled by skill level and trait. Pure: state in, numbers out,
    /// cached per tick because several systems ask every tick.
    /// </summary>
    public static class OfficeEffects
    {
        public static OfficeLedger EmptyOfficeLedger() => new OfficeLedger { disputedToday = 0, costSavedToday = 0, recordsFixedToday = 0, nextReconcileAt = 0, trackingToday = 0, advisedToday = 0 };

        /// <summary>Office staff on the roster (not let go), in one role or any.</summary>
        public static List<StaffMember> OfficeStaff(GameState s, OfficeRole? role = null)
        {
            var o = new List<StaffMember>();
            if (s.staff == null) return o;
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.dismissed || !StaffRoles.IsOffice(m.role)) continue;
                if (role == null || StaffRoles.AsOffice(m.role) == role) o.Add(m);
            }
            return o;
        }

        /// <summary>How far one person's office work goes: a rookie 1, a skilled person 1.3, an expert 1.6 (OFFICE.skill), an organiser a fifth more.</summary>
        public static double OfficeWeight(StaffMember m) =>
            OFFICE.skill[Staff.SkillLevel(m.xp) - 1] * (StaffSystem.EffectsOf(m).office ?? 1);

        /// <summary>The strength of one office role on the roster: its people, weighted.</summary>
        public static double OfficeStrength(GameState s, OfficeRole role)
        {
            double sum = 0;
            foreach (var m in OfficeStaff(s, role)) sum += OfficeWeight(m);
            return sum;
        }

        static readonly OfficeFx NONE = new OfficeFx();

        sealed class Cached
        {
            public long tick;
            public OfficeFx fx;
        }

        static readonly ConditionalWeakTable<GameState, Cached> cache = new ConditionalWeakTable<GameState, Cached>();

        /// <summary>Cached for the tick: experience moves it a little every tick, the roster (hires, people let go) at once, see OfficeChanged.</summary>
        public static OfficeFx Of(GameState s)
        {
            if (cache.TryGetValue(s, out var hit) && hit.tick == s.tick) return hit.fx;
            var fx = Compute(s);
            cache.Remove(s);
            cache.Add(s, new Cached { tick = s.tick, fx = fx });
            return fx;
        }

        /// <summary>The payroll changed (someone hired, let go, brought back, struck off or trained): the next read computes afresh.</summary>
        public static void OfficeChanged(GameState s) => cache.Remove(s);

        static OfficeFx Compute(GameState s)
        {
            if (s.staff == null) return NONE;
            var staffed = OfficeFx.Zeros<int>();
            var strength = OfficeFx.Zeros<double>();
            foreach (var m in OfficeStaff(s))
            {
                var role = StaffRoles.AsOffice(m.role);
                staffed[role]++;
                strength[role] += OfficeWeight(m);
            }
            bool any = false;
            foreach (var r in OFFICE_ROLES) if (staffed[r] > 0) any = true;
            if (!any) return NONE;
            double a = strength[OfficeRole.accountant];
            double it = strength[OfficeRole.it];
            double sales = strength[OfficeRole.sales];
            double manager = strength[OfficeRole.manager];
            double logistics = strength[OfficeRole.logistics];
            double hr = strength[OfficeRole.hr];
            double safety = strength[OfficeRole.safety];
            return new OfficeFx
            {
                dispute = Math.Min(OFFICE.disputeCap, OFFICE.disputeShare * a),
                costCut = Math.Min(OFFICE.costCap, OFFICE.costShare * a),
                mismatch = Math.Max(OFFICE.mismatchFloor, 1 - OFFICE.mismatchCut * it),
                scanPace = 1 / (1 + OFFICE.scanPace * it),
                offerPace = Math.Max(OFFICE.offerFloor, 1 - OFFICE.offerCut * sales),
                grace = MathUtil.Round(OFFICE.gracePer * sales),
                autopilot = manager > 0 ? OFFICE.autopilotFactor : 1,
                learn = 1 + OFFICE.learnBonus * manager,
                advised = logistics > 0,
                checkIn = Math.Max(OFFICE.checkInFloor, 1 - OFFICE.checkInCut * logistics),
                replenish = 1 / (1 + logistics),
                tracking = Math.Min(OFFICE.trackingCap, OFFICE.trackingShare * logistics),
                // (each 1 exactly, so the numbers they multiply stay the same, without the role)
                sick = hr > 0 ? Math.Max(OFFICE.hrSickFloor, 1 - OFFICE.hrSickCut * hr) : 1,
                quit = hr > 0 ? Math.Max(OFFICE.hrQuitFloor, 1 - OFFICE.hrQuitCut * hr) : 1,
                recruit = hr > 0 ? Math.Max(OFFICE.hrRecruitFloor, 1 - OFFICE.hrRecruitCut * hr) : 1,
                hr = hr > 0,
                nearMissCooldown = safety > 0 ? 1 + OFFICE.safetyCooldown * safety : 1,
                accident = safety > 0 ? Math.Max(OFFICE.safetyAccidentFloor, 1 - OFFICE.safetyAccidentCut * safety) : 1,
                safetyScore = safety > 0 ? Math.Min(OFFICE.safetyScoreCap, OFFICE.safetyScore * safety) : 0,
                staffed = staffed,
                strength = strength,
            };
        }

        /// <summary>Is anyone in the office at all?</summary>
        public static bool OfficeStaffed(GameState s)
        {
            var fx = Of(s);
            foreach (var r in OFFICE_ROLES) if (fx.staffed[r] > 0) return true;
            return false;
        }
    }
}
