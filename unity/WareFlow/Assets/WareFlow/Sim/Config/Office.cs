using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WareFlow.Sim.Config
{
    public sealed class OfficeRoleDef
    {
        public OfficeRole id;
        public string label;
        public string plural;
        /// <summary>Most of them the office takes.</summary>
        public int max;
        /// <summary>What they do for the business, in a sentence.</summary>
        public string does;
    }

    public sealed class OfficeLevelDef
    {
        public int level;
        public string name;
        public int desks;
        public double cost;
        /// <summary>The building size the site needs to rent this much of the office block.</summary>
        public int requiresSize;
        public string blurb;
    }

    /// <summary>
    /// The site office (the original `config/office.ts`): the office block beside the staff car park, rented and fitted
    /// out in stages with desks for the office roles. Office staff work the day shift at a desk in the building, and
    /// each does something for the whole business that the floor cannot. Units: dollars, game minutes.
    /// </summary>
    public static class Office
    {
        public static readonly OfficeRole[] OFFICE_ROLES = { OfficeRole.manager, OfficeRole.logistics, OfficeRole.accountant, OfficeRole.it, OfficeRole.sales, OfficeRole.hr, OfficeRole.safety };

        public static bool IsOfficeRole(StaffRole role) => StaffRoles.IsOffice(role);

        /// <summary>The office level whose people office takes the HR and safety advisors (round 7: both floors).</summary>
        public const int PEOPLE_OFFICE_LEVEL = 3;

        /// <summary>A role that works from the people office (round 7), hired once both floors are rented.</summary>
        public static bool InPeopleOffice(OfficeRole role) => role == OfficeRole.hr || role == OfficeRole.safety;

        public static readonly Dictionary<OfficeRole, OfficeRoleDef> OFFICE_ROLE_DEFS = new Dictionary<OfficeRole, OfficeRoleDef>
        {
            [OfficeRole.manager] = new OfficeRoleDef
            {
                id = OfficeRole.manager, label = "Operations manager", plural = "Operations managers", max = 1,
                does = "Runs the shifts: the yard autopilot sends trucks to a free dock sooner, and the floor staff learn faster.",
            },
            [OfficeRole.logistics] = new OfficeRoleDef
            {
                id = OfficeRole.logistics, label = "Logistics coordinator", plural = "Logistics coordinators", max = 2,
                does = "Runs the paperwork of goods in and out: deliveries are booked in from the suppliers’ shipping notices and go straight from the gate to a free door, orders are processed and planned before picking, and every order leaves with tracking the customer pays a little more for.",
            },
            [OfficeRole.accountant] = new OfficeRoleDef
            {
                id = OfficeRole.accountant, label = "Accountant", plural = "Accountants", max = 2,
                does = "Disputes penalties, claims and detention invoices and negotiates the running costs down.",
            },
            [OfficeRole.it] = new OfficeRoleDef
            {
                id = OfficeRole.it, label = "IT technician", plural = "IT technicians", max = 2,
                does = "Keeps the warehouse system honest: stock records are put right from the system, mismatches are rarer and the scanners are quicker.",
            },
            [OfficeRole.sales] = new OfficeRoleDef
            {
                id = OfficeRole.sales, label = "Account manager", plural = "Account managers", max = 2,
                does = "Looks after the clients: contract offers come in sooner, and an unhappy client gives the site longer to put things right.",
            },
            [OfficeRole.hr] = new OfficeRoleDef
            {
                id = OfficeRole.hr, label = "HR advisor", plural = "HR advisors", max = 1,
                does = "Looks after the people: return-to-work talks make sick calls rarer, fewer people resign, posts are filled sooner, and a crew with nothing else wrong eases its Experts' strain.",
            },
            [OfficeRole.safety] = new OfficeRoleDef
            {
                id = OfficeRole.safety, label = "Health and safety advisor", plural = "Health and safety advisors", max = 1,
                does = "Keeps the risk assessments and walks the walkways: forklift near misses are rarer, fewer of them end in an accident, and the site's safety score is higher.",
            },
        };

        /// <summary>The office block is rented a floor at a time; what each level gives (the blurb completes "N desks, …").</summary>
        public static readonly List<OfficeLevelDef> OFFICE_LEVELS = new List<OfficeLevelDef>
        {
            new OfficeLevelDef { level = 1, name = "Site office", desks = 2, cost = 8000, requiresSize = 1, blurb = "a corner of the ground floor of the office block by the car park" },
            new OfficeLevelDef { level = 2, name = "Ground floor", desks = 4, cost = 14000, requiresSize = 2, blurb = "the whole ground floor" },
            new OfficeLevelDef { level = 3, name = "Both floors", desks = 9, cost = 22000, requiresSize = 3, blurb = "the first floor too, with room for every office role and a people office for HR and safety" },
        };

        static readonly Regex ItTech = new Regex(@"\bit technician");

        /// <summary>A role's label in running text ("an accountant", "IT technicians"): lower case, but an acronym stays as it is.</summary>
        public static string RoleWords(string label) => HrAdvisor.Replace(ItTech.Replace(label.ToLowerInvariant(), "IT technician", 1), "HR advisor", 1);

        static readonly Regex HrAdvisor = new Regex(@"\bhr advisor");

        /// <summary>Desks at an office level (0 before the office is rented).</summary>
        public static int OfficeDesks(double level)
        {
            int i = Math.Min(OFFICE_LEVELS.Count, Math.Max(0, (int)MathUtil.Round(level))) - 1;
            return i >= 0 && i < OFFICE_LEVELS.Count ? OFFICE_LEVELS[i].desks : 0;
        }

        /// <summary>
        /// How far each role's work goes, per unit of strength (a rookie counts 1, an expert 1.14, an organiser a
        /// fifth more). Shares are capped so two experts never make the business immune.
        /// </summary>
        public static class OFFICE
        {
            /// <summary>How far one person's office work goes at each skill level (rookie, skilled, expert), before their trait.</summary>
            public static readonly double[] skill = { 1, 1.3, 1.6 };
            /// <summary>Logistics coordinators, per unit of strength: a pre-advised delivery's check-in at the gate is this much quicker (down to the floor), and every order delivered earns this share more for its tracking (up to the cap).</summary>
            public const double checkInCut = 0.3;
            public const double checkInFloor = 0.45;
            public const double trackingShare = 0.03;
            public const double trackingCap = 0.08;
            /// <summary>Penalties, claims and detention an accountant disputes: this share of each one per unit of strength, up to the cap.</summary>
            public const double disputeShare = 0.22;
            public const double disputeCap = 0.45;
            /// <summary>Running costs (facility, equipment, energy) they negotiate down.</summary>
            public const double costShare = 0.08;
            public const double costCap = 0.18;
            /// <summary>IT: inventory mismatches this much rarer per unit (down to the floor), scan and paperwork steps this much quicker, a record reconciled this often.</summary>
            public const double mismatchCut = 0.45;
            public const double mismatchFloor = 0.2;
            public const double scanPace = 0.25;
            public const double reconcileMinutes = 10;
            /// <summary>Account managers: offers come this much sooner per unit (down to the floor); an unhappy client allows this many more shipments per unit.</summary>
            public const double offerCut = 0.25;
            public const double offerFloor = 0.5;
            public const double gracePer = 2;
            /// <summary>The operations manager: the yard autopilot reacts in this share of its time, and floor staff learn this much faster per unit.</summary>
            public const double autopilotFactor = 0.4;
            public const double learnBonus = 0.25;
            /// <summary>
            /// The HR advisor (round 7), per unit of strength: sick calls this much rarer among the warned incidents (down to
            /// the floor; absence management and return-to-work talks), resignations this much rarer on the real books (down
            /// to their floor), a post recruited for this much sooner. With HR in, a shift with nothing wrong eases its
            /// Experts a step at welfare from MORALE.poor (without, only from MORALE.good).
            /// </summary>
            public const double hrSickCut = 0.3;
            public const double hrSickFloor = 0.55;
            public const double hrQuitCut = 0.25;
            public const double hrQuitFloor = 0.65;
            public const double hrRecruitCut = 0.25;
            public const double hrRecruitFloor = 0.6;
            /// <summary>
            /// The health and safety advisor (round 7), per unit of strength: the time before someone can be in another near
            /// miss grows by this share (people keep to the walkways), the chance a near miss ends in an accident falls by
            /// this share (down to the floor), and the safety score gains this much (up to the cap).
            /// </summary>
            public const double safetyCooldown = 0.5;
            public const double safetyAccidentCut = 0.3;
            public const double safetyAccidentFloor = 0.55;
            public const double safetyScore = 6;
            public const double safetyScoreCap = 9;
        }
    }
}
