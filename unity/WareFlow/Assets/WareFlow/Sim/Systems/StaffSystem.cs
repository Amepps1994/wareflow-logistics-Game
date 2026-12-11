using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Config.Welfare;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Layout.Walkways;

namespace WareFlow.Sim.Systems
{
    public struct OperatorPaceInfo
    {
        /// <summary>Driving speed and fork-work speed multipliers (above 1 is faster).</summary>
        public double drive;
        public double handling;
        /// <summary>Battery drain multiplier.</summary>
        public double drain;
    }

    public sealed class WelfareReason
    {
        public string label;
        public double delta;
    }

    public sealed class WelfareInfo
    {
        /// <summary>0..100.</summary>
        public double score;
        /// <summary>The pace multiplier for everyone's own work (1 at the neutral score).</summary>
        public double pace;
        /// <summary>What made the score, in order: the break area, the breakroom, the office, the car park, crowding.</summary>
        public List<WelfareReason> reasons;
    }

    /// <summary>
    /// StaffSystem (the original `systems/staffSystem.ts`): people on foot and shift scheduling. Three shifts and the
    /// floor roles: forklift operators drive the forklifts (a forklift with nobody aboard takes no work), dock checkers
    /// stand at doors where trucks are docked, gate clerks check trucks in and out, sorters scan and label deliveries.
    /// Each shift's crew is called about 12 game minutes before the shift starts and walks in from the car park; at the
    /// change the new crew takes over. Everyone has a trait and grows from rookie to skilled to expert. Wages are paid
    /// by the game hour for everyone on site. Runs after the forklift system; walkers give way to moving forklifts.
    /// </summary>
    public static partial class StaffSystem
    {
        const double GAME_HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;
        const double NOT_ON_SITE = -1;
        const double NOT_DISMISSED = -1;

        /// <summary>Statuses of people who are on site and not on their way home.</summary>
        static bool Present(StaffStatus st) =>
            st == StaffStatus.arriving || st == StaffStatus.walking || st == StaffStatus.waiting || st == StaffStatus.boarding || st == StaffStatus.working || st == StaffStatus.idle || st == StaffStatus.handover;

        static double D(StaffMember m, Vec2 p) => MathUtil.Hypot(m.x - p.x, m.z - p.z);

        static Vec2 Pos(StaffMember m) => new Vec2(m.x, m.z);

        // -------------------------------------------------------------------------------------------------------------
        // Roster
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Every forklift crewed, a dock checker for every door and one gate clerk, on every shift; sorters come with the sorting area.</summary>
        public static StaffRoster DefaultRoster(int docks = 3)
        {
            Dictionary<FloorRole, int> C() => new Dictionary<FloorRole, int> { [FloorRole.@operator] = 2, [FloorRole.checker] = docks, [FloorRole.clerk] = 1, [FloorRole.sorter] = 0 };
            return new StaffRoster { autoCrew = true, counts = new Dictionary<ShiftId, Dictionary<FloorRole, int>> { [ShiftId.day] = C(), [ShiftId.evening] = C(), [ShiftId.night] = C() } };
        }

        /// <summary>Nobody in the office until it is rented and the desks filled (Staff tab → Office).</summary>
        public static Dictionary<OfficeRole, int> EmptyOffice() => new Dictionary<OfficeRole, int>
        {
            [OfficeRole.manager] = 0, [OfficeRole.logistics] = 0, [OfficeRole.accountant] = 0, [OfficeRole.it] = 0, [OfficeRole.sales] = 0,
        };

        public static Staffing EmptyStaffing(int docks = 3) => new Staffing { roster = DefaultRoster(docks), office = EmptyOffice(), agency = 0, seq = 0, wagesToday = 0, wagesTotal = 0, wageAccumulator = 0, wageDay = 1 };

        static int RosterCount(GameState s, ShiftId shift, StaffRole role)
        {
            if (!s.staffing.roster.counts.TryGetValue(shift, out var c)) return 0;
            return c.TryGetValue(StaffRoles.AsFloor(role), out var n) ? n : 0;
        }

        /// <summary>
        /// People wanted on a shift in a role (with "crew every forklift", one operator per forklift). Office roles work
        /// the day shift only. The peak season's agency crews come on top of the roster (AgencyExtra).
        /// </summary>
        public static int Wanted(GameState s, ShiftId shift, StaffRole role)
        {
            if (Office.IsOfficeRole(role)) return shift == ShiftId.day ? (s.staffing.office != null && s.staffing.office.TryGetValue(StaffRoles.AsOffice(role), out var n) ? n : 0) : 0;
            // agency temps standing in for sick calls come on top (WarningSystem)
            int cover = WarningSystem.CoverExtra(s, shift, role);
            if (role == StaffRole.@operator && s.staffing.roster.autoCrew) return s.forklifts.Count + cover;
            int @base = RosterCount(s, shift, role);
            return @base + AgencyExtra(s, role, @base) + cover;
        }

        /// <summary>
        /// What the peak season's agency crews add to a shift's roster in a role, over its `base` count: a sorter per crew
        /// where the site has a sorting area (up to the benches' most), and a second gate clerk with the first crew.
        /// </summary>
        public static int AgencyExtra(GameState s, StaffRole role, int @base)
        {
            int crews = s.staffing.agency ?? 0;
            if (crews <= 0) return 0;
            if (role == StaffRole.sorter && Sites.EffectiveFixtures(s).sortingArea) return Math.Max(0, Math.Min(STAFF.maxSorters, @base + crews) - @base);
            if (role == StaffRole.clerk) return Math.Max(0, Math.Min(STAFF.maxClerks, Math.Max(@base, 2)) - @base);
            return 0;
        }

        /// <summary>What one agency crew adds at this site, in words: "a sorter on every shift and a second gate clerk".</summary>
        public static string AgencyCrewAdds(GameState s)
        {
            bool sorts = Sites.EffectiveFixtures(s).sortingArea;
            int clerks = int.MinValue;
            foreach (var sh in SHIFT_IDS) clerks = Math.Max(clerks, RosterCount(s, sh, StaffRole.clerk));
            var parts = new List<string>();
            if (sorts) parts.Add("a sorter on every shift");
            if (clerks < 2) parts.Add("a second gate clerk");
            return parts.Count > 0 ? string.Join(" and ", parts) : "nothing more here: the sort benches and the gate are already fully crewed";
        }

        /// <summary>Wages per game hour for a full shift crew as rostered (premium and skill included; anyone still to be hired as a rookie).</summary>
        public static double ShiftWagePerHour(GameState s, ShiftId shift)
        {
            double sum = 0;
            foreach (var r in ROLES)
            {
                int want = Wanted(s, shift, r);
                var crew = Members(s).Filter(m => m.shift == shift && m.role == r && !m.dismissed);
                if (crew.Count > want) crew = crew.GetRange(0, Math.Max(0, want));
                double a = 0;
                foreach (var m in crew) a += Pay.Wage(s, m);
                sum += a + Math.Max(0, want - crew.Count) * WageRate(r, shift) * Pay.Of(s).wages * Business.WageIndex(s);
            }
            return sum;
        }

        /// <summary>The payroll as a list, kept until someone is hired or removed (several queries a tick read it).</summary>
        static readonly ConditionalWeakTable<OrderedMap<StaffMember>, List<StaffMember>> memberLists = new ConditionalWeakTable<OrderedMap<StaffMember>, List<StaffMember>>();

        public static List<StaffMember> Members(GameState s)
        {
            var staff = s.staff;
            if (staff == null) return new List<StaffMember>();
            if (!memberLists.TryGetValue(staff, out var list))
            {
                list = staff.Values;
                memberLists.Add(staff, list);
            }
            return list;
        }

        /// <summary>Call after adding or deleting someone in `s.staff`.</summary>
        public static void PayrollChanged(GameState s)
        {
            if (s.staff != null) memberLists.Remove(s.staff);
        }

        public static bool OnSite(StaffMember m) => m.status != StaffStatus.offsite;

        internal static StaffMember Hire(GameState s, StaffRole role, ShiftId shift, string name = null)
        {
            int n = ++s.staffing.seq;
            string id = $"ST-{Js.Pad(n, 3)}";
            var trait = TraitFor(s.seed, n, role, shift);
            var m = new StaffMember
            {
                id = id,
                name = name ?? People.StaffName(s.seed, n),
                role = role,
                shift = shift,
                status = StaffStatus.offsite,
                x = WALK.car.x,
                z = WALK.car.z,
                heading = -Math.PI / 2,
                prevX = WALK.car.x,
                prevZ = WALK.car.z,
                prevHeading = -Math.PI / 2,
                path = new List<Vec2>(),
                speed = 0,
                stride = 0,
                post = null,
                indoor = false,
                timer = 0,
                yieldTo = null,
                blockedFor = 0,
                onSiteSince = NOT_ON_SITE,
                dismissed = false,
                dismissedAt = NOT_DISMISSED,
                trait = trait,
                // (pay above the market draws applicants with some experience to the floor: Config.Pay)
                xp = Math.Max(Math.Max(TRAIT_BY_ID[trait].startXp ?? 0, s.upgrades.Get(UpgradeId.trainingCentre) >= 2 ? TRAINING_CENTRE.hireXp : 0), StaffRoles.IsFloor(role) ? Pay.Of(s).hireXp : 0),
            };
            s.staff[id] = m;
            PayrollChanged(s);
            return m;
        }

        static int B(bool b) => b ? 1 : 0;

        /// <summary>
        /// Hire or let go so each shift has the people the roster asks for. Someone let go stays on the books for a day
        /// (STAFF.rehireHours) and comes back, the most experienced first, before anyone new is hired. In a career that
        /// keeps the real books (Config/Business) a new hire is recruited for, with an agency temp meanwhile
        /// (BusinessStaff.Recruit), unless `recruit` is off: a site's opening crew is on the books from the start.
        /// </summary>
        public static void SyncRoster(GameState s, bool recruit = true)
        {
            bool real = recruit && Business.On(s);
            // strike off anyone let go a day ago who is at home
            foreach (var m in Members(s))
            {
                if (!m.dismissed || OnSite(m) || s.time - m.dismissedAt < STAFF.rehireHours * GAME_HOUR) continue;
                // (a cage still in their hands would go with them: it goes down in a row first)
                SetDownHeld(s, GetLayout(s), m);
                s.staff.Remove(m.id);
                PayrollChanged(s);
            }
            foreach (var shift in SHIFT_IDS)
            {
                foreach (var role in ROLES)
                {
                    int want = Wanted(s, shift, role);
                    // the roster's own people; anyone hired beyond them is an agency temp (the peak season's, or a sick call's cover)
                    int own = Office.IsOfficeRole(role) ? want : want - AgencyExtra(s, role, RosterCount(s, shift, role)) - WarningSystem.CoverExtra(s, shift, role);
                    var list = Members(s).Filter(m => m.shift == shift && m.role == role && !m.dismissed);
                    if (real) BusinessStaff.Recruit(s, shift, role, want, own, list);
                    if (!real && list.Count < want)
                    {
                        // bring back the people who were let go (on site or at home), the most experienced first, then hire
                        var back = Members(s).Filter(m => m.shift == shift && m.role == role && m.dismissed);
                        back.StableSort((a, b) => b.xp - a.xp);
                        int take = Math.Min(back.Count, want - list.Count);
                        for (int i = 0; i < take; i++)
                        {
                            var m = back[i];
                            m.dismissed = false;
                            m.dismissedAt = NOT_DISMISSED;
                            list.Add(m);
                        }
                        for (int k = list.Count; k < want; k++)
                        {
                            var m = Hire(s, role, shift);
                            if (k >= own) m.agency = true;
                        }
                    }
                    else if (list.Count > want)
                    {
                        // agency temps go first (and anyone who has resigned: the real business); then keep the most
                        // skilled: let go of the least skilled, those at home before those on site, the newest first
                        var order = new List<StaffMember>(list);
                        order.StableSort((a, b) =>
                        {
                            double c = B(b.agency == true) - B(a.agency == true);
                            if (c != 0) return c;
                            c = B(b.leavesAt != null) - B(a.leavesAt != null);
                            if (c != 0) return c;
                            c = SkillLevel(a.xp) - SkillLevel(b.xp);
                            if (c != 0) return c;
                            c = B(OnSite(a)) - B(OnSite(b));
                            if (c != 0) return c;
                            return string.CompareOrdinal(b.id, a.id);
                        });
                        for (int i = 0; i < list.Count - want; i++)
                        {
                            order[i].dismissed = true;
                            order[i].dismissedAt = s.time;
                        }
                    }
                }
            }
            // the office's effect follows its roster at once
            OfficeEffects.OfficeChanged(s);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Queries used by other systems and the UI
        // -------------------------------------------------------------------------------------------------------------

        public static StaffMember DriverOf(GameState s, Forklift f) => !string.IsNullOrEmpty(f.driverId) ? s.staff?[f.driverId] : null;

        /// <summary>Someone is aboard and driving.</summary>
        public static bool Crewed(GameState s, Forklift f)
        {
            var d = DriverOf(s, f);
            return d != null && (d.status == StaffStatus.working || d.status == StaffStatus.handover);
        }

        /// <summary>The shift a member belongs to is on (or about to start and they are here early).</summary>
        static bool ShiftActive(GameState s, StaffMember m) => m.shift == ShiftAt(s.time) && !m.dismissed;

        /// <summary>May this forklift take new work? Crewed, by someone whose shift is on.</summary>
        public static bool CanWork(GameState s, Forklift f)
        {
            if (s.staff == null) return true;
            var d = DriverOf(s, f);
            return d != null && d.status == StaffStatus.working && ShiftActive(s, d);
        }

        /// <summary>Forklifts with nobody aboard and nobody on the way to take them over.</summary>
        public static List<Forklift> UncrewedForklifts(GameState s)
        {
            if (s.staff == null) return new List<Forklift>();
            var coming = new HashSet<string>();
            foreach (var m in Members(s)) if (m.post is PostForklift pf && Present(m.status)) coming.Add(pf.id);
            foreach (var m in Members(s)) if (m.status == StaffStatus.alighting && m.post is PostForklift pf) coming.Add(pf.id);
            // (one parked for its operator's rest break has its operator coming back: StaffBreaks)
            return s.forklifts.Values.Filter(f => !Crewed(s, f) && !coming.Contains(f.id) && OnBreakFrom(s, f) == null);
        }

        /// <summary>Dock checker standing at this dock's door, if any.</summary>
        public static StaffMember CheckerAt(GameState s, string dockId)
        {
            foreach (var m in Members(s))
                if (m.role == StaffRole.checker && m.status == StaffStatus.working && m.post is PostDock pd && pd.id == dockId) return m;
            return null;
        }

        public static int ClerksAtGate(GameState s)
        {
            int n = 0;
            foreach (var m in Members(s)) if (m.role == StaffRole.clerk && m.status == StaffStatus.working && m.post is PostGate) n++;
            return n;
        }

        /// <summary>Sorters on site this shift (at the benches, on their way to them, or walking in): the sort lanes will be cleared.</summary>
        public static int SortersOnDuty(GameState s)
        {
            int n = 0;
            foreach (var m in Members(s)) if (m.role == StaffRole.sorter && Present(m.status) && ShiftActive(s, m)) n++;
            return n;
        }

        /// <summary>How fast a sorter scans and labels pallets: skill, trait, welfare and the small hours (SmallHours), and twice as fast with the automated sorter.</summary>
        public static double SortPace(GameState s, StaffMember m) => PaceOf(m) * (EffectsOf(m).sort ?? 1) * PolicySystem.CrewPace(s) * ShiftPace(s, m) * (s.upgrades.Get(UpgradeId.automatedSorting) > 0 ? 2 : 1);

        /// <summary>Gate check-in/out time multiplier from the clerks on duty (how many, and how quick they are).</summary>
        public static double GateFactor(GameState s)
        {
            if (s.staff == null) return 1;
            int n = 0;
            double speed = 0;
            foreach (var m in Members(s))
            {
                if (m.role != StaffRole.clerk || m.status != StaffStatus.working || !(m.post is PostGate)) continue;
                n++;
                speed += PaceOf(m) * (EffectsOf(m).gate ?? 1) * PolicySystem.CrewPace(s) * ShiftPace(s, m);
            }
            if (n == 0) return STAFF.gateNoClerk;
            return (n == 1 ? STAFF.gateOneClerk : STAFF.gateTwoClerks) / (speed / n);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Welfare: how the crews are looked after, and the pace it sets
        // -------------------------------------------------------------------------------------------------------------

        sealed class WelfareHit
        {
            public long tick;
            public WelfareInfo w;
        }

        static readonly ConditionalWeakTable<GameState, WelfareHit> welfareCache = new ConditionalWeakTable<GameState, WelfareHit>();

        /// <summary>The site's staff welfare right now (config/welfare), cached for the tick.</summary>
        public static WelfareInfo SiteWelfare(GameState s)
        {
            if (welfareCache.TryGetValue(s, out var hit) && hit.tick == s.tick) return hit.w;
            var reasons = new List<WelfareReason> { new WelfareReason { label = "Break area", delta = WELFARE.@base } };
            int level = s.upgrades.Get(UpgradeId.breakroom);
            if (level > 0) reasons.Add(new WelfareReason { label = level >= 2 ? "Welfare suite" : "Staff breakroom", delta = WELFARE.breakroom[Math.Min(2, level)] });
            if (OfficeEffects.Of(s).staffed[OfficeRole.manager] > 0) reasons.Add(new WelfareReason { label = "Operations manager", delta = WELFARE.manager });
            // the site's pay against the local market (Config.Pay; nothing at the market rate)
            var pay = Pay.Of(s);
            if (pay.welfare != 0) reasons.Add(new WelfareReason { label = pay.label, delta = pay.welfare });
            int road = s.carPark?.overflowToday ?? 0;
            if (road > 0) reasons.Add(new WelfareReason { label = $"{road} parked on the road today", delta = -Math.Min(WELFARE.roadCap, road * WELFARE.roadEach) });
            int onBreak = 0;
            foreach (var m in Members(s)) if (m.status != StaffStatus.offsite && m.post is PostBreak) onBreak++;
            int seats = BreakSeats(level);
            if (onBreak > seats) reasons.Add(new WelfareReason { label = $"{onBreak} on break, {seats} seats", delta = -WELFARE.crowded });
            double sum = 0;
            foreach (var r in reasons) sum += r.delta;
            double score = Math.Max(0, Math.Min(100, sum));
            var w = new WelfareInfo { score = score, pace = WelfarePaceOf(score), reasons = reasons };
            welfareCache.Remove(s);
            welfareCache.Add(s, new WelfareHit { tick = s.tick, w = w });
            return w;
        }

        /// <summary>The pace multiplier staff welfare gives everyone's own work right now.</summary>
        public static double WelfarePace(GameState s) => s.staff != null ? SiteWelfare(s).pace : 1;

        /// <summary>Something welfare reads was changed between ticks (an upgrade bought, the office staffed, tests, the debug tools): the next read computes afresh.</summary>
        public static void WelfareChanged(GameState s) => welfareCache.Remove(s);

        // -------------------------------------------------------------------------------------------------------------
        // Skills and traits
        // -------------------------------------------------------------------------------------------------------------

        static readonly TraitDef NO_TRAIT = new TraitDef { label = "", text = "", roles = new StaffRole[0], weight = 0 };

        public static TraitDef TraitOf(StaffMember m) => TRAIT_BY_ID.TryGetValue(m.trait, out var t) ? t : NO_TRAIT;

        /// <summary>Their own trait and a course's strength together (Config.Courses), one multiplier per effect, made once per pair.</summary>
        static readonly System.Collections.Concurrent.ConcurrentDictionary<(StaffTraitId, StaffTraitId), TraitDef> withCourse = new System.Collections.Concurrent.ConcurrentDictionary<(StaffTraitId, StaffTraitId), TraitDef>();

        static double? Both(double? a, double? b) => a == null && b == null ? (double?)null : (a ?? 1) * (b ?? 1);

        /// <summary>
        /// What someone's strengths do to their work: their trait, and the strength a course taught them on top
        /// (StaffMember.course). Labels and texts stay their own trait's (TraitOf).
        /// </summary>
        public static TraitDef EffectsOf(StaffMember m)
        {
            var own = TraitOf(m);
            if (m.course == null || !TRAIT_BY_ID.TryGetValue(m.course.Value, out var c)) return own;
            return withCourse.GetOrAdd((m.trait, c.id), _ => new TraitDef
            {
                id = own.id, label = own.label, text = own.text, roles = own.roles, weight = own.weight, shift = own.shift, startXp = own.startXp,
                drive = Both(own.drive, c.drive), handling = Both(own.handling, c.handling), drain = Both(own.drain, c.drain),
                door = Both(own.door, c.door), gate = Both(own.gate, c.gate), sort = Both(own.sort, c.sort), walk = Both(own.walk, c.walk),
                pace = Both(own.pace, c.pace), learn = Both(own.learn, c.learn), office = Both(own.office, c.office),
            });
        }

        /// <summary>How much faster than a rookie someone does all their work (level and trait).</summary>
        public static double PaceOf(StaffMember m) => SKILL.pace[SkillLevel(m.xp) - 1] * (EffectsOf(m).pace ?? 1);

        static readonly OperatorPaceInfo ROOKIE_PACE = new OperatorPaceInfo { drive = 1, handling = 1, drain = 1 };

        /// <summary>How the operator aboard a forklift drives it (a rookie with no driving trait at neutral welfare: the forklift as specified).</summary>
        public static OperatorPaceInfo OperatorPace(GameState s, Forklift f)
        {
            var d = DriverOf(s, f);
            if (d == null) return ROOKIE_PACE;
            var t = EffectsOf(d);
            double p = PaceOf(d) * PolicySystem.CrewPace(s) * ShiftPace(s, d);
            return new OperatorPaceInfo { drive = p * (t.drive ?? 1), handling = p * (t.handling ?? 1), drain = t.drain ?? 1 };
        }

        /// <summary>How much faster pallets change hands at a truck door thanks to the dock checker there (1 without one).</summary>
        public static double DoorPace(GameState s, string dockId)
        {
            var c = CheckerAt(s, dockId);
            return c != null ? PaceOf(c) * (EffectsOf(c).door ?? 1) * PolicySystem.CrewPace(s) * ShiftPace(s, c) : 1;
        }

        /// <summary>Experience gained per hour at the post (trait and training centre; the floor learns faster under an operations manager).</summary>
        public static double LearnRate(GameState s, StaffMember m)
        {
            double coaching = Office.IsOfficeRole(m.role) ? 1 : OfficeEffects.Of(s).learn;
            return (EffectsOf(m).learn ?? 1) * (s.upgrades.Get(UpgradeId.trainingCentre) >= 1 ? TRAINING_CENTRE.learnRate : 1) * coaching;
        }

        /// <summary>What training this person up one level costs, or null when they are an expert already.</summary>
        public static double? TrainingCost(GameState s, StaffMember m)
        {
            int level = SkillLevel(m.xp);
            if (level >= 3) return null;
            double @base = SKILL.trainCost[level];
            return JsMath.Round(@base * (s.upgrades.Get(UpgradeId.trainingCentre) >= 1 ? TRAINING_CENTRE.costFactor : 1));
        }

        /// <summary>Train someone up to the next level (the caller pays). Returns the new level.</summary>
        public static int TrainUp(StaffMember m)
        {
            int next = Math.Min(3, SkillLevel(m.xp) + 1);
            m.xp = Math.Max(m.xp, SKILL.xpFor[next - 1]);
            return next;
        }

        /// <summary>Someone's level or trait was set by hand (training, the debug tools, tests): the office's effect follows at once.</summary>
        public static void OfficeChanged(GameState s) => OfficeEffects.OfficeChanged(s);

        /// <summary>
        /// Fill in traits and experience for staff from a save made before they existed. A C# member always holds a trait
        /// and a number, so the save system names the staff whose record had no trait it knows (`noTrait`) or no finite
        /// experience (`noXp`): what the original finds missing on the member itself.
        /// </summary>
        public static void EnsureSkills(GameState s, ICollection<string> noTrait = null, ICollection<string> noXp = null)
        {
            foreach (var m in Members(s))
            {
                if (!TRAIT_BY_ID.ContainsKey(m.trait) || (noTrait != null && noTrait.Contains(m.id)))
                {
                    int n = 0;
                    if (m.id.Length > 3 && double.TryParse(m.id.Substring(3), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Js.Finite(v)) n = (int)v;
                    m.trait = TraitFor(s.seed, n, m.role, m.shift);
                }
                if (!Js.Finite(m.xp) || (noXp != null && noXp.Contains(m.id))) m.xp = TRAIT_BY_ID[m.trait].startXp ?? 0;
            }
        }

        /// <summary>Doing the job at their post: driving, at a dock door, at the gate.</summary>
        static bool OnTheJob(StaffMember m) => (m.status == StaffStatus.working || m.status == StaffStatus.handover) && m.post != null && !(m.post is PostBreak);

        static void GainExperience(SimContext ctx, StaffMember m)
        {
            if (!OnTheJob(m)) return;
            var s = ctx.s;
            int before = SkillLevel(m.xp);
            m.xp += (ctx.dt / GAME_HOUR) * LearnRate(s, m);
            int after = SkillLevel(m.xp);
            if (after > before) LevelledUp(ctx, m, after, true);
        }

        /// <summary>A member of staff reached a new level, on the job (`experience`) or by training.</summary>
        public static void LevelledUp(SimContext ctx, StaffMember m, int level, bool experience)
        {
            double faster = JsMath.Round((SKILL.pace[level - 1] - 1) * 100);
            double rise = SKILL.payRise[level - 1];
            string title = $"{m.name} is now {SkillLabel(level)}";
            string body = $"{(experience ? "Experience on the job" : "Training")}: works {Js.S(faster)}% faster than a rookie {ROLE_LABEL[m.role].ToLowerInvariant()}, paid ${Js.S(rise)}/h more.";
            Helpers.Notify(ctx, NotificationSeverity.success, title, body, new EntityRef(EntityKind.staff, m.id), experience);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Placing people
        // -------------------------------------------------------------------------------------------------------------

        static bool InsideBuilding(double x, double z) => x > BUILDING.x0 && x < BUILDING.x1 && z > BUILDING.z0 && z < BUILDING.z1;

        static void Place(StaffMember m, Vec2 p, double? heading = null)
        {
            double h = heading ?? m.heading;
            m.x = m.prevX = p.x;
            m.z = m.prevZ = p.z;
            m.heading = m.prevHeading = h;
            m.path = new List<Vec2>();
            m.speed = 0;
            m.indoor = InsideBuilding(p.x, p.z);
        }

        /// <summary>Where a forklift is waiting for its operator, and the spot to climb aboard from.</summary>
        public static Vec2 BoardingSpot(SiteLayout L, Forklift f)
        {
            if (!string.IsNullOrEmpty(f.chargerId))
            {
                var c = L.chargers.FindFirst(k => k.id == f.chargerId);
                if (c != null) return ChargerSide(c.z);
            }
            if (f.parkedAt != null && f.parkedAt.StartsWith("P:", StringComparison.Ordinal))
            {
                string rest = f.parkedAt.Substring(2).Trim();
                double px;
                if (rest.Length == 0) px = 0;
                else if (!double.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out px)) px = double.NaN;
                if (Js.Finite(px)) return ParkSide(px);
            }
            // beside it, on the side towards the dock wall
            double side = JsMath.Sin(f.heading) > 0.5 ? -1 : 1;
            return new Vec2(f.x - JsMath.Sin(f.heading) * 1.25 * side, f.z + JsMath.Cos(f.heading) * 1.25 * side);
        }

        /// <summary>
        /// Where to meet a forklift to take it over: beside its parking spot or charger, or beside it if it stands still;
        /// null while it is out working (the operator waits in the break area until it parks).
        /// </summary>
        static Vec2? MeetingSpot(SiteLayout L, Forklift f)
        {
            if (!string.IsNullOrEmpty(f.chargerId) || (f.parkedAt != null && f.parkedAt.StartsWith("P:", StringComparison.Ordinal)) || FreeForHandover(f)) return BoardingSpot(L, f);
            return null;
        }

        /// <summary>A free seat in the break area (the seats the breakroom level gives; everyone shares when it is full).</summary>
        static int BreakSlot(GameState s, StaffMember m)
        {
            // the lead of a shift about to be briefed goes to the board (round 8); nobody else takes that place meanwhile
            if (BriefingSystem.AtTheBoard(s, m)) return Briefings.LEAD_SLOT;
            int seats = Math.Min(BREAK_SLOTS.Length, BreakSeats(s.upgrades.Get(UpgradeId.breakroom)));
            var used = new HashSet<int>();
            foreach (var o in Members(s)) if (o != m && o.post is PostBreak pb && OnSite(o)) used.Add(pb.slot);
            if (BriefingSystem.On(s)) used.Add(Briefings.LEAD_SLOT);
            int best = 0;
            for (int i = 0; i < seats; i++)
            {
                if (!used.Contains(i))
                {
                    best = i;
                    break;
                }
                best = (m.id[m.id.Length - 1] + i) % seats;
            }
            return best;
        }

        static Vec2? PostSpot(GameState s, SiteLayout L, StaffPost post)
        {
            switch (post)
            {
                case PostBreak pb:
                    return BreakSlotAt(L, pb.slot);
                case PostOffice _:
                    return WALK.officeDoor;
                case PostSort ps:
                    return SortStand(L, ps.slot);
                case PostRepack _:
                    return L.repack?.stand;
                case PostGate pg:
                    return pg.slot >= 0 && pg.slot < WALK.gateSlots.Length ? WALK.gateSlots[pg.slot] : WALK.gateSlots[0];
                case PostDock pd:
                {
                    var d = L.docks.FindFirst(k => k.id == pd.id);
                    return d != null ? CheckerSpot(d) : (Vec2?)null;
                }
                case PostForklift pf:
                {
                    var f = s.forklifts[pf.id];
                    return f != null ? MeetingSpot(L, f) : null;
                }
            }
            return null;
        }

        static string PostNode(SiteLayout L, WalkGraph g, StaffPost post, Vec2 spot)
        {
            switch (post)
            {
                case PostBreak pb:
                    return $"seat{pb.slot % BREAK_SLOTS.Length}";
                case PostOffice _:
                    return "officeDoor";
                case PostSort ps:
                {
                    int n = Math.Max(1, L.sortStands.Count);
                    return $"srt{((ps.slot % n) + n) % n}";
                }
                case PostRepack _:
                    return "rpk";
                case PostGate pg:
                    return $"gate{pg.slot}";
                case PostDock pd:
                    return $"dk:{pd.id}";
                case PostForklift _:
                {
                    // the walkway node closest to the boarding spot
                    string best = "brk";
                    double bd = double.PositiveInfinity;
                    foreach (var kv in g.nodes)
                    {
                        string id = kv.Key;
                        if (!g.indoor.Contains(id) || id.StartsWith("seat", StringComparison.Ordinal)) continue;
                        double d = MathUtil.Hypot(kv.Value.x - spot.x, kv.Value.z - spot.z);
                        if (d < bd)
                        {
                            bd = d;
                            best = id;
                        }
                    }
                    return best;
                }
            }
            return "brk";
        }

        /// <summary>Send someone on their way to a post.</summary>
        static void GoTo(GameState s, SiteLayout L, StaffMember m, StaffPost post, StaffStatus status = StaffStatus.walking)
        {
            var spot = PostSpot(s, L, post);
            m.post = post;
            m.status = status;
            if (spot == null)
            {
                // nowhere to go yet: wait in the break area
                var g0 = WalkGraphOf(L);
                var seat = BreakSlotAt(L, BreakSlot(s, m));
                m.path = D(m, seat) > 0.3 && m.indoor ? WalkRoute(g0, Pos(m), true, "brk", seat) : m.indoor ? new List<Vec2>() : WalkRoute(g0, Pos(m), false, "brk", seat);
                return;
            }
            var g = WalkGraphOf(L);
            string node = PostNode(L, g, post, spot.Value);
            bool exact = g.nodes.TryGetValue(node, out var gn) && MathUtil.Dist(gn, spot.Value) < 0.05;
            m.path = WalkRoute(g, Pos(m), m.indoor, node, exact ? (Vec2?)null : spot.Value);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The car park: everyone drives in
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Bays taken by the people on site (bay numbers), and the spots along the kerb (k) taken by those parked on the road instead.</summary>
        static (HashSet<int> taken, HashSet<int> road) CarsParked(GameState s, StaffMember except = null)
        {
            var taken = new HashSet<int>();
            var road = new HashSet<int>();
            foreach (var o in Members(s))
            {
                if (o == except || o.status == StaffStatus.offsite || o.bay == null) continue;
                if (o.bay.Value >= 0) taken.Add(o.bay.Value);
                else road.Add(-1 - o.bay.Value);
            }
            return (taken, road);
        }

        /// <summary>
        /// Park a car on arrival: the first free bay, or, with every bay taken, the first free spot on the public road
        /// outside the gate (bay -1-k for spot k), which the day's welfare remembers. Returns where the driver stands by the car.
        /// </summary>
        static Vec2 ParkCar(GameState s, StaffMember m, bool count = true)
        {
            var bays = CarPark.CarParkBays(s.upgrades.Get(UpgradeId.carPark));
            var (taken, road) = CarsParked(s, m);
            var free = bays.FindFirst(b => !taken.Contains(b.id));
            if (free != null)
            {
                m.bay = free.id;
                return free.front;
            }
            int k = 0;
            while (road.Contains(k)) k++;
            m.bay = -1 - k;
            if (count && s.carPark != null) s.carPark.overflowToday++;
            return CarPark.RoadSpotAt(k).front;
        }

        /// <summary>Where someone's car stands (the spot beside it they walk to and from); the footpath junction for anyone without one.</summary>
        public static Vec2 CarSpot(GameState s, StaffMember m)
        {
            if (m.bay == null) return WALK.car;
            if (m.bay.Value < 0) return CarPark.RoadSpotAt(-1 - m.bay.Value).front;
            var b = CarPark.BayAt(s.upgrades.Get(UpgradeId.carPark), m.bay.Value);
            return b != null ? b.front : WALK.car;
        }

        /// <summary>Everyone on site without a car yet (a new game, a save from before the car park) gets a bay, or the road.</summary>
        public static void AssignBays(GameState s)
        {
            foreach (var m in Members(s)) if (m.status != StaffStatus.offsite && m.bay == null) ParkCar(s, m, false);
        }

        /// <summary>People on site whose car is on the public road because the car park was full.</summary>
        public static int ParkedOnRoad(GameState s) => CarsParked(s).road.Count;

        /// <summary>Bays in use right now.</summary>
        public static int BaysInUse(GameState s) => CarsParked(s).taken.Count;

        static void SendHome(GameState s, SiteLayout L, StaffMember m)
        {
            // a cage in their hands goes down in a row before they go: in nobody's hands it would be stock lost
            SetDownHeld(s, L, m);
            var g = WalkGraphOf(L);
            var car = CarSpot(s, m);
            // from inside the office block: back along the corridor and out through its door, then on to the car
            bool inside = m.post is PostOffice && OfficeDesks.InOfficeBlock(Pos(m));
            var desk = m.post is PostOffice po ? OfficeDesks.OfficeDeskAt(po.slot) : null;
            m.post = null;
            m.sorting = null;
            // a break under way ends with the shift
            m.restUntil = null;
            // a train gathered at the bank but not pushed stays there for the others
            m.gathered = new List<string>();
            m.status = StaffStatus.leaving;
            if (inside && desk != null)
            {
                var @out = new List<Vec2>(OfficeDesks.DeskRoute(desk));
                @out.Reverse();
                // from wherever they are on the way in or at the desk: the rest of the way out
                int at = @out.FindIndexOf(p => D(m, p) < 0.3);
                var path = new List<Vec2>();
                for (int i = at >= 0 ? at + 1 : 0; i < @out.Count; i++) path.Add(@out[i]);
                path.Add(OfficeDesks.OFFICE_DOOR_IN);
                path.Add(WALK.officeDoor);
                path.AddRange(WalkRoute(g, WALK.officeDoor, false, NearestWalkNode(g, car, false), car));
                m.path = path;
                return;
            }
            // back to the car, wherever it was left
            m.path = WalkRoute(g, Pos(m), m.indoor, NearestWalkNode(g, car, false), car);
        }

        static void Arrive(GameState s, SiteLayout L, StaffMember m)
        {
            Place(m, ParkCar(s, m), -Math.PI / 2);
            m.onSiteSince = s.time;
            m.blockedFor = 0;
            m.yieldTo = null;
            if (m.role == StaffRole.clerk)
            {
                // wait by the booth until a window is free
                m.post = null;
                m.status = StaffStatus.arriving;
                m.path = WalkRoute(WalkGraphOf(L), Pos(m), false, "g2");
            }
            else if (Office.IsOfficeRole(m.role)) GoTo(s, L, m, new PostOffice(FreeDesk(s, m)), StaffStatus.arriving);
            else GoTo(s, L, m, new PostBreak(BreakSlot(s, m)), StaffStatus.arriving);
        }

        /// <summary>
        /// Put the crew of the shift on the clock at their posts straight away: for a new game, a newly opened site, or a
        /// save from before staff existed. Operators already aboard are named after the forklift's previous operator when
        /// `keepNames` is set.
        /// </summary>
        public static void CrewAtPosts(GameState s, SiteLayout L, bool keepNames = false)
        {
            s.staff ??= new OrderedMap<StaffMember>();
            s.staffing ??= EmptyStaffing();
            // the opening crew is on the books from the start, not recruited for (the real business)
            SyncRoster(s, false);
            var cur = ShiftAt(s.time);
            var crew = Members(s).Filter(m => m.shift == cur && !m.dismissed);
            // they came in at the start of the shift
            double since = Math.Min(s.time, ShiftStartedAt(s.time));
            foreach (var m in crew) m.onSiteSince = since;
            var forklifts = s.forklifts.Values;
            forklifts.StableSort((a, b) => string.CompareOrdinal(a.id, b.id));
            var ops = crew.Filter(m => m.role == StaffRole.@operator);
            for (int i = 0; i < forklifts.Count; i++)
            {
                var f = forklifts[i];
                var m = ops.At(i);
                if (m == null)
                {
                    f.driverId = null;
                    f.@operator = "No operator";
                    continue;
                }
                if (keepNames && !string.IsNullOrEmpty(f.@operator) && f.@operator != "No operator") m.name = f.@operator;
                Seat(s, m, f);
            }
            for (int i = forklifts.Count; i < ops.Count; i++)
            {
                var m = ops[i];
                var pb = new PostBreak(BreakSlot(s, m));
                m.post = pb;
                m.status = StaffStatus.idle;
                Place(m, BreakSlotAt(L, pb.slot), 0);
            }
            int gateSlot = 0;
            foreach (var m in crew)
            {
                if (m.role == StaffRole.@operator) continue;
                if (m.role == StaffRole.clerk && gateSlot < WALK.gateSlots.Length)
                {
                    var pg = new PostGate(gateSlot++);
                    m.post = pg;
                    m.status = StaffStatus.working;
                    Place(m, WALK.gateSlots[pg.slot], Math.PI);
                }
                else if (m.role == StaffRole.checker)
                {
                    var busy = L.docks.FindFirst(d => DockNeedsChecker(s, d.id) && CheckerAt(s, d.id) == null);
                    if (busy != null)
                    {
                        m.post = new PostDock(busy.id);
                        m.status = StaffStatus.working;
                        Place(m, CheckerSpot(busy), busy.side == DockSide.north ? -Math.PI / 2 : Math.PI / 2);
                    }
                    else
                    {
                        var pb = new PostBreak(BreakSlot(s, m));
                        m.post = pb;
                        m.status = StaffStatus.idle;
                        Place(m, BreakSlotAt(L, pb.slot), 0);
                    }
                }
                else if (Office.IsOfficeRole(m.role))
                {
                    // at their desk in the office block
                    m.post = new PostOffice(FreeDesk(s, m));
                    m.status = StaffStatus.working;
                    SitAtDesk(m);
                }
                else if (m.role == StaffRole.sorter)
                {
                    // in the break area until the next pass sends them to the sort benches
                    var pb = new PostBreak(BreakSlot(s, m));
                    m.post = pb;
                    m.status = StaffStatus.idle;
                    Place(m, BreakSlotAt(L, pb.slot), 0);
                }
                else
                {
                    m.post = null;
                    m.status = StaffStatus.idle;
                    Place(m, new Vec2(WALK.gateSlots[0].x + 2, LANES_GATE_WAIT_Z), Math.PI);
                }
            }
            // their cars are in the car park already
            AssignBays(s);
        }

        static readonly double LANES_GATE_WAIT_Z = WALK.gateSlots[0].z - 3.4;

        /// <summary>The desk in the office block for someone of this role: their room's when the office has it, else a free pod desk.</summary>
        static int FreeDesk(GameState s, StaffMember m)
        {
            var taken = new HashSet<int>();
            foreach (var o in Members(s)) if (o != m && o.post is PostOffice po && o.status != StaffStatus.offsite && o.status != StaffStatus.leaving) taken.Add(po.slot);
            int slot = OfficeDesks.PickDesk(StaffRoles.AsOffice(m.role), Math.Max(1, Office.OfficeDesks(s.upgrades.Get(UpgradeId.siteOffice))), taken);
            return slot >= 0 ? slot : 0;
        }

        /// <summary>At their desk (the office block is not the warehouse: `indoor` stays false).</summary>
        static void SitAtDesk(StaffMember m)
        {
            var desk = OfficeDesks.OfficeDeskAt(m.post is PostOffice po ? po.slot : 0);
            Place(m, desk.Pos, desk.heading);
            m.indoor = false;
        }

        static void Seat(GameState s, StaffMember m, Forklift f)
        {
            m.post = new PostForklift(f.id);
            m.status = StaffStatus.working;
            if (m.onSiteSince == NOT_ON_SITE) m.onSiteSince = s.time;
            f.driverId = m.id;
            f.@operator = m.name;
            f.breakOf = null;
            Place(m, new Vec2(f.x, f.z), f.heading);
            m.indoor = true;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The shift timeline: calling crews, handing over, going home
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Is this member's crew due on site now (their shift, or the next one about to start)?</summary>
        static bool Due(GameState s, StaffMember m)
        {
            // off the roster, off work after an accident (systems/safetySystem), or off sick (systems/WarningSystem)
            if (m.dismissed || (m.injuredUntil ?? -1) > s.time || WarningSystem.Away(s, m)) return false;
            if (m.shift == ShiftAt(s.time)) return true;
            var next = NextShiftChange(s.time);
            // (a shift that holds a briefing is called in earlier: BriefingSystem, round 8)
            return m.shift == next.shift && next.at - s.time <= (STAFF.callLeadMinutes + BriefingSystem.CallEarly(s, m)) * SIM_SECONDS_PER_GAME_MINUTE;
        }

        public static bool DockNeedsChecker(GameState s, string dockId)
        {
            var d = s.docks[dockId];
            var t = d?.truckId != null ? s.trucks[d.truckId] : null;
            if (t == null || t.assignedDock != dockId) return false;
            // on its way in, reversing on, or at the door
            return t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting;
        }

        /// <summary>A forklift is free to change drivers: no job in hand and not driving anywhere.</summary>
        static bool FreeForHandover(Forklift f)
        {
            if (!string.IsNullOrEmpty(f.taskId) || !string.IsNullOrEmpty(f.carried)) return false;
            var step = f.steps.At(f.stepIndex);
            return f.steps.Count == 0 || step is StepCharge;
        }

        static void AssignPosts(SimContext ctx, ShiftId cur)
        {
            var s = ctx.s;
            var L = ctx.L;
            var crew = Members(s).Filter(m => m.shift == cur && !m.dismissed && Present(m.status));
            bool Arrived(StaffMember m) => m.status == StaffStatus.idle || (m.status == StaffStatus.walking && m.post is PostBreak);
            // (someone on their rest break is left to it: StaffBreaks)
            List<StaffMember> Free(StaffRole role) => crew.Filter(m => m.role == role && Arrived(m) && (m.post == null || m.post is PostBreak) && !OnBreak(s, m));

            // operators: every forklift without a driver of this shift gets one
            var ops = crew.Filter(m => m.role == StaffRole.@operator);
            var covered = new HashSet<string>();
            foreach (var m in ops) if (m.post is PostForklift pf) covered.Add(pf.id);
            var idleOps = Free(StaffRole.@operator);
            var sortedForklifts = s.forklifts.Values;
            sortedForklifts.StableSort((a, b) => string.CompareOrdinal(a.id, b.id));
            // back from a rest break: their own forklift first, if nobody has taken it over meanwhile (StaffBreaks)
            foreach (var f in sortedForklifts)
            {
                if (string.IsNullOrEmpty(f.breakOf) || covered.Contains(f.id) || f.brokenUntil > s.time + 600) continue;
                var back = idleOps.FindFirst(m => m.id == f.breakOf);
                if (back == null) continue;
                idleOps.Remove(back);
                GoTo(s, L, back, new PostForklift(f.id));
                covered.Add(f.id);
            }
            foreach (var f in sortedForklifts)
            {
                if (covered.Contains(f.id) || f.brokenUntil > s.time + 600) continue;
                var m = idleOps.Shift();
                if (m == null) break;
                GoTo(s, L, m, new PostForklift(f.id));
                covered.Add(f.id);
            }

            // dock checkers: docks with a truck on them (a checker whose truck has gone can move on)
            var checkers = crew.Filter(m => m.role == StaffRole.checker);
            var idleCheckers = Free(StaffRole.checker);
            idleCheckers.AddRange(checkers.Filter(m => m.post is PostDock pd && !DockNeedsChecker(s, pd.id) && (m.status == StaffStatus.working || m.status == StaffStatus.walking)));
            foreach (var d in L.docks)
            {
                if (!DockNeedsChecker(s, d.id)) continue;
                if (checkers.Any(m => m.post is PostDock pd && pd.id == d.id)) continue;
                if (idleCheckers.Count == 0) break;
                var spot = CheckerSpot(d);
                idleCheckers.StableSort((a, b) => D(a, spot) - D(b, spot));
                GoTo(s, L, idleCheckers.Shift(), new PostDock(d.id));
            }
            // a checker whose truck has gone waits a minute by the door, then goes back to the break area
            foreach (var m in checkers)
            {
                if (!(m.post is PostDock pd)) continue;
                if (DockNeedsChecker(s, pd.id))
                {
                    m.timer = s.time;
                    continue;
                }
                if (m.status == StaffStatus.working && s.time - m.timer > STAFF.idleReturnSeconds) GoTo(s, L, m, new PostBreak(BreakSlot(s, m)));
            }

            // gate clerks: the booth window first, then the barrier
            var clerks = crew.Filter(m => m.role == StaffRole.clerk);
            var idleClerks = crew.Filter(m => m.role == StaffRole.clerk && m.post == null && (m.status == StaffStatus.idle || m.status == StaffStatus.arriving || m.status == StaffStatus.walking) && !OnBreak(s, m));
            for (int slot = 0; slot < WALK.gateSlots.Length; slot++)
            {
                if (clerks.Any(m => m.post is PostGate pg && pg.slot == slot)) continue;
                var m = idleClerks.Shift();
                if (m == null) break;
                GoTo(s, L, m, new PostGate(slot));
            }

            // sorters: a stand each at the sort benches (without a sorting area they wait in the break area)
            if (L.sortingArea)
            {
                int stands = Math.Max(1, L.sortStands.Count);
                var taken = new HashSet<int>();
                foreach (var m in crew) if (m.role == StaffRole.sorter && m.post is PostSort ps) taken.Add(ps.slot % stands);
                foreach (var m in Free(StaffRole.sorter))
                {
                    int slot = 0;
                    while (slot < stands && taken.Contains(slot)) slot++;
                    slot %= stands;
                    taken.Add(slot);
                    GoTo(s, L, m, new PostSort(slot));
                }
            }
        }

        static SlotKind? KindOf(SiteLayout L, Pallet p) => p.loc is PalletInSlot ps ? L.slots[ps.slotId]?.kind : null;

        sealed class SortJob
        {
            public Pallet p;
            public StaffPost post;
            public Vec2 stand;
        }

        /// <summary>
        /// A sorter's beat: scanning the cage at their stand, or walking to the nearest cage that wants scanning. At the hub
        /// a scanned cage joins the sorter's cage train, pushed to the holding rows once full or once nothing more waits at
        /// the bank; a damaged cage goes to the repack bench on its own and is repacked there.
        /// </summary>
        static void SortBeat(SimContext ctx, StaffMember m)
        {
            var s = ctx.s;
            var L = ctx.L;
            double dt = ctx.dt;
            if (!string.IsNullOrEmpty(m.pushing))
            {
                PushBeat(ctx, m);
                return;
            }
            if (m.path.Count > 0)
            {
                Walk(ctx, m);
                return;
            }
            m.speed = 0;
            Face(m, Math.PI / 2, dt);
            var cur = !string.IsNullOrEmpty(m.sorting) ? s.pallets[m.sorting] : null;
            if (cur != null && KindOf(L, cur) == SlotKind.sort && cur.sorted != true && string.IsNullOrEmpty(cur.taskId))
            {
                // (a customer return is graded item by item: StockSystem.ScanFactor)
                if (s.time - m.timer >= STAFF.sortSeconds * StockSystem.ScanFactor(cur) / SortPace(s, m))
                {
                    FinishSort(ctx, m, cur);
                    if (L.hub)
                    {
                        // scanned: an open order short of it has it on its books from here (the pick is made from the holding row)
                        if (!cur.damaged && cur.loc is PalletInSlot cs) InventorySystem.CrossDock(ctx, cur, cs.slotId, false);
                        Gather(ctx, m, cur);
                    }
                }
                return;
            }
            if (cur != null && KindOf(L, cur) == SlotKind.repack && cur.damaged && string.IsNullOrEmpty(cur.taskId))
            {
                if (s.time - m.timer >= STAFF.repackSeconds / SortPace(s, m))
                {
                    FinishRepack(ctx, m, cur);
                    if (L.hub) StartPush(ctx, m, new List<Pallet> { cur });
                }
                return;
            }
            m.sorting = null;
            // what the others are on (their scan, their train), and this sorter's own train, which waits for its push
            var claimed = new HashSet<string>();
            foreach (var o in Members(s))
            {
                if (o == m) continue;
                if (!string.IsNullOrEmpty(o.sorting)) claimed.Add(o.sorting);
                if (o.gathered != null) foreach (var id in o.gathered) claimed.Add(id);
            }
            if (m.gathered != null) foreach (var id in m.gathered) claimed.Add(id);
            // (whether a holding row position takes a product now, asked once a beat for each)
            Dictionary<string, bool> rowFor = null;
            bool Room(string sku)
            {
                rowFor ??= new Dictionary<string, bool>();
                if (!rowFor.TryGetValue(sku, out var has)) rowFor[sku] = has = !SpecialRoom(sku) || HasRowSlot(ctx, sku);
                return has;
            }
            SortJob best = null;
            double bd = double.PositiveInfinity;
            foreach (var sid in L.sortSlotIds)
            {
                string pid = s.slots[sid]?.palletId;
                var p = !string.IsNullOrEmpty(pid) ? s.pallets[pid] : null;
                // at the hub a sorted cage still at the bank waits to be pushed (nowhere to put it before, or its sorter went off shift)
                if (p == null || (p.sorted == true && !L.hub) || !string.IsNullOrEmpty(p.taskId) || claimed.Contains(p.id)) continue;
                // ...but one with nowhere to go yet (its cold room or hazard cage full) is no job: taken into a train it led
                // the push, found no position and the whole train stayed at the bank, so the sorter stood over it for good
                // while the other cages filled the chutes (Audit 10)
                if (L.hub && p.sorted == true && !p.damaged && !Room(p.sku)) continue;
                var def = L.slots[sid];
                double d = Math.Abs(def.x - m.x);
                if (d < bd)
                {
                    bd = d;
                    best = new SortJob { p = p, post = new PostSort(def.bay), stand = SortStand(L, def.bay) };
                }
            }
            if (L.repack != null)
            {
                foreach (var sid in L.repackSlotIds)
                {
                    string pid = s.slots[sid]?.palletId;
                    var p = !string.IsNullOrEmpty(pid) ? s.pallets[pid] : null;
                    if (p == null || (!p.damaged && !L.hub) || !string.IsNullOrEmpty(p.taskId) || claimed.Contains(p.id)) continue;
                    // (a repacked cage with nowhere to go yet waits at the bench, as one does at the chutes)
                    if (L.hub && !p.damaged && !Room(p.sku)) continue;
                    double d = Math.Abs(L.slots[sid].x - m.x);
                    if (d < bd)
                    {
                        bd = d;
                        best = new SortJob { p = p, post = new PostRepack(), stand = L.repack.stand };
                    }
                }
            }
            if (best == null)
            {
                // nothing more at the bank: the train goes as it is
                if (L.hub && m.gathered != null && m.gathered.Count > 0) PushGathered(ctx, m);
                return;
            }
            // a full train goes before another cage is scanned
            if (L.hub && (m.gathered?.Count ?? 0) >= STAFF.cageTrain)
            {
                PushGathered(ctx, m);
                return;
            }
            m.sorting = best.p.id;
            m.timer = s.time;
            // to the stand by that lane (or the repack bench), if not there already (arriving sets the timer again)
            bool sameKind = m.post != null && m.post.kind == best.post.kind;
            bool sameSlot = !(best.post is PostSort bs) || (m.post is PostSort ms && ms.slot == bs.slot);
            bool there = sameKind && sameSlot && D(m, best.stand) <= 0.3;
            if (!there) GoTo(s, L, m, best.post, StaffStatus.walking);
            else if (L.hub && (best.p.sorted == true || best.post is PostRepack) && !(best.post is PostRepack && best.p.damaged))
            {
                // already sorted (or repacked): into the train (a damaged one goes to the bench on its own)
                m.sorting = null;
                if (best.p.damaged && best.post is PostSort) StartPush(ctx, m, new List<Pallet> { best.p });
                else Gather(ctx, m, best.p);
            }
        }

        /// <summary>
        /// A scanned cage joins the sorter's train (it stays at its chute until the push), and the train goes once it is
        /// full. A damaged cage goes to the repack bench on its own: a train in hand goes first.
        /// </summary>
        static void Gather(SimContext ctx, StaffMember m, Pallet p)
        {
            if (p.damaged)
            {
                if (m.gathered != null && m.gathered.Count > 0) PushGathered(ctx, m);
                else StartPush(ctx, m, new List<Pallet> { p });
                return;
            }
            // nowhere to push it yet (its cold room or hazard cage full): it stays scanned at the bank, out of the train
            if (SpecialRoom(p.sku) && !HasRowSlot(ctx, p.sku)) return;
            (m.gathered ??= new List<string>()).Add(p.id);
            if (m.gathered.Count >= STAFF.cageTrain) PushGathered(ctx, m);
        }

        /// <summary>The gathered train sets off (what is still at the bank of it; the rest is cleared).</summary>
        static void PushGathered(SimContext ctx, StaffMember m)
        {
            var s = ctx.s;
            var L = ctx.L;
            var cages = new List<Pallet>();
            if (m.gathered != null)
            {
                foreach (var id in m.gathered)
                {
                    var p = s.pallets[id];
                    if (p != null && p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.sort && string.IsNullOrEmpty(p.taskId)) cages.Add(p);
                }
            }
            m.gathered = new List<string>();
            if (cages.Count > 0) StartPush(ctx, m, cages);
        }

        sealed class Booking
        {
            public Pallet p;
            public string to;
        }

        /// <summary>
        /// The hub's sorter pushes a train of cages on from the bank: one that arrived damaged to the repack bench, the
        /// others to holding row positions side by side. Nowhere to put one: it waits at the bank for a later beat.
        /// </summary>
        static void StartPush(SimContext ctx, StaffMember m, List<Pallet> cages)
        {
            var s = ctx.s;
            var L = ctx.L;
            var list = cages.Filter(p => p.loc is PalletInSlot && string.IsNullOrEmpty(p.taskId));
            var first = list.At(0);
            if (first == null || !(first.loc is PalletInSlot fs)) return;
            var from = L.slots[fs.slotId];
            var booked = new List<Booking>();
            string node;
            Vec2 spot;
            if (first.damaged && from.kind == SlotKind.sort)
            {
                string to = L.repackSlotIds.FindFirst(id => Helpers.SlotFree(s, id));
                if (to == null || L.repack == null) return;
                booked.Add(new Booking { p = first, to = to });
                node = "rpk";
                spot = L.repack.stand;
            }
            else
            {
                // the train is led by its first cage with a position to go to: one whose cold room or hazard cage is full
                // stays at the bank, and so before 2.10 did the whole train behind it (Audit 10)
                string lead = null;
                int li = 0;
                for (; li < list.Count && lead == null; li++)
                {
                    if (list[li].damaged || !(list[li].loc is PalletInSlot)) continue;
                    lead = NearestRowSlot(ctx, list[li].sku, from.x);
                }
                if (lead == null) return;
                first = list[li - 1];
                booked.Add(new Booking { p = first, to = lead });
                var at = L.slots[lead];
                var near = new Vec2(L.nodes[at.node]?.x ?? at.x, at.z);
                for (int i = 0; i < list.Count; i++)
                {
                    var p = list[i];
                    if (p == first || p.damaged) continue;
                    var takenSet = new HashSet<string>();
                    foreach (var b in booked) takenSet.Add(b.to);
                    string to = NearestRowSlot(ctx, p.sku, from.x, near, takenSet);
                    if (to != null) booked.Add(new Booking { p = p, to = to });
                }
                node = $"w:{at.node}";
                spot = near;
            }
            foreach (var b in booked)
            {
                s.slots[b.to].reservedBy = $"push:{m.id}";
                if (b.p.loc is PalletInSlot ps) s.slots[ps.slotId].palletId = null;
                b.p.loc = new PalletWithStaff(m.id);
            }
            m.pushing = booked[0].p.id;
            m.pushTo = booked[0].to;
            m.train = new List<TrainCage>();
            for (int i = 1; i < booked.Count; i++) m.train.Add(new TrainCage(booked[i].p.id, booked[i].to));
            m.sorting = null;
            var g = WalkGraphOf(L);
            m.path = g.nodes.TryGetValue(node, out var gn) ? WalkRoute(g, Pos(m), true, node, MathUtil.Dist(gn, spot) < 0.05 ? (Vec2?)null : spot) : new List<Vec2> { spot };
            m.status = StaffStatus.walking;
        }

        /// <summary>
        /// The holding row position a cage is pushed to: the nearest free one by the walk, or, for the rest of a train, the
        /// nearest to the first's (`near`). Cold and hazard goods still go to their rooms; `taken` are the positions the train has.
        /// </summary>
        static string NearestRowSlot(SimContext ctx, string sku, double fromX, Vec2? near = null, HashSet<string> taken = null)
        {
            var s = ctx.s;
            var L = ctx.L;
            string best = null;
            double bd = double.PositiveInfinity;
            foreach (var id in L.rackSlotIds)
            {
                if ((taken != null && taken.Contains(id)) || !Helpers.SlotFree(s, id)) continue;
                var def = L.slots[id];
                if (!Helpers.SlotAccepts(def, sku)) continue;
                double nx = L.nodes[def.node]?.x ?? def.x;
                double d = near != null ? Math.Abs(nx - near.Value.x) * 4 + Math.Abs(def.z - near.Value.z) : Math.Abs(nx - fromX) + Math.Abs(def.z - HUB.rowBays[0]) + def.level * 6;
                if (d < bd)
                {
                    bd = d;
                    best = id;
                }
            }
            return best;
        }

        /// <summary>
        /// Goods only the cold room or the hazard cage takes. A sorter leaves such a cage at the bank while its room is full; with
        /// the general rows full every cage waits alike, and a sorter goes on taking them as before 2.10.
        /// </summary>
        static bool SpecialRoom(string sku)
        {
            var storage = Products.Product(sku).storage;
            return storage == StorageType.cold || storage == StorageType.hazard;
        }

        /// <summary>Has a holding row position (of the cold room or the hazard cage, for goods kept there) room for this product now?</summary>
        internal static bool HasRowSlot(SimContext ctx, string sku)
        {
            var s = ctx.s;
            var L = ctx.L;
            foreach (var id in L.rackSlotIds)
                if (Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], sku)) return true;
            return false;
        }

        /// <summary>Where a pusher stands to set a cage down in `slotId`.</summary>
        static Vec2 PushSpot(SiteLayout L, string slotId)
        {
            var def = L.slots[slotId];
            if (def.kind == SlotKind.repack && L.repack != null) return L.repack.stand;
            return new Vec2(L.nodes[def.node]?.x ?? def.x, def.z);
        }

        /// <summary>A cage set down in a position: its books kept as a forklift's put-away keeps them.</summary>
        static void SetDown(SimContext ctx, StaffMember m, Pallet p, string slotId) => SetDownAt(ctx.s, ctx.L, m, p, slotId);

        static bool Held(Pallet p, StaffMember m) => p.loc is PalletWithStaff pw && pw.memberId == m.id;

        /// <summary>
        /// Everything a sorter holds goes down now: each cage of the train into its booked position (or the nearest free one
        /// of its kind, or back into a free chute lane at the bank), every booking of theirs cleared, the errand dropped.
        /// </summary>
        public static void SetDownHeld(GameState s, SiteLayout L, StaffMember m)
        {
            var held = s.pallets.Values.Filter(p => Held(p, m));
            var booked = new Dictionary<string, string>();
            if (!string.IsNullOrEmpty(m.pushing) && !string.IsNullOrEmpty(m.pushTo)) booked[m.pushing] = m.pushTo;
            if (m.train != null) foreach (var t in m.train) booked[t.id] = t.to;
            var used = new HashSet<string>();
            foreach (var p in held)
            {
                booked.TryGetValue(p.id, out var to);
                bool hasTo = !string.IsNullOrEmpty(to);
                var pool = hasTo && L.slots[to]?.kind == SlotKind.repack ? L.repackSlotIds : L.rackSlotIds;
                string slotId = hasTo && s.slots[to] != null && string.IsNullOrEmpty(s.slots[to].palletId) && !used.Contains(to) ? to : null;
                slotId ??= pool.FindFirst(id => !used.Contains(id) && Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], p.sku));
                slotId ??= L.sortSlotIds.FindFirst(id => !used.Contains(id) && Helpers.SlotFree(s, id));
                // nowhere at all (every position taken): it stays in hand for the next beat's chance
                if (slotId == null) continue;
                used.Add(slotId);
                SetDownAt(s, L, m, p, slotId);
            }
            string mine = $"push:{m.id}";
            foreach (var st in s.slots.ValuesInPlace) if (st.reservedBy == mine) st.reservedBy = null;
            if (held.All(p => !(p.loc is PalletWithStaff)))
            {
                m.pushing = null;
                m.pushTo = null;
                m.train = new List<TrainCage>();
            }
            m.gathered = new List<string>();
        }

        static void SetDownAt(GameState s, SiteLayout L, StaffMember m, Pallet p, string slotId)
        {
            var st = s.slots[slotId];
            st.palletId = p.id;
            if (st.reservedBy == $"push:{m.id}") st.reservedBy = null;
            p.loc = new PalletInSlot(slotId);
            s.metrics.pushedToday = (s.metrics.pushedToday ?? 0) + 1;
            var def = L.slots[slotId];
            // set down in a freezer row: a frozen cage's clock stops (ColdChain)
            if (def.kind == SlotKind.rack && def.zone == SlotZone.cold) ColdChain.In(p);
            if (def.kind == SlotKind.rack)
            {
                var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
                if (sh == null || sh.type == ShipmentType.inbound)
                {
                    if (sh != null)
                    {
                        sh.loaded++;
                        ForkliftSystem.StockedInbound(s, sh);
                    }
                    p.shipmentId = null;
                }
                s.metrics.putawayToday++;
                p.receivedAt = s.time;
            }
        }

        /// <summary>
        /// On the way with the train, and at the end of it: every cage set down in its position (or the nearest free one
        /// of the same kind, if its own went), and on to the next cage from here.
        /// </summary>
        static void PushBeat(SimContext ctx, StaffMember m)
        {
            var s = ctx.s;
            var L = ctx.L;
            string mine = $"push:{m.id}";
            var p = !string.IsNullOrEmpty(m.pushing) ? s.pallets[m.pushing] : null;
            var to = !string.IsNullOrEmpty(m.pushTo) ? s.slots[m.pushTo] : null;
            if (p == null || to == null || !Held(p, m))
            {
                // the lead cage or its position went: the errand is dropped, each cage still in hand set down in the nearest free position
                var items = new List<TrainCage>();
                if (p != null) items.Add(new TrainCage(p.id, m.pushTo ?? ""));
                if (m.train != null) items.AddRange(m.train);
                foreach (var t in items)
                {
                    var q = s.pallets[t.id];
                    if (q == null || !Held(q, m)) continue;
                    // (a position of its kind first: a hazard cage never goes down in a general row, nor a general one in the cold room)
                    string free = (s.slots[t.to] != null && string.IsNullOrEmpty(s.slots[t.to].palletId) ? t.to : null)
                        ?? L.rackSlotIds.FindFirst(id => Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], q.sku))
                        ?? L.sortSlotIds.FindFirst(id => Helpers.SlotFree(s, id))
                        ?? L.rackSlotIds.FindFirst(id => Helpers.SlotFree(s, id));
                    if (free != null) SetDown(ctx, m, q, free);
                }
                var ids = new List<string> { m.pushTo };
                if (m.train != null) foreach (var t in m.train) ids.Add(t.to);
                foreach (var id in ids) if (!string.IsNullOrEmpty(id) && s.slots[id]?.reservedBy == mine) s.slots[id].reservedBy = null;
                m.pushing = null;
                m.pushTo = null;
                m.train = new List<TrainCage>();
                return;
            }
            if (m.path.Count > 0)
            {
                Walk(ctx, m);
                return;
            }
            // not there (sent somewhere else meanwhile): back on the way to the position
            var spot = PushSpot(L, m.pushTo);
            if (D(m, spot) > 1.2)
            {
                var g = WalkGraphOf(L);
                var toDef = L.slots[m.pushTo];
                string node = toDef.kind == SlotKind.repack ? "rpk" : $"w:{toDef.node}";
                m.path = g.nodes.TryGetValue(node, out var gn) ? WalkRoute(g, Pos(m), m.indoor, node, MathUtil.Dist(gn, spot) < 0.05 ? (Vec2?)null : spot) : new List<Vec2> { spot };
                m.status = StaffStatus.walking;
                if (m.path.Count == 0) m.path = new List<Vec2> { spot };
                return;
            }
            // arrived: every cage of the train goes down where it was booked (or the nearest free position of its kind)
            var drops = new List<TrainCage> { new TrainCage(p.id, m.pushTo) };
            if (m.train != null) drops.AddRange(m.train);
            var used = new HashSet<string>();
            var usedOrder = new List<string>();
            foreach (var t in drops)
            {
                var q = s.pallets[t.id];
                if (q == null || !Held(q, m)) continue;
                string slotId = t.to;
                if (s.slots[slotId] == null || !string.IsNullOrEmpty(s.slots[slotId].palletId) || used.Contains(slotId))
                {
                    var def0 = L.slots[t.to];
                    slotId = def0?.kind == SlotKind.repack
                        ? L.repackSlotIds.FindFirst(id => !used.Contains(id) && Helpers.SlotFree(s, id))
                        : L.rackSlotIds.FindFirst(id => !used.Contains(id) && Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], q.sku))
                          // (none of its kind: back into a free chute at the bank, to wait there for one)
                          ?? L.sortSlotIds.FindFirst(id => !used.Contains(id) && Helpers.SlotFree(s, id));
                }
                if (slotId == null)
                {
                    // nowhere at all: this one waits in hand, the errand goes on next beat
                    m.pushing = t.id;
                    m.pushTo = t.to;
                    m.train = drops.Filter(d => d.id != t.id && s.pallets[d.id]?.loc is PalletWithStaff);
                    m.speed = 0;
                    return;
                }
                if (used.Add(slotId)) usedOrder.Add(slotId);
                if (s.slots[t.to]?.reservedBy == mine && t.to != slotId) s.slots[t.to].reservedBy = null;
                SetDown(ctx, m, q, slotId);
            }
            m.pushing = null;
            m.pushTo = null;
            m.train = new List<TrainCage>();
            m.timer = s.time;
            var def = L.slots[drops[0].to] ?? L.slots[usedOrder[0]];
            ctx.fx.Add(new SoundEffect { id = SoundId.loadClunk, x = def.x, z = def.z });
            // and on to the next cage (SortBeat), from here
            if (!(m.post is PostSort) && !(m.post is PostRepack)) m.post = new PostSort(0);
            m.status = StaffStatus.working;
            m.path = new List<Vec2>();
        }

        static void FinishSort(SimContext ctx, StaffMember m, Pallet p)
        {
            var s = ctx.s;
            var L = ctx.L;
            p.sorted = true;
            double diff = p.recordedUnits - p.units;
            if (diff != 0)
            {
                // scanned and counted: the records are right from here on
                p.recordedUnits = p.units;
                // a delivery's short or over is noted on its delivery note for the supplier to make good, as a dock
                // checker's count at the door is (StockSystem.Sorted): no stock lost here, so none for an auditor to read
                if (!StockSystem.SupplierVariance(s, p)) s.metrics.shrinkToday += diff;
            }
            // round 5: a short or over noted against the supplier, a customer return graded (StockSystem)
            StockSystem.Sorted(ctx, p, diff);
            s.metrics.sortedToday = (s.metrics.sortedToday ?? 0) + 1;
            m.sorting = null;
            m.timer = s.time;
            var def = p.loc is PalletInSlot ps ? L.slots[ps.slotId] : null;
            if (def != null)
            {
                ctx.fx.Add(new FloatEffect { x = def.x, y = def.y + 1.5, z = def.z, text = "Sorted", tone = FloatTone.info });
                // the scanner reads the label and the printer runs off the new one
                ctx.fx.Add(new SoundEffect { id = SoundId.scan, x = def.x, z = def.z });
            }
        }

        /// <summary>A damaged cage repacked at the hub's repack bench: sound again, so no claim follows it to the customer.</summary>
        static void FinishRepack(SimContext ctx, StaffMember m, Pallet p)
        {
            var s = ctx.s;
            var L = ctx.L;
            p.damaged = false;
            p.repacked = true;
            s.metrics.repackedToday = (s.metrics.repackedToday ?? 0) + 1;
            m.sorting = null;
            m.timer = s.time;
            var def = p.loc is PalletInSlot ps ? L.slots[ps.slotId] : null;
            if (def != null)
            {
                ctx.fx.Add(new FloatEffect { x = def.x, y = def.y + 1.5, z = def.z, text = "Repacked", tone = FloatTone.info });
                ctx.fx.Add(new SoundEffect { id = SoundId.scan, x = def.x, z = def.z });
            }
        }

        /// <summary>The same post for a relief: the same window at the gate or the same vehicle or door; any stand at the sort benches.</summary>
        static bool SamePost(StaffPost mine, StaffPost theirs)
        {
            if (theirs == null || theirs.kind != mine.kind) return false;
            switch (mine)
            {
                case PostGate g: return ((PostGate)theirs).slot == g.slot;
                case PostSort _: return true;
                case PostForklift f: return ((PostForklift)theirs).id == f.id;
                case PostDock d: return ((PostDock)theirs).id == d.id;
                default: return false;
            }
        }

        /// <summary>People whose shift is over (or who were let go) hand over and go home.</summary>
        static void ReleaseOutgoing(SimContext ctx, ShiftId cur)
        {
            var s = ctx.s;
            var L = ctx.L;
            double shiftEnd = ShiftStartedAt(s.time);
            double late = s.time - shiftEnd;
            foreach (var m in Members(s))
            {
                if (!Present(m.status) || (!m.dismissed && Due(s, m))) continue;
                // a cage on its way to a row goes there first
                if (!string.IsNullOrEmpty(m.pushing)) continue;
                var post = m.post;
                // relief: someone of the current shift heading for (or at) the same post
                StaffMember ReliefFor(StaffPost p) =>
                    Members(s).FindFirst(o => o != m && o.shift == cur && !o.dismissed && o.role == m.role && Present(o.status) && SamePost(p, o.post));
                if (post is PostForklift pf)
                {
                    var f = s.forklifts[pf.id];
                    if (f == null || f.driverId != m.id)
                    {
                        SendHome(s, L, m);
                        continue;
                    }
                    if (m.status == StaffStatus.working) m.status = StaffStatus.handover;
                    var relief = ReliefFor(post);
                    // the handover itself happens when the relief is standing beside the forklift (see Step)
                    if (relief != null && late < STAFF.reliefGrace) continue;
                    if (!FreeForHandover(f)) continue;
                    // Plugged in, on a shift rostered with fewer operators than forklifts: once every operator of the shift
                    // has a forklift (and not this one), the driver lets a charge under way finish and waits for a bay to
                    // come free, then unplugs it and parks it there before going home; with no bay free by then it stays
                    // plugged in. (TaskSystem's LeaveCharger, spelled out.)
                    if (relief == null && !string.IsNullOrEmpty(f.chargerId) && f.brokenUntil <= s.time && LeftUncrewed(s, cur, f) != false)
                    {
                        bool settled = LeftUncrewed(s, cur, f) == true;
                        bool charging = f.steps.At(f.stepIndex) is StepCharge && f.battery < (f.chargeTarget != 0 ? f.chargeTarget : FORKLIFT.chargeTarget);
                        bool bay = FreeBay(s, L, f);
                        if ((!settled || charging || !bay) && late < STAFF.reliefGrace) continue;
                        if (settled && bay)
                        {
                            var c = s.chargers[f.chargerId];
                            if (c != null && c.forkliftId == f.id) c.forkliftId = null;
                            f.chargerId = null;
                            f.chargeTarget = 0;
                            f.steps = new List<ForkliftStep>();
                            f.stepIndex = 0;
                            f.stepProgress = 0;
                            f.idleSince = Math.Min(f.idleSince, s.time - 2);
                            continue;
                        }
                    }
                    // Holding position for the player with nobody to take over: the hold ends and the driver parks it
                    // before going home (TaskSystem's HoldingPosition, spelled out).
                    if (f.manual && f.holdX != null && string.IsNullOrEmpty(f.parkedAt) && string.IsNullOrEmpty(f.chargerId) && f.brokenUntil <= s.time)
                    {
                        f.manual = false;
                        f.holdX = null;
                        f.idleSince = Math.Min(f.idleSince, s.time - 2);
                        Helpers.Notify(ctx, NotificationSeverity.info, $"{f.id} parked at the shift change", $"Nobody came to take over from {m.name}, so it stopped holding position and was parked.", new EntityRef(EntityKind.forklift, f.id));
                        continue;
                    }
                    // Its last job only just done, standing where it set the pallet down, with nobody to take over (at the
                    // end of the shift, or leaving during it): the driver parks it in a free bay before going home (the
                    // idle parking, at once; a bay booked for it ends the wait), as above. Left on the cross aisle with
                    // nobody aboard it would stand in the way of the forklifts still at work, for hours. With no bay free
                    // it is left where it stands.
                    if (relief == null && string.IsNullOrEmpty(f.parkedAt) && string.IsNullOrEmpty(f.chargerId) && f.brokenUntil <= s.time && FreeBay(s, L, f))
                    {
                        f.idleSince = Math.Min(f.idleSince, s.time - 2);
                        continue;
                    }
                    Alight(s, m, f);
                    continue;
                }
                if (post is PostDock || post is PostGate || post is PostSort)
                {
                    var relief = ReliefFor(post);
                    if (relief != null && relief.status == StaffStatus.working) SendHome(s, L, m);
                    else if (relief == null && late > 2 * SIM_SECONDS_PER_GAME_MINUTE) SendHome(s, L, m);
                    else if (late > STAFF.reliefGrace) SendHome(s, L, m);
                    continue;
                }
                SendHome(s, L, m);
            }
        }

        /// <summary>
        /// Will `f` stand without an operator this shift? False on a shift rostered with as many operators as forklifts;
        /// true once every operator of the shift on site has a forklift and none has this one; null while that is not settled.
        /// </summary>
        static bool? LeftUncrewed(GameState s, ShiftId cur, Forklift f)
        {
            int want = Wanted(s, cur, StaffRole.@operator);
            if (want >= s.forklifts.Count) return false;
            int claimed = 0;
            foreach (var o in Members(s))
            {
                if (o.shift != cur || o.dismissed || o.role != StaffRole.@operator || !Present(o.status) || !(o.post is PostForklift op)) continue;
                if (op.id == f.id) return false;
                claimed++;
            }
            return claimed >= want ? true : (bool?)null;
        }

        /// <summary>A parking bay `f` could be parked in: nobody booked on it and no forklift standing in it.</summary>
        static bool FreeBay(GameState s, SiteLayout L, Forklift f)
        {
            var all = s.forklifts.Values;
            return L.parkSpots.Any(p => !all.Any(o => o != f && (o.parkedAt == "P:" + Js.S(p.x) || (Math.Abs(o.x - p.x) < 1.2 && Math.Abs(o.z - p.z) < 2.2))));
        }

        static void Alight(GameState s, StaffMember m, Forklift f)
        {
            m.status = StaffStatus.alighting;
            m.timer = s.time;
            f.driverId = null;
            f.@operator = "No operator";
            m.x = m.prevX = f.x;
            m.z = m.prevZ = f.z;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Moving and the short beats (boarding, climbing off)
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A moving forklift close ahead (or right beside) a walker.</summary>
        static string TrafficAhead(GameState s, StaffMember m, double dx, double dz)
        {
            if (!m.indoor) return null;
            double l = MathUtil.Hypot(dx, dz);
            if (l == 0 || double.IsNaN(l)) l = 1;
            double ux = dx / l;
            double uz = dz / l;
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (f.speed < 0.2) continue;
                double ox = f.x - m.x;
                double oz = f.z - m.z;
                double d = MathUtil.Hypot(ox, oz);
                if (d > STAFF.yieldDistance + 1.6) continue;
                double ahead = ox * ux + oz * uz;
                double lateral = Math.Abs(-ox * uz + oz * ux);
                // in our way, or heading at us
                double dd = d != 0 && !double.IsNaN(d) ? d : 1;
                double toward = (JsMath.Cos(f.heading) * -ox + JsMath.Sin(f.heading) * -oz) / dd;
                if ((ahead > -0.4 && ahead < STAFF.yieldDistance + 1.2 && lateral < 1.7) || (d < 2.4 && toward > 0.3)) return f.id;
            }
            return null;
        }

        static bool Walk(SimContext ctx, StaffMember m)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            if (m.path.Count == 0)
            {
                m.speed = 0;
                return true;
            }
            var target = m.path[0];
            double dx = target.x - m.x;
            double dz = target.z - m.z;
            double d = MathUtil.Hypot(dx, dz);
            if (d < 0.05)
            {
                m.path.RemoveAt(0);
                return m.path.Count == 0;
            }
            string yieldTo = m.blockedFor < STAFF.giveWayAfter ? TrafficAhead(s, m, dx, dz) : null;
            if (yieldTo != null)
            {
                if (string.IsNullOrEmpty(m.yieldTo)) m.yieldSince = s.time;
                m.yieldTo = yieldTo;
                m.speed = 0;
                m.blockedFor += dt;
                return false;
            }
            if (m.blockedFor >= STAFF.giveWayAfter) m.blockedFor = Math.Max(0, m.blockedFor - dt * 0.5);
            else m.blockedFor = 0;
            m.yieldTo = null;
            m.heading = MathUtil.ApproachAngle(m.heading, JsMath.Atan2(dz, dx), STAFF.turnRate * dt);
            // rain, snow and heat slow a walk across the yard; indoors the pace is the same in any weather
            m.speed = Math.Min(STAFF.walkSpeed * (EffectsOf(m).walk ?? 1) * (m.indoor ? 1 : ctx.mods.walk), m.speed + 3 * dt);
            double step = Math.Min(m.speed * dt, d);
            m.x += (dx / d) * step;
            m.z += (dz / d) * step;
            m.stride += step;
            m.indoor = InsideBuilding(m.x, m.z);
            if (step >= d - 1e-6) m.path.RemoveAt(0);
            return m.path.Count == 0;
        }

        /// <summary>Face something while standing.</summary>
        static void Face(StaffMember m, double heading, double dt) => m.heading = MathUtil.ApproachAngle(m.heading, heading, STAFF.turnRate * dt);

        static void Step(SimContext ctx, StaffMember m, ShiftId cur)
        {
            var s = ctx.s;
            var L = ctx.L;
            double dt = ctx.dt;
            m.prevX = m.x;
            m.prevZ = m.z;
            m.prevHeading = m.heading;
            // a cage on its way to a row goes there whatever else happened to its pusher (a shift change, a break)
            if (!string.IsNullOrEmpty(m.pushing) && m.status != StaffStatus.offsite && m.status != StaffStatus.leaving)
            {
                PushBeat(ctx, m);
                return;
            }
            switch (m.status)
            {
                case StaffStatus.offsite:
                    return;
                case StaffStatus.leaving:
                    if (Walk(ctx, m))
                    {
                        // someone let go stays on the books at home for a day (see SyncRoster); the car goes with them
                        m.status = StaffStatus.offsite;
                        m.onSiteSince = NOT_ON_SITE;
                        m.post = null;
                        m.bay = null;
                    }
                    return;
                case StaffStatus.alighting:
                {
                    m.speed = 0;
                    if (s.time - m.timer >= STAFF.boardSeconds)
                    {
                        var f = m.post is PostForklift pf ? s.forklifts[pf.id] : null;
                        if (f != null)
                        {
                            var spot = BoardingSpot(L, f);
                            Place(m, new Vec2(spot.x + JsMath.Cos(f.heading) * 0.7, spot.z + JsMath.Sin(f.heading) * 0.7), m.heading);
                        }
                        // the relief climbs aboard
                        var relief = f != null ? Members(s).FindFirst(o => o != m && o.post is PostForklift op && op.id == f.id && o.status == StaffStatus.waiting) : null;
                        if (relief != null)
                        {
                            relief.status = StaffStatus.boarding;
                            relief.timer = s.time;
                        }
                        // climbed off for a rest break: to the break area, not home (StaffBreaks)
                        if (OnBreak(s, m)) GoTo(s, L, m, new PostBreak(BreakSlot(s, m)));
                        else SendHome(s, L, m);
                    }
                    return;
                }
                case StaffStatus.boarding:
                {
                    m.speed = 0;
                    var f = m.post is PostForklift pf ? s.forklifts[pf.id] : null;
                    if (f == null)
                    {
                        m.status = StaffStatus.idle;
                        m.post = null;
                        return;
                    }
                    Face(m, JsMath.Atan2(f.z - m.z, f.x - m.x), dt);
                    if (s.time - m.timer >= STAFF.boardSeconds)
                    {
                        if (!string.IsNullOrEmpty(f.driverId) && f.driverId != m.id)
                        {
                            m.status = StaffStatus.waiting;
                            return;
                        }
                        // one parked for a rest break has been driven this shift already: no second walk-round (StaffBreaks)
                        bool inUse = !string.IsNullOrEmpty(f.breakOf);
                        Seat(s, m, f);
                        // the first operator of the shift aboard walks round it before driving it (PreUseCheck)
                        if (!inUse) PreUseCheck.Begin(ctx, f, m);
                    }
                    return;
                }
                case StaffStatus.working:
                case StaffStatus.handover:
                {
                    if (m.post is PostForklift pf)
                    {
                        var f = s.forklifts[pf.id];
                        if (f == null || f.driverId != m.id)
                        {
                            m.status = StaffStatus.idle;
                            m.post = null;
                            return;
                        }
                        m.x = f.x;
                        m.z = f.z;
                        m.heading = f.heading;
                        m.indoor = true;
                        m.speed = f.speed;
                        return;
                    }
                    if (m.post is PostSort || m.post is PostRepack)
                    {
                        SortBeat(ctx, m);
                        return;
                    }
                    if (m.path.Count > 0)
                    {
                        Walk(ctx, m);
                        return;
                    }
                    m.speed = 0;
                    if (m.post is PostDock) Face(m, Math.PI / 2, dt);
                    else if (m.post is PostGate pg) Face(m, pg.slot == 0 ? Math.PI : Math.PI * 0.75, dt);
                    return;
                }
                case StaffStatus.arriving:
                case StaffStatus.walking:
                case StaffStatus.idle:
                case StaffStatus.waiting:
                {
                    var post = m.post;
                    // follow a forklift that has moved since we set off
                    if (post is PostForklift pf0 && s.tick % 15 == 7)
                    {
                        var f0 = s.forklifts[pf0.id];
                        var spot = f0 != null ? MeetingSpot(L, f0) : null;
                        if (spot != null)
                        {
                            var end = m.path.Count > 0 ? m.path[m.path.Count - 1] : Pos(m);
                            if (MathUtil.Dist(end, spot.Value) > 1.0) GoTo(s, L, m, post, StaffStatus.walking);
                        }
                    }
                    bool done = Walk(ctx, m);
                    if (!done) return;
                    m.speed = 0;
                    if (post == null)
                    {
                        if (m.status == StaffStatus.arriving) m.status = StaffStatus.idle;
                        return;
                    }
                    if (post is PostBreak)
                    {
                        if (m.status == StaffStatus.arriving || m.status == StaffStatus.walking) m.status = StaffStatus.idle;
                        double tx = m.x < BREAK_TABLE.x - 1 ? BREAK_TABLE.x - 0.6 : m.x > BREAK_TABLE.x + 1 ? BREAK_TABLE.x + 0.6 : m.x;
                        Face(m, JsMath.Atan2(BREAK_TABLE.z - m.z, tx - m.x + 1e-3), dt);
                        return;
                    }
                    if (post is PostOffice po)
                    {
                        // at the door of the office block: in and along the corridor to their desk; at the desk: sit down and work
                        var desk = OfficeDesks.OfficeDeskAt(po.slot);
                        if (D(m, desk.Pos) < 0.3)
                        {
                            m.status = StaffStatus.working;
                            m.timer = s.time;
                            SitAtDesk(m);
                        }
                        else
                        {
                            m.status = StaffStatus.walking;
                            var path = new List<Vec2> { OfficeDesks.OFFICE_DOOR_IN };
                            path.AddRange(OfficeDesks.DeskRoute(desk));
                            m.path = path;
                        }
                        return;
                    }
                    if (post is PostDock || post is PostGate || post is PostSort || post is PostRepack)
                    {
                        m.status = StaffStatus.working;
                        m.timer = s.time;
                        return;
                    }
                    // beside the forklift
                    var f = s.forklifts[((PostForklift)post).id];
                    if (f == null)
                    {
                        m.post = null;
                        m.status = StaffStatus.idle;
                        return;
                    }
                    var meet = MeetingSpot(L, f);
                    if (meet == null || D(m, meet.Value) > 1.2) return; // still out working, or it moved: the re-route above catches up
                    Face(m, JsMath.Atan2(f.z - m.z, f.x - m.x), dt);
                    var driver = DriverOf(s, f);
                    if (driver == null)
                    {
                        if (FreeForHandover(f) || f.steps.At(f.stepIndex) is StepCharge || f.steps.Count == 0)
                        {
                            m.status = StaffStatus.boarding;
                            m.timer = s.time;
                        }
                        else m.status = StaffStatus.waiting;
                        return;
                    }
                    m.status = StaffStatus.waiting;
                    // the outgoing driver hands over once the forklift is free and their shift is over
                    if (driver.shift != cur && FreeForHandover(f) && (driver.status == StaffStatus.working || driver.status == StaffStatus.handover)) Alight(s, driver, f);
                    return;
                }
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Wages
        // -------------------------------------------------------------------------------------------------------------

        static void PayWages(SimContext ctx)
        {
            var s = ctx.s;
            double dt = ctx.dt;
            var st = s.staffing;
            int day = Format.DayOf(s.time);
            if (day != st.wageDay)
            {
                st.wageDay = day;
                st.wagesToday = 0;
                st.hoursToday = 0;
            }
            double rate = 0;
            int here = 0;
            // the real books (Config/Business) split the wage bill: agency temps and the office apart from the floor
            var biz = Business.On(s) ? BusinessSystem.Biz(s) : null;
            double agency = 0, office = 0;
            foreach (var m in Members(s))
            {
                if (m.status == StaffStatus.offsite) continue;
                double w = Pay.Wage(s, m);
                rate += w;
                here++;
                if (biz == null) continue;
                if (m.agency == true) agency += w;
                else if (Office.IsOfficeRole(m.role)) office += w;
            }
            if (biz != null)
            {
                biz.agencyWages += agency / GAME_HOUR * dt;
                biz.officeWages += office / GAME_HOUR * dt;
                // the employer's on-costs on the company's own people (an agency temp's rate has them already)
                biz.acc[BizLine.onCosts] = biz.acc.Get(BizLine.onCosts) + (rate - agency) * Business.PAYROLL.onCosts / GAME_HOUR * dt;
            }
            st.hoursToday = (st.hoursToday ?? 0) + (here * dt) / GAME_HOUR;
            double amount = (rate / GAME_HOUR) * dt;
            st.wageAccumulator += amount;
            st.wagesToday += amount;
            st.wagesTotal += amount;
            if (st.wageAccumulator >= 25)
            {
                double due = Math.Floor(st.wageAccumulator);
                st.wageAccumulator -= due;
                var e = s.economy;
                // the real books pay the payroll at midnight: a cost of the day now, the cash then (BusinessSystem.CloseDay)
                if (biz != null)
                {
                    biz.wagesOwed += due;
                    biz.timing += due;
                }
                else e.cash -= due;
                e.costsToday += due;
                e.costsTotal += due;
                e.wagesPaidToday += due;
                // (the real books list the payroll once, when it is paid)
                if (biz != null) return;
                var last = e.ledger.Last();
                if (last != null && last.kind == LedgerKind.cost && last.label == "Wages" && s.time - last.t < 60)
                {
                    last.amount -= due;
                    last.t = s.time;
                }
                else Helpers.AddLedger(ctx, LedgerKind.cost, -due, "Wages");
            }
        }

        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            if (s.staff == null || s.staffing == null) return;
            var cur = ShiftAt(s.time);
            if (s.tick % 15 == 0)
            {
                SyncRoster(s);
                // call the crews that are due
                foreach (var m in Members(s)) if (m.status == StaffStatus.offsite && Due(s, m)) Arrive(s, L, m);
                // staggered rest breaks: over, and starting (StaffBreaks)
                RestBreaks(ctx, cur);
                AssignPosts(ctx, cur);
                ReleaseOutgoing(ctx, cur);
            }
            foreach (var m in Members(s))
            {
                Step(ctx, m, cur);
                GainExperience(ctx, m);
            }
            // pre-use checks that are done, and what they found (PreUseCheck)
            PreUseCheck.Run(ctx);
            PayWages(ctx);
            // keep each forklift's operator name in step with who is aboard
            if (s.tick % 30 == 0)
            {
                foreach (var f in s.forklifts.ValuesInPlace)
                {
                    var d = DriverOf(s, f);
                    f.@operator = d != null && (d.status == StaffStatus.working || d.status == StaffStatus.handover) ? d.name : "No operator";
                    if (!string.IsNullOrEmpty(f.driverId) && d == null) f.driverId = null;
                }
            }
        }

        /// <summary>What each office role is up to at its desk, for the activity line.</summary>
        static readonly Dictionary<StaffRole, string> OFFICE_DOING = new Dictionary<StaffRole, string>
        {
            [StaffRole.manager] = "running the shifts",
            [StaffRole.logistics] = "booking in deliveries, processing orders and sending tracking",
            [StaffRole.accountant] = "chasing invoices and disputing penalties",
            [StaffRole.it] = "reconciling stock records",
            [StaffRole.sales] = "talking to clients",
            [StaffRole.hr] = "planning rotas, rest days and return-to-work talks",
            [StaffRole.safety] = "updating the risk assessments",
        };

        /// <summary>"Dock 2" or "Inbound door 1", from the dock's own record (or its id, for one no longer there).</summary>
        static string DoorName(GameState s, string dockId)
        {
            var d = s.docks[dockId];
            return d != null ? DockName(d) : $"Dock {(dockId.Length > 1 ? dockId.Substring(1) : "")}";
        }

        /// <summary>One line on what someone is doing right now.</summary>
        public static string StaffActivity(GameState s, StaffMember m)
        {
            string Where(StaffPost p)
            {
                switch (p)
                {
                    case null: return "";
                    case PostForklift pf: return pf.id;
                    case PostDock pd: return DoorName(s, pd.id);
                    case PostGate pg: return pg.slot == 0 ? "the gate booth" : "the entry barrier";
                    case PostOffice _: return "the office";
                    case PostSort _: return "the sorting area";
                    case PostRepack _: return "the repack bench";
                    default: return "the break area";
                }
            }
            switch (m.status)
            {
                case StaffStatus.offsite:
                    if ((m.injuredUntil ?? -1) > s.time) return $"Off work after an accident, back {Format.ClockString(m.injuredUntil.Value)} tomorrow";
                    if (WarningSystem.Away(s, m))
                        return m.off == StaffOff.rest
                            ? $"On a rest day: back for the next {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift after {Format.ClockString(m.offUntil.Value)}"
                            : m.off == StaffOff.course
                                ? $"Away on a course: back for the next {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift after {Format.ClockString(m.offUntil.Value)}"
                                : $"Off sick: back for the next {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift after {Format.ClockString(m.offUntil.Value)}";
                    return m.dismissed ? "At home, off the roster" : $"Off duty until the {SHIFT_BY_ID[m.shift].label.ToLowerInvariant()} shift";
                case StaffStatus.arriving:
                {
                    string from = (m.bay ?? 0) < 0 ? "the road (the car park was full)" : "the car park";
                    return m.role == StaffRole.clerk ? $"Walking in from {from} to the gate" : Office.IsOfficeRole(m.role) ? $"Walking from {from} to the office" : $"Walking in from {from}";
                }
                case StaffStatus.walking:
                    if (m.post is PostForklift wf) return $"Walking to {wf.id} to take it over";
                    if (m.post is PostBreak) return OnBreak(s, m) ? $"Off for their rest break, back at {Format.ClockString(m.restUntil.Value)}" : "Walking to the break area";
                    return $"Walking to {Where(m.post)}";
                case StaffStatus.waiting:
                {
                    var f = m.post is PostForklift pf ? s.forklifts[pf.id] : null;
                    var d = f != null ? DriverOf(s, f) : null;
                    return d != null ? $"Waiting to take over {f.id} from {d.name.Split(' ')[0]}" : $"Waiting for {Where(m.post)}";
                }
                case StaffStatus.boarding:
                    return $"Climbing onto {Where(m.post)}";
                case StaffStatus.alighting:
                    return $"Handing {Where(m.post)} over";
                case StaffStatus.handover:
                {
                    var f = m.post is PostForklift pf ? s.forklifts[pf.id] : null;
                    return !string.IsNullOrEmpty(f?.taskId) ? $"Finishing the job in hand on {f.id} before handing over" : $"Parking {f?.id ?? "the forklift"} to hand it over";
                }
                case StaffStatus.working:
                {
                    if (m.post is PostForklift pf)
                    {
                        var f = s.forklifts[pf.id];
                        if (f == null) return "Driving";
                        if (PreUseCheck.Checking(s, f)) return $"Walking round {f.id}: its pre-use check";
                        if (!string.IsNullOrEmpty(f.chargerId) && f.steps.At(f.stepIndex) is StepCharge) return $"Charging {f.id}";
                        return !string.IsNullOrEmpty(f.taskId) ? $"Driving {f.id}" : $"On {f.id}, waiting for work";
                    }
                    if (m.post is PostDock pd)
                    {
                        var d = s.docks[pd.id];
                        var t = d?.truckId != null ? s.trucks[d.truckId] : null;
                        string door = DoorName(s, pd.id);
                        if (t != null && d.conveyor == DockConveyor.fitted && t.direction == TruckDirection.inbound) return $"Unloading {t.id} onto the conveyor at {door}";
                        return t != null ? $"Checking pallets for {t.id} at {door}" : $"By the door at {door}";
                    }
                    if (m.post is PostGate pg) return pg.slot == 0 ? "Checking trucks in and out at the gate booth" : "Running the fast lane at the barrier";
                    // (away from their desk for a while: the office's day, round 7)
                    if (m.post is PostOffice) return OfficeDay.Doing(s, m, s.time) ?? $"At their desk in the site office: {(OFFICE_DOING.TryGetValue(m.role, out var doing) ? doing : "working")}";
                    if (m.post is PostSort) return !string.IsNullOrEmpty(m.sorting) ? $"Scanning and labelling {m.sorting} in the sorting area" : "At the sort benches, waiting for a delivery";
                    if (m.post is PostRepack) return !string.IsNullOrEmpty(m.sorting) ? $"Repacking {m.sorting} at the repack bench" : "At the repack bench";
                    return "Working";
                }
                case StaffStatus.idle:
                    if (OnBreak(s, m)) return $"On their rest break until {Format.ClockString(m.restUntil.Value)}";
                    // the start-of-shift briefing (round 8)
                    if (BriefingSystem.InBriefing(s, m)) return BriefingSystem.Doing(s, m);
                    return m.role == StaffRole.clerk ? "Waiting by the gate booth" : "In the break area";
                case StaffStatus.leaving:
                    return (m.bay ?? 0) < 0 ? "Going home: walking out to the car on the road" : "Going home";
            }
            return "";
        }
    }
}
