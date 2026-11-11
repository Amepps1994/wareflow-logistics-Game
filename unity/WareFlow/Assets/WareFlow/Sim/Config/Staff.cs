using System;
using System.Collections.Generic;
using WareFlow.Sim.Data;

namespace WareFlow.Sim.Config
{
    public sealed class ShiftDef
    {
        public ShiftId id;
        public string label;
        /// <summary>Hour of day the shift starts and ends.</summary>
        public double start;
        public double end;
        /// <summary>Pay multiplier.</summary>
        public double premium;
    }

    public sealed class TraitDef
    {
        public StaffTraitId id;
        public string label;
        /// <summary>What it does, in plain words.</summary>
        public string text;
        /// <summary>Roles it turns up in, and how often against the others there (role strengths are twice as common).</summary>
        public StaffRole[] roles;
        public int weight;
        /// <summary>Only in this shift's crews.</summary>
        public ShiftId? shift;
        /// <summary>Multipliers on their own work, 1 = no effect (speeds: above 1 is faster). Null: no effect.</summary>
        public double? drive;
        public double? handling;
        /// <summary>Battery drain of the forklift they drive (below 1 lasts longer).</summary>
        public double? drain;
        /// <summary>Pallets at the door they check.</summary>
        public double? door;
        /// <summary>Check-in and check-out at the gate.</summary>
        public double? gate;
        /// <summary>Scanning and labelling pallets in the sorting area.</summary>
        public double? sort;
        public double? walk;
        /// <summary>Everything they do on the job.</summary>
        public double? pace;
        /// <summary>Experience gained.</summary>
        public double? learn;
        /// <summary>Hours of experience they join with.</summary>
        public double? startXp;
        /// <summary>Office staff: how much further their work goes (officeSystem.officeStrength).</summary>
        public double? office;
    }

    /// <summary>
    /// Staff and shift tuning (the original `config/staff.ts`): shift hours and pay premiums, wages per role, walking
    /// speed, boarding and paperwork times, what gate clerks do to check-in times, and skills: experience levels,
    /// training and traits. Units as in Balance: metres, sim seconds, dollars per game hour.
    /// </summary>
    public static class Staff
    {
        public static readonly List<ShiftDef> SHIFTS = new List<ShiftDef>
        {
            new ShiftDef { id = ShiftId.day, label = "Day", start = 6, end = 14, premium = 1 },
            new ShiftDef { id = ShiftId.evening, label = "Evening", start = 14, end = 22, premium = 1.1 },
            new ShiftDef { id = ShiftId.night, label = "Night", start = 22, end = 6, premium = 1.3 },
        };

        public static readonly Dictionary<ShiftId, ShiftDef> SHIFT_BY_ID = new Dictionary<ShiftId, ShiftDef>
        {
            [ShiftId.day] = SHIFTS[0], [ShiftId.evening] = SHIFTS[1], [ShiftId.night] = SHIFTS[2],
        };

        public static readonly ShiftId[] SHIFT_IDS = { ShiftId.day, ShiftId.evening, ShiftId.night };

        /// <summary>The roles rostered per shift on the floor (sorters only once the site has a sorting area).</summary>
        public static readonly FloorRole[] FLOOR_ROLES = { FloorRole.@operator, FloorRole.checker, FloorRole.clerk, FloorRole.sorter };

        /// <summary>Every role on the payroll: the floor, then the office (day shift only, see config/office).</summary>
        public static readonly StaffRole[] ROLES =
        {
            StaffRole.@operator, StaffRole.checker, StaffRole.clerk, StaffRole.sorter,
            StaffRole.manager, StaffRole.logistics, StaffRole.accountant, StaffRole.it, StaffRole.sales, StaffRole.hr, StaffRole.safety,
        };

        public static class STAFF
        {
            /// <summary>Wages per game hour on site, before the shift premium.</summary>
            public static readonly Dictionary<StaffRole, double> wagePerHour = new Dictionary<StaffRole, double>
            {
                [StaffRole.@operator] = 26, [StaffRole.checker] = 18, [StaffRole.clerk] = 18, [StaffRole.sorter] = 20,
                [StaffRole.manager] = 34, [StaffRole.logistics] = 32, [StaffRole.accountant] = 30, [StaffRole.it] = 32, [StaffRole.sales] = 31,
                [StaffRole.hr] = 30, [StaffRole.safety] = 31,
            };
            /// <summary>Walking speed (m per sim second); forklifts drive at about three times this.</summary>
            public const double walkSpeed = 1.5;
            /// <summary>Turning speed on foot (rad per sim second).</summary>
            public const double turnRate = 9;
            /// <summary>The next crew leaves the car park this many game minutes before their shift starts.</summary>
            public const double callLeadMinutes = 12;
            /// <summary>Sim seconds to climb onto or off a forklift.</summary>
            public const double boardSeconds = 1.6;
            /// <summary>Extra sim seconds per pallet at a truck door with no dock checker (50 game seconds).</summary>
            public const double paperworkSeconds = 5;
            /// <summary>Check-in and check-out time multipliers: no clerk (self-service kiosk), one clerk, two or more.</summary>
            public const double gateNoClerk = 2.5;
            public const double gateOneClerk = 1;
            public const double gateTwoClerks = 0.6;
            /// <summary>Walkers stop when a moving forklift is this close ahead (m).</summary>
            public const double yieldDistance = 2.5;
            /// <summary>After waiting this long for traffic a walker steps round it (sim seconds).</summary>
            public const double giveWayAfter = 8;
            /// <summary>Most dock checkers, gate clerks and sorters per shift.</summary>
            public const int maxCheckers = 5;
            public const int maxClerks = 2;
            public const int maxSorters = 5;
            /// <summary>Sim seconds a sorter takes to scan, check and label one pallet in the sorting area (40 game seconds, at a rookie's pace).</summary>
            public const double sortSeconds = 4;
            /// <summary>Cages a hub's sorter pushes to the holding rows in one trip, as a porter pulls a train of them.</summary>
            public const int cageTrain = 3;
            /// <summary>Sim seconds a sorter takes to repack a damaged cage at the hub's repack bench (70 game seconds, at a rookie's pace).</summary>
            public const double repackSeconds = 7;
            /// <summary>An idle dock checker waits by the door this long before heading to the break area (sim seconds).</summary>
            public const double idleReturnSeconds = 60;
            /// <summary>Someone whose shift is over waits at most this long for relief (sim seconds, 20 game minutes).</summary>
            public const double reliefGrace = 20 * Balance.SIM_SECONDS_PER_GAME_MINUTE;
            /// <summary>A driver going home without relief leaves a forklift that cannot find a parking spot after this long.</summary>
            public const double parkTimeout = 10;
            /// <summary>Someone taken off the roster stays on the books this many game hours (the person panel calls this "a day").</summary>
            public const double rehireHours = 24;
        }

        static Dictionary<StaffRole, string> Labels(string op, string ch, string cl, string so, Func<OfficeRoleDef, string> pick)
        {
            var d = new Dictionary<StaffRole, string> { [StaffRole.@operator] = op, [StaffRole.checker] = ch, [StaffRole.clerk] = cl, [StaffRole.sorter] = so };
            foreach (var r in Office.OFFICE_ROLES) d[StaffRoles.Of(r)] = pick(Office.OFFICE_ROLE_DEFS[r]);
            return d;
        }

        public static readonly Dictionary<StaffRole, string> ROLE_LABEL = Labels("Forklift operator", "Dock checker", "Gate clerk", "Sorter", d => d.label);
        public static readonly Dictionary<StaffRole, string> ROLE_PLURAL = Labels("Forklift operators", "Dock checkers", "Gate clerks", "Sorters", d => d.plural);

        public static readonly Dictionary<StaffRole, string> ROLE_SHORT = new Dictionary<StaffRole, string>
        {
            [StaffRole.@operator] = "Operators", [StaffRole.checker] = "Checkers", [StaffRole.clerk] = "Clerks", [StaffRole.sorter] = "Sorters",
            [StaffRole.manager] = "Manager", [StaffRole.logistics] = "Logistics", [StaffRole.accountant] = "Accounts", [StaffRole.it] = "IT", [StaffRole.sales] = "Accounts mgr",
            [StaffRole.hr] = "HR", [StaffRole.safety] = "Safety",
        };

        /// <summary>Hi-vis vest colours: orange operators, lime checkers, blue clerks, yellow sorters; office staff cross the yard in a white visitor's vest.</summary>
        public static readonly Dictionary<StaffRole, string> VEST_COLOR = new Dictionary<StaffRole, string>
        {
            [StaffRole.@operator] = "#ff7a1a", [StaffRole.checker] = "#a3e635", [StaffRole.clerk] = "#2f7bff", [StaffRole.sorter] = "#ffd33d",
            [StaffRole.manager] = "#eef1f7", [StaffRole.logistics] = "#eef1f7", [StaffRole.accountant] = "#eef1f7", [StaffRole.it] = "#eef1f7", [StaffRole.sales] = "#eef1f7",
            [StaffRole.hr] = "#eef1f7", [StaffRole.safety] = "#eef1f7",
        };

        /// <summary>The same roles told apart without colour vision (Settings → Display → Vest colours).</summary>
        public static readonly Dictionary<StaffRole, string> VEST_COLOR_DISTINCT = new Dictionary<StaffRole, string>
        {
            [StaffRole.@operator] = "#ff7a1a", [StaffRole.checker] = "#f4f6fb", [StaffRole.clerk] = "#2f7bff", [StaffRole.sorter] = "#2b3550",
            [StaffRole.manager] = "#f4f6fb", [StaffRole.logistics] = "#f4f6fb", [StaffRole.accountant] = "#f4f6fb", [StaffRole.it] = "#f4f6fb", [StaffRole.sales] = "#f4f6fb",
            [StaffRole.hr] = "#f4f6fb", [StaffRole.safety] = "#f4f6fb",
        };

        static Dictionary<StaffRole, string> vestPalette = VEST_COLOR;

        /// <summary>Choose the vest colours in use (the UI sets it from the settings).</summary>
        public static void SetVestPalette(bool distinct) => vestPalette = distinct ? VEST_COLOR_DISTINCT : VEST_COLOR;

        /// <summary>The vest colour of a role under the palette in use.</summary>
        public static string VestColor(StaffRole role) => vestPalette[role];

        /// <summary>What office staff wear at their desks (no hi-vis or hard hat in the office): a shirt colour each, by role.</summary>
        public static readonly Dictionary<StaffRole, string> OFFICE_SHIRT = new Dictionary<StaffRole, string>
        {
            [StaffRole.@operator] = "#2b3550", [StaffRole.checker] = "#2b3550", [StaffRole.clerk] = "#2b3550", [StaffRole.sorter] = "#2b3550",
            [StaffRole.manager] = "#2d3a5c", [StaffRole.logistics] = "#3864f0", [StaffRole.accountant] = "#e9edf5", [StaffRole.it] = "#11a58c", [StaffRole.sales] = "#c8473d",
            [StaffRole.hr] = "#8a5cd6", [StaffRole.safety] = "#2f9e44",
        };

        /// <summary>Hourly wage for a role on a shift (premium included), for a rookie or at a skill level.</summary>
        public static double WageRate(StaffRole role, ShiftId shift, int level = 1) => (STAFF.wagePerHour[role] + SKILL.payRise[level - 1]) * SHIFT_BY_ID[shift].premium;

        /// <summary>What this person is paid per game hour on site (an agency temp for the peak season costs a premium: config/peak).</summary>
        public static double MemberWage(StaffMember m) => (WageRate(m.role, m.shift, SkillLevel(m.xp)) + ((m.raise ?? 0) + (m.lead == true ? Leads.LEADS.pay : 0)) * SHIFT_BY_ID[m.shift].premium) * (m.agency == true ? Peak.PEAK.crewPremium : 1);

        // -------------------------------------------------------------------------------------------------------------
        // Skills: experience levels, training and traits
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Skill levels: 1 rookie, 2 skilled, 3 expert.</summary>
        public static class SKILL
        {
            /// <summary>Game hours at their post (doing the job: driving, at a dock door, at the gate) to reach each level.</summary>
            public static readonly double[] xpFor = { 0, 16, 48 };
            public static readonly string[] label = { "Rookie", "Skilled", "Expert" };
            /// <summary>How much faster they do their own work at each level. A rookie works at the pace the game was built on.</summary>
            public static readonly double[] pace = { 1, 1.07, 1.14 };
            /// <summary>Extra pay per game hour at each level, before the shift premium.</summary>
            public static readonly double[] payRise = { 0, 2, 4 };
            /// <summary>Cost to train someone up to each level (from the one below), before the training centre's discount.</summary>
            public static readonly double[] trainCost = { 0, 600, 1500 };
        }

        /// <summary>Skill level for a number of hours on the job.</summary>
        public static int SkillLevel(double xp) => xp >= SKILL.xpFor[2] ? 3 : xp >= SKILL.xpFor[1] ? 2 : 1;

        public static string SkillLabel(int level) => SKILL.label[level - 1];

        /// <summary>Training centre upgrade: experience on the job and the price of training (level 1), where new hires start (level 2).</summary>
        public static class TRAINING_CENTRE
        {
            public const double learnRate = 1.5;
            public const double costFactor = 0.75;
            /// <summary>Level 2: new hires start Skilled.</summary>
            public const double hireXp = 16;
        }

        static readonly StaffRole[] FLOOR = { StaffRole.@operator, StaffRole.checker, StaffRole.clerk, StaffRole.sorter };
        static readonly StaffRole[] OFFICE = { StaffRole.manager, StaffRole.logistics, StaffRole.accountant, StaffRole.it, StaffRole.sales, StaffRole.hr, StaffRole.safety };
        static readonly StaffRole[] ANY = ROLES;

        public static readonly List<TraitDef> TRAITS = new List<TraitDef>
        {
            new TraitDef { id = StaffTraitId.leadFoot, label = "Lead foot", text = "Drives 10% faster, but the battery runs down 10% sooner.", roles = new[] { StaffRole.@operator }, weight = 2, drive = 1.1, drain = 1.1 },
            new TraitDef { id = StaffTraitId.steadyHands, label = "Steady hands", text = "Lifts, picks up and sets down pallets 20% faster.", roles = new[] { StaffRole.@operator }, weight = 2, handling = 1.2 },
            new TraitDef { id = StaffTraitId.ecoDriver, label = "Eco driver", text = "Drives gently: the battery lasts a third longer.", roles = new[] { StaffRole.@operator }, weight = 2, drain = 0.75 },
            new TraitDef { id = StaffTraitId.quickCounter, label = "Quick counter", text = "Pallets change hands 20% faster at the door they check.", roles = new[] { StaffRole.checker }, weight = 2, door = 1.2 },
            new TraitDef { id = StaffTraitId.fastTypist, label = "Fast typist", text = "Checks trucks in and out 25% faster.", roles = new[] { StaffRole.clerk }, weight = 2, gate = 1.25 },
            new TraitDef { id = StaffTraitId.sharpEye, label = "Sharp eye", text = "Scans, checks and labels pallets 25% faster in the sorting area.", roles = new[] { StaffRole.sorter }, weight = 2, sort = 1.25 },
            new TraitDef { id = StaffTraitId.nightOwl, label = "Night owl", text = "At their best after dark: works 8% faster on the night shift.", roles = FLOOR, weight = 2, shift = ShiftId.night, pace = 1.08 },
            new TraitDef { id = StaffTraitId.quickLearner, label = "Quick learner", text = "Gains experience twice as fast.", roles = ANY, weight = 1, learn = 2 },
            new TraitDef { id = StaffTraitId.briskWalker, label = "Brisk walker", text = "Walks 30% faster, so they reach their post and take over sooner.", roles = ANY, weight = 1, walk = 1.3 },
            new TraitDef { id = StaffTraitId.veteran, label = "Veteran", text = "Years on the job elsewhere: joined already Skilled.", roles = ANY, weight = 1, startXp = 16 },
            new TraitDef { id = StaffTraitId.organiser, label = "Organiser", text = "Gets through the work: their office work goes 20% further.", roles = OFFICE, weight = 2, office = 1.2 },
        };

        public static readonly Dictionary<StaffTraitId, TraitDef> TRAIT_BY_ID = IndexTraits();

        static Dictionary<StaffTraitId, TraitDef> IndexTraits()
        {
            var d = new Dictionary<StaffTraitId, TraitDef>();
            foreach (var t in TRAITS) d[t.id] = t;
            return d;
        }

        /// <summary>
        /// The trait of staff member number `n` at a site with `seed`: picked with a hash, like their name, so a site
        /// always has the same crew and hiring never disturbs the simulation's random stream.
        /// </summary>
        public static StaffTraitId TraitFor(int seed, int n, StaffRole role, ShiftId shift)
        {
            var pool = new List<TraitDef>();
            int total = 0;
            foreach (var t in TRAITS)
            {
                if (Array.IndexOf(t.roles, role) < 0 || (t.shift != null && t.shift != shift)) continue;
                pool.Add(t);
                total += t.weight;
            }
            long r = People.PersonHash(seed ^ 0x5bd1e995, n) % (uint)total;
            foreach (var t in pool)
            {
                if (r < t.weight) return t.id;
                r -= t.weight;
            }
            return pool[0].id;
        }

        /// <summary>Shift on the clock at a sim time.</summary>
        public static ShiftId ShiftAt(double simTime)
        {
            double h = Format.HourOf(simTime) + 1e-7;
            if (h >= 6 && h < 14) return ShiftId.day;
            if (h >= 14 && h < 22) return ShiftId.evening;
            return ShiftId.night;
        }

        const double SECONDS_PER_HOUR = 3600 / Balance.GAME_SECONDS_PER_SIM_SECOND;

        /// <summary>The next shift change after `simTime`: which shift starts and when (sim time).</summary>
        public static (ShiftId shift, double at) NextShiftChange(double simTime)
        {
            double h = Format.HourOf(simTime);
            double best = double.PositiveInfinity;
            var shift = ShiftId.day;
            foreach (var def in SHIFTS)
            {
                double dh = def.start - h;
                if (dh <= 1e-7) dh += 24;
                if (dh < best)
                {
                    best = dh;
                    shift = def.id;
                }
            }
            return (shift, simTime + best * SECONDS_PER_HOUR);
        }

        /// <summary>Sim time the shift in progress at `simTime` began.</summary>
        public static double ShiftStartedAt(double simTime)
        {
            var def = SHIFT_BY_ID[ShiftAt(simTime)];
            double dh = Format.HourOf(simTime) - def.start;
            if (dh < -1e-7) dh += 24;
            return simTime - dh * SECONDS_PER_HOUR;
        }

        /// <summary>"06:00–14:00"</summary>
        public static string ShiftHours(ShiftId id)
        {
            var d = SHIFT_BY_ID[id];
            return $"{(int)d.start:00}:00–{(int)d.end:00}:00";
        }
    }
}
