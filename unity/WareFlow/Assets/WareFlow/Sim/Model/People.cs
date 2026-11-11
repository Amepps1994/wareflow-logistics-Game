using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Staff & shifts
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>The floor: forklift operator (orange vest), dock checker (lime), gate clerk (blue) or sorter (yellow). They work the three shifts.</summary>
    public enum FloorRole { @operator, checker, clerk, sorter }

    /// <summary>
    /// The site office (config/office): the operations manager, logistics coordinators, accountants, IT technicians and
    /// account managers, and (round 7, appended so older saves read the same) the HR advisor and the health and safety
    /// advisor. They work the day shift at a desk in the office building.
    /// </summary>
    public enum OfficeRole { manager, logistics, accountant, it, sales, hr, safety }

    /// <summary>A floor role or an office role (the original's `FloorRole | OfficeRole`).</summary>
    public enum StaffRole { @operator, checker, clerk, sorter, manager, logistics, accountant, it, sales, hr, safety }

    public static class StaffRoles
    {
        public static bool IsFloor(StaffRole r) => r <= StaffRole.sorter;
        public static bool IsOffice(StaffRole r) => r >= StaffRole.manager;
        public static FloorRole AsFloor(StaffRole r) => (FloorRole)(int)r;
        public static OfficeRole AsOffice(StaffRole r) => (OfficeRole)((int)r - (int)StaffRole.manager);
        public static StaffRole Of(FloorRole r) => (StaffRole)(int)r;
        public static StaffRole Of(OfficeRole r) => (StaffRole)((int)r + (int)StaffRole.manager);

        public static readonly FloorRole[] Floor = { FloorRole.@operator, FloorRole.checker, FloorRole.clerk, FloorRole.sorter };
        public static readonly OfficeRole[] Office = { OfficeRole.manager, OfficeRole.logistics, OfficeRole.accountant, OfficeRole.it, OfficeRole.sales, OfficeRole.hr, OfficeRole.safety };
    }

    /// <summary>Day 06–14, evening 14–22, night 22–06.</summary>
    public enum ShiftId { day, evening, night }

    /// <summary>A personal strength each member of staff has for life (see TRAITS in config/staff).</summary>
    public enum StaffTraitId
    {
        leadFoot, steadyHands, ecoDriver, quickCounter, fastTypist, nightOwl, quickLearner, briskWalker, veteran,
        /// <summary>Office staff: their work goes further.</summary>
        organiser,
        /// <summary>Sorters: scan and label pallets faster.</summary>
        sharpEye,
    }

    public enum StaffStatus
    {
        /// <summary>At home, off the clock.</summary>
        offsite,
        /// <summary>Walking in from the car park.</summary>
        arriving,
        /// <summary>On site, walking to a post.</summary>
        walking,
        /// <summary>Beside a forklift, waiting to take it over.</summary>
        waiting,
        /// <summary>Climbing onto a forklift.</summary>
        boarding,
        /// <summary>At the post: driving, checking at a dock door, at the gate booth.</summary>
        working,
        /// <summary>On site with nothing to do right now (break area).</summary>
        idle,
        /// <summary>Operator finishing the job in hand before handing the forklift over.</summary>
        handover,
        /// <summary>Climbing off a forklift at the end of a shift.</summary>
        alighting,
        /// <summary>Walking out to the car park.</summary>
        leaving,
    }

    /// <summary>Where a member of staff is heading or working.</summary>
    public abstract class StaffPost
    {
        [JsonProperty(Order = -2)] public abstract string kind { get; }
    }

    public sealed class PostForklift : StaffPost
    {
        public override string kind => "forklift";
        public string id;
        public PostForklift() { }
        public PostForklift(string id) => this.id = id;
    }

    public sealed class PostDock : StaffPost
    {
        public override string kind => "dock";
        public string id;
        public PostDock() { }
        public PostDock(string id) => this.id = id;
    }

    public sealed class PostGate : StaffPost
    {
        public override string kind => "gate";
        public int slot;
        public PostGate() { }
        public PostGate(int slot) => this.slot = slot;
    }

    public sealed class PostBreak : StaffPost
    {
        public override string kind => "break";
        public int slot;
        public PostBreak() { }
        public PostBreak(int slot) => this.slot = slot;
    }

    /// <summary>A desk in the site office (office roles): its number in the office block (layout/officeDesks).</summary>
    public sealed class PostOffice : StaffPost
    {
        public override string kind => "office";
        public int slot;
        public PostOffice() { }
        public PostOffice(int slot) => this.slot = slot;
    }

    /// <summary>A stand at the sort benches, by lane `slot` of the sorting area (sorters).</summary>
    public sealed class PostSort : StaffPost
    {
        public override string kind => "sort";
        public int slot;
        public PostSort() { }
        public PostSort(int slot) => this.slot = slot;
    }

    /// <summary>The stand at the hub's repack bench (a sorter repacking a damaged cage).</summary>
    public sealed class PostRepack : StaffPost
    {
        public override string kind => "repack";
    }

    /// <summary>A cage in a sorter's train and the position it goes to.</summary>
    public sealed class TrainCage
    {
        public string id;
        public string to;
        public TrainCage() { }
        public TrainCage(string id, string to)
        {
            this.id = id;
            this.to = to;
        }
    }

    public sealed partial class StaffMember
    {
        public string id;
        public string name;
        public StaffRole role;
        public ShiftId shift;
        public StaffStatus status;
        public double x;
        public double z;
        public double heading;
        public double prevX;
        public double prevZ;
        public double prevHeading;
        /// <summary>Waypoints still ahead on the current walk (empty when standing).</summary>
        public List<Vec2> path = new List<Vec2>();
        /// <summary>Walking speed right now (0 while standing).</summary>
        public double speed;
        /// <summary>Metres walked (drives the walk animation).</summary>
        public double stride;
        public StaffPost post;
        /// <summary>Inside the warehouse.</summary>
        public bool indoor;
        /// <summary>The cage this member is pushing (a hub's sorter) and the position it goes to (staffSystem porter).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string pushing;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string pushTo;
        /// <summary>The rest of the cage train behind it, each with its position.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<TrainCage> train;
        /// <summary>Scanned cages still at their chutes, waiting for this sorter's train to be pushed.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> gathered;
        /// <summary>Start of the current timed beat (boarding, alighting).</summary>
        public double timer;
        /// <summary>Vehicle they stopped for, while it passes.</summary>
        public string yieldTo;
        /// <summary>When they last stopped to give way (sim time). A stop with the forklift already close is a near miss (safetySystem).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? yieldSince;
        /// <summary>Sim seconds stopped for traffic (they step through after a while).</summary>
        public double blockedFor;
        /// <summary>Sim time they arrived on site for this visit, or -1 when at home.</summary>
        public double onSiteSince;
        /// <summary>
        /// Taken off the roster: goes home at the end of this visit (or stays at home) and is brought back first if the
        /// shift grows again within a day (STAFF.rehireHours), then struck off.
        /// </summary>
        public bool dismissed;
        /// <summary>Sim time they were taken off the roster (-1 while on it).</summary>
        public double dismissedAt;
        /// <summary>Their personal strength, fixed when they are hired.</summary>
        public StaffTraitId trait;
        /// <summary>Game hours worked at their post: sets their skill level (rookie, skilled, expert), training adds to it.</summary>
        public double xp;
        /// <summary>A sorter: the pallet they are scanning in the sorting area, if any.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string sorting;
        /// <summary>Where their car is this visit: a bay of the car park (layout/carPark), -1 on the public road; absent at home.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? bay;
        /// <summary>Taken on from an agency for the peak season (config/peak): paid a premium, let go when it is over.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? agency;
        /// <summary>Sim time of their last near miss with a forklift (systems/safetySystem).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? nearMissAt;
        /// <summary>Off work after an accident until this sim time.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? injuredUntil;
        /// <summary>Away from work until this sim time (their shift runs without them), and why: off sick (WarningSystem) or a rest day (MoraleSystem).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? offUntil;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public StaffOff? off;
        /// <summary>
        /// When a rest day (MoraleSystem) or a course (CourseSystem) starts: the start of the shift they take off, so they work
        /// the rest of the shift they are on. Missing: away from when offUntil was set (a sick call).
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? offFrom;
        /// <summary>An Expert's strain from shifts at a site that looks after its crews badly (MoraleSystem); missing at none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? strain;
        /// <summary>They have handed in their notice: they leave once home after this sim time (the end of their next shift).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? noticeUntil;
        /// <summary>Raises given to keep them, in dollars per hour before the shift premium (MoraleSystem).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? raise;
        /// <summary>A second strength learnt on a course (Config.Courses), on top of their own trait; missing until they take one.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public StaffTraitId? course;
        /// <summary>
        /// Their rest break (Config.Operations BREAKS): the sim time their last one started (one a shift), and the time it
        /// ends while they are on it. Missing until their first.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? restedAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? restUntil;
        /// <summary>
        /// Promoted to lead their shift (Config.Leads; round 7): one per shift, on the floor, paid LEADS.pay an hour more.
        /// Missing for everyone else, so a save from before it reads the same.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? lead;
    }

    /// <summary>Why someone is away from their shift (StaffMember.off): off sick, a rest day, or away on a course (Config.Courses).</summary>
    public enum StaffOff { sick, rest, course }

    /// <summary>Agency temps standing in for one shift in one floor role (a sick call's cover, WarningSystem), until a sim time.</summary>
    public sealed class AgencyCover
    {
        public ShiftId shift;
        public FloorRole role;
        public int count;
        public double until;
    }

    public sealed class StaffRoster
    {
        /// <summary>Crew every forklift on every shift (operator counts follow the fleet).</summary>
        public bool autoCrew;
        /// <summary>People per shift and floor role (operator counts apply while autoCrew is off).</summary>
        public Dictionary<ShiftId, Dictionary<FloorRole, int>> counts = new Dictionary<ShiftId, Dictionary<FloorRole, int>>();
    }

    public sealed partial class Staffing
    {
        public StaffRoster roster = new StaffRoster();
        /// <summary>Desks filled in the site office, per office role (they work the day shift); missing in a save from before the office.</summary>
        public Dictionary<OfficeRole, int> office = new Dictionary<OfficeRole, int>();
        /// <summary>Agency crews taken on for the peak season (config/peak); missing in a save from before the peak.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? agency;
        /// <summary>Last staff number handed out (ST-001…).</summary>
        public int seq;
        public double wagesToday;
        public double wagesTotal;
        /// <summary>Wages accrued but not booked on the ledger yet.</summary>
        public double wageAccumulator;
        /// <summary>Day number `wagesToday` belongs to.</summary>
        public int wageDay;
        /// <summary>Hours worked on site today, everyone together (labour hours, for the moves per labour hour); missing in a save from before it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? hoursToday;
        /// <summary>Agency temps called in to cover sick calls (WarningSystem), each until its shift ends; missing while there are none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<AgencyCover> cover;
    }
}
