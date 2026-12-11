using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Trucks
    // -----------------------------------------------------------------------------------------------------------------

    public enum TruckKind { van, box, semi }

    public enum TruckStatus
    {
        /// <summary>Booked, still off the map.</summary>
        scheduled,
        /// <summary>Booked and running late, off the map.</summary>
        delayed,
        /// <summary>On the public road heading for the gate.</summary>
        approaching,
        waitingAtGate,
        /// <summary>Parked in staging waiting for a dock (or, at a hub, on the north dock lane for the inbound door it is queued for).</summary>
        queued,
        movingToDock,
        /// <summary>Reversing onto the dock.</summary>
        docking,
        loading,
        unloading,
        /// <summary>Docked but blocked (no stock, storage full, held).</summary>
        waiting,
        leaving,
        /// <summary>Left the site with an outbound load.</summary>
        inTransit,
        completed,
    }

    public enum TruckDirection { inbound, outbound }

    /// <summary>Where the truck is going right now (drives the route builder).</summary>
    public abstract class TruckGoal
    {
        [JsonProperty(Order = -2)] public abstract string kind { get; }
    }

    public sealed class TruckGoalNone : TruckGoal
    {
        public override string kind => "none";
    }

    public sealed class TruckGoalGate : TruckGoal
    {
        public override string kind => "gate";
    }

    public sealed class TruckGoalDock : TruckGoal
    {
        public override string kind => "dock";
        public string dockId;
        public TruckGoalDock() { }
        public TruckGoalDock(string dockId) => this.dockId = dockId;
    }

    public sealed class TruckGoalStall : TruckGoal
    {
        public override string kind => "stall";
        public int stall;
        public TruckGoalStall() { }
        public TruckGoalStall(int stall) => this.stall = stall;
    }

    public sealed class TruckGoalExit : TruckGoal
    {
        public override string kind => "exit";
    }

    /// <summary>What happens when the end of the path is reached.</summary>
    public enum OnArrive { gateStop, stallPark, dockApproach, docked, exitGate, despawn, none }

    public sealed class TruckMotion
    {
        /// <summary>Polyline the lead point follows.</summary>
        public List<Vec2> path = new List<Vec2>();
        /// <summary>Cumulative lengths for `path`.</summary>
        public List<double> cum = new List<double>();
        /// <summary>Distance of the lead point along the path.</summary>
        public double s;
        /// <summary>When true the rear of the vehicle leads (reversing).</summary>
        public bool reverse;
        public OnArrive onArrive;
        /// <summary>Stop before this distance along the path (exit gate check), or -1.</summary>
        public double holdAt;
        /// <summary>True while the alignment assist should pull the chain onto the dock axis.</summary>
        public bool docking;
        /// <summary>Dock axis used by the docking assist.</summary>
        public double dockX;
    }

    public sealed class Truck
    {
        public string id;
        public string carrierId;
        public string driver;
        public string plate;
        public TruckKind kind;
        public TruckDirection direction;
        public string shipmentId;
        public string origin;
        public string destination;
        /// <summary>Pallet ids on board, in loading order.</summary>
        public List<string> cargo = new List<string>();
        public int capacity;
        /// <summary>Booked arrival at the gate (sim seconds).</summary>
        public double eta;
        /// <summary>Sim time when it should appear on the road.</summary>
        public double spawnAt;
        /// <summary>Hard deadline for its shipment's handling at this site.</summary>
        public double deadline;
        public string assignedDock;
        /// <summary>Dock it has just pulled out of: held until the truck is clear of the door's approach, so the next truck cannot box it in.</summary>
        public string clearingDock;
        public int? stall;
        public TruckStatus status;
        public double statusSince;
        /// <summary>Arrival delay in game minutes (traffic etc.).</summary>
        public double delayMinutes;
        /// <summary>Game minutes lost on the road to rain, fog or snow; missing on a truck from before weather.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? weatherMinutes;
        /// <summary>0..100 vehicle condition (cosmetic + damage risk).</summary>
        public double condition;
        public bool priority;
        public bool hold;
        /// <summary>Player instructed this truck explicitly (autopilot leaves it alone).</summary>
        public bool manual;
        public bool spawned;
        public bool checkedIn;
        /// <summary>Road side it arrives from / leaves towards (-1 west, 1 east).</summary>
        public int fromSide;
        public int exitSide;
        public TruckGoal goal;
        /// <summary>Chain points: [front axle, (fifth wheel), rear axle].</summary>
        public List<Vec2> pts = new List<Vec2>();
        public List<Vec2> prevPts = new List<Vec2>();
        public TruckMotion motion;
        public double speed;
        /// <summary>Seconds this truck has been stopped by traffic.</summary>
        public double blockedFor;
        /// <summary>Ignore traffic until this sim time (deadlock breaker).</summary>
        public double ghostUntil;
        /// <summary>Vehicle currently stopping this truck (traffic cycle detection).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string blockedBy;
        /// <summary>While ghosting, the one vehicle this truck may pass through.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string ghostOf;
        /// <summary>
        /// Its stop is a give-way (YardRightOfWay): it holds short of the path of `blockedBy`, which has the right of way.
        /// Missing (false) while it drives or stands behind a vehicle in its way. A game before 3.0 drops it.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? yielding;
        /// <summary>
        /// Backing up along its own route to let `backFor` past (YardRightOfWay): the distance along its motion's path it
        /// reverses to. Missing when it is not backing up. A game before 3.0 drops it, and the truck drives on.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? backTo;
        /// <summary>The truck it backed up for: it gives way to it until that one has gone past (YardRightOfWay).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string backFor;
        /// <summary>When it last started to back up for another (sim s); a give-way to `backFor` lapses a minute after.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? backSince;
        /// <summary>Scratch for TruckSystem.CachedBody: the body last built from the axles (not saved).</summary>
        [JsonIgnore] public object bodyCache;
        /// <summary>Start time of the current timed wait (gate check-out etc.).</summary>
        public double timer;
        /// <summary>Sim time when it passed the entry gate, or -1.</summary>
        public double gateInAt;
        public double dockedAt;
        /// <summary>Time it first started waiting for a dock, or -1.</summary>
        public double waitStartAt;
        /// <summary>Accumulated waiting time (s) for metrics.</summary>
        public double waitTotal;
        /// <summary>Time the current dock operation progressed last (for stall detection).</summary>
        public double lastProgressAt;
        /// <summary>Detention cost already charged for this truck.</summary>
        public double detentionCharged;
        /// <summary>Rear door animation 0 (closed) .. 1 (open).</summary>
        public double doors;
        /// <summary>Livery variant chosen at creation.</summary>
        public double livery;
        /// <summary>Notes shown in the detail panel (why it waits etc.).</summary>
        public string note = "";
        /// <summary>Why it is held at the door while its status is 'waiting'.</summary>
        public DelayCause? waitCause;
        /// <summary>Tutorial focus truck: the autopilot leaves it for the player, unless a step of the guided shift waits an hour (ProgressionSystem.KeptForThePlayer).</summary>
        public bool tutorial;
        /// <summary>The player was told that this truck, under their orders and short of stock, has missed its departure.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? missedDepartureNoticed;
        /// <summary>Its booked arrival was moved in the Dock schedule (systems/appointments); missing while it keeps its first booking.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public TruckAppointment appointment;
        /// <summary>
        /// Done at the door and being let go (Config.Operations DOCK_LOCK): the load secured and sealed, the leveller raised
        /// and the chock out, until this sim time, when it pulls away. Missing at any other time.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? releaseAt;
    }

    /// <summary>
    /// A booked arrival the site moved before the truck set off (systems/appointments): the first booking, so the move
    /// can be undone, and what the changes took from the day's allowance or cost. The deadline never moves with it.
    /// </summary>
    public sealed class TruckAppointment
    {
        /// <summary>Booked arrival at the gate, and the time it was to set off on the public road, before the first change.</summary>
        public double bookedEta;
        public double bookedSpawnAt;
        /// <summary>Changes made to this booking, and the sim time of the last.</summary>
        public int changes;
        public double changedAt;
        /// <summary>Changes it took from the day's free allowance (given back if it is undone), and carrier fees paid for the rest.</summary>
        public int free;
        public double fees;
        /// <summary>Game day of the free changes (an undo on a later day gives back nothing).</summary>
        public int day;
    }

    /// <summary>The site's rebookings today (systems/appointments); missing in a save from before the Dock schedule.</summary>
    public sealed class AppointmentBook
    {
        /// <summary>Game day the counts are for: a new day starts them again.</summary>
        public int day;
        /// <summary>Changes made within the day's free allowance, and charged ones.</summary>
        public int free;
        public int charged;
        /// <summary>Carrier fees paid today.</summary>
        public double fees;
        /// <summary>Arrivals moved later and earlier today (undone ones taken off).</summary>
        public int later;
        public int earlier;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Forklifts
    // -----------------------------------------------------------------------------------------------------------------

    public enum ForkliftStatus
    {
        idle,
        moving,
        pickingUp,
        carrying,
        droppingOff,
        charging,
        /// <summary>Waiting its turn for a one-forklift lane (a dock, an aisle) that another forklift is using.</summary>
        queued,
        /// <summary>Held up by traffic on the move.</summary>
        blocked,
        broken,
    }

    /// <summary>One primitive step of a forklift job. The task system compiles tasks into these.</summary>
    public abstract class ForkliftStep
    {
        [JsonProperty(Order = -2)] public abstract string op { get; }
    }

    public sealed class StepDrive : ForkliftStep
    {
        public override string op => "drive";
        public List<Vec2> path = new List<Vec2>();
        /// <summary>Pulling forward from where it stood idle, out of the way of a forklift held up behind it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? makeWay;
    }

    public sealed class StepTurn : ForkliftStep
    {
        public override string op => "turn";
        public double heading;
    }

    public sealed class StepAdvance : ForkliftStep
    {
        public override string op => "advance";
        public double dist;
    }

    public sealed class StepFork : ForkliftStep
    {
        public override string op => "fork";
        public double height;
    }

    public sealed class StepAcquire : ForkliftStep
    {
        public override string op => "acquire";
        public string zone;
        public Vec2 wait;
        /// <summary>Waits inside the lane it is leaving (no room to queue on the cross aisle between the two).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? hold;
        /// <summary>Waits where it stands before setting off (parked, plugged in or already on the cross aisle).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? start;
        /// <summary>Already moved to a good spot to wait: wait here whatever.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? settled;
        /// <summary>Destination node of the route this step belongs to, and how many of its steps follow this one.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string to;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? rest;
    }

    public sealed class StepRelease : ForkliftStep
    {
        public override string op => "release";
        public string zone;
    }

    public sealed class StepPick : ForkliftStep
    {
        public override string op => "pick";
    }

    public sealed class StepDrop : ForkliftStep
    {
        public override string op => "drop";
    }

    public sealed class StepCharge : ForkliftStep
    {
        public override string op => "charge";
        public string chargerId;
    }

    public sealed class StepScan : ForkliftStep
    {
        public override string op => "scan";
        public double seconds;
    }

    /// <summary>Manual control: wait with a pallet on the forks for the player's next order.</summary>
    public sealed class StepHold : ForkliftStep
    {
        public override string op => "hold";
        public double until;
    }

    /// <summary>Work out the rest of the current job again from where the forklift now stands (after it pulled out of someone's way).</summary>
    public sealed class StepReplan : ForkliftStep
    {
        public override string op => "replan";
    }

    public sealed class StepFinish : ForkliftStep
    {
        public override string op => "finish";
    }

    /// <summary>At a truck door: the operator checks and signs for the pallet unless a dock checker is there.</summary>
    public sealed class StepPaperwork : ForkliftStep
    {
        public override string op => "paperwork";
        public string dockId;
    }

    /// <summary>
    /// The right of way through one junction box on the cross aisle: which of its two lanes (cells: 1 the north lane,
    /// 2 the south one) the forklift's route uses, and its direction when it drives straight along one lane (+1 east,
    /// -1 west; 0 for a turn, which takes both).
    /// </summary>
    public sealed class JunctionHold
    {
        public string box;
        public int cells;
        public int dir;
        /// <summary>Its body has been inside the box (it lets go once the body is out again).</summary>
        public bool entered;
        /// <summary>Sim time it was given the box.</summary>
        public double at;
    }

    /// <summary>A forklift stopped short of a junction box, waiting for the box to clear (first come, first served).</summary>
    public sealed class JunctionWait
    {
        public string box;
        public int cells;
        public int dir;
        public double since;
    }

    public sealed partial class Forklift
    {
        public string id;
        public string @operator;
        public string model;
        public double x;
        public double z;
        public double heading;
        public double prevX;
        public double prevZ;
        public double prevHeading;
        /// <summary>Fork height above the floor (m).</summary>
        public double fork;
        public double prevFork;
        public ForkliftStatus status;
        public string taskId;
        /// <summary>0..100</summary>
        public double battery;
        /// <summary>Pallets it can carry at once.</summary>
        public int capacity;
        public string carried;
        /// <summary>Rolling efficiency score 0..1 (busy share × speed).</summary>
        public double efficiency;
        public string homeZone;
        public List<ForkliftStep> steps = new List<ForkliftStep>();
        /// <summary>Progress inside the current step (path index, distance, timer…).</summary>
        public int stepIndex;
        public double stepProgress;
        /// <summary>Zone locks currently held.</summary>
        public List<string> locks = new List<string>();
        /// <summary>Zone it is queueing for, if any.</summary>
        public string waitingFor;
        public double blockedFor;
        /// <summary>Ghost through traffic until this sim time (deadlock breaker).</summary>
        public double ghostUntil;
        /// <summary>Forklift standing in its way while it is stopped by traffic.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string blockedBy;
        /// <summary>Junction boxes on the cross aisle it has the right of way through (see junctions).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<JunctionHold> junctions;
        /// <summary>The junction box it is waiting to drive into, if any.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public JunctionWait junctionWait;
        /// <summary>Seconds it has stood still mid-drive (whatever it was waiting for); only moving resets it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? stalledFor;
        /// <summary>Broken down in a lane mouth on the cross aisle: it limps forward to the next clear spot before it stops.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? pullOver;
        public double speed;
        public double brokenUntil;
        public string chargerId;
        /// <summary>Player asked it to charge to this level.</summary>
        public double chargeTarget;
        public int movesToday;
        public double busyTime;
        public double totalTime;
        public double distanceToday;
        /// <summary>
        /// Player has taken direct control; autopilot will not assign work. A manual job ends it; after a "drive here"
        /// order it holds position until the player resumes automatic work.
        /// </summary>
        public bool manual;
        /// <summary>Where on the cross aisle (x) a "drive here" order sent it, to carry on to if it has to make way on the way.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? holdX;
        /// <summary>Where it is parked (park spot index or charger id), if anywhere.</summary>
        public string parkedAt;
        /// <summary>
        /// A charge the player ordered while it was carrying: it goes once the pallet is down, to the charger named here
        /// (a string) or (true) to any free one. `false` or null: none ordered.
        /// </summary>
        public object chargeAfterJob = false;
        /// <summary>Distance it advanced off its lane node into the parking/charger spot.</summary>
        public double parked;
        /// <summary>Sim time it became idle (for parking).</summary>
        public double idleSince;
        /// <summary>Staff member aboard and driving it; a forklift without one stays parked.</summary>
        public string driverId;
        /// <summary>The truck it has just loaded a pallet onto: it keeps loading that truck while it has cages ready (taskSystem).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string loadingTruck;
        /// <summary>In service until this sim time (it is off the floor as a broken one is; systems/maintenance).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? serviceUntil;
        /// <summary>Sim time its last service ended: faults are caught for SERVICE.coverHours after it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? servicedAt;
        /// <summary>Its busyTime when its last service ended (WEAR counts the busy hours since); missing until its first service, when wear counts from new.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? serviceBusy;
        /// <summary>A service booked for tonight: it starts from this sim time, once the forklift is free.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? serviceAt;
        /// <summary>Hired by the day (Config.Hire): when it came, and the sim time its hire is paid up to. Missing on a forklift the site owns.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? hiredAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? hirePaidTo;
        /// <summary>
        /// Its operator's pre-use check (Config.Operations PRE_USE): when the last one started (one a shift), and the sim time
        /// the one under way ends (it takes no work until then). Missing on a forklift never checked in this game (it was
        /// checked before the save began).
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? checkedAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? checkUntil;
        /// <summary>The operator who parked it to take their rest break (StaffBreaks), until someone climbs aboard again.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string breakOf;

        /// <summary>`chargeAfterJob` read as the original reads it: a charger id, or whether any free charger will do.</summary>
        [JsonIgnore] public string chargeAfterJobCharger => chargeAfterJob as string;
        [JsonIgnore] public bool chargeAfterJobAny => chargeAfterJob is bool b && b;
        [JsonIgnore] public bool chargeAfterJobSet => chargeAfterJob is string || chargeAfterJobAny;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Docks, chargers, yard
    // -----------------------------------------------------------------------------------------------------------------

    public enum DockStatus { available, reserved, occupied, offline }

    public enum DockMode { any, inbound, outbound }

    /// <summary>
    /// A dock's inbound conveyor (layout/conveyors): 'fitting' while the fitters wait for the door to clear (no new
    /// trucks are sent there meanwhile), 'fitted' once it carries deliveries to the sorting area.
    /// </summary>
    public enum DockConveyor { fitting, fitted }

    /// <summary>Which wall a parcel hub's door is in: the outbound doors face the yard (south), the inbound doors the north yard.</summary>
    public enum DockSide { south, north }

    public sealed partial class Dock
    {
        public string id;
        public int number;
        /// <summary>The wall it is in, at a parcel hub; missing on a dock of the classic building (all in the south wall).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public DockSide? side;
        public DockStatus status;
        /// <summary>Its inbound conveyor, if one is fitted (or being fitted); missing on a dock without one.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public DockConveyor? conveyor;
        /// <summary>Sim time the dock crew can lift the next cage or pallet off the truck onto the conveyor.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? beltAt;
        /// <summary>Truck docked at or heading to this dock.</summary>
        public string truckId;
        /// <summary>Trucks waiting for this specific dock.</summary>
        public List<string> queue = new List<string>();
        public DockMode mode;
        public double offlineUntil;
        /// <summary>Event id of an open fault, if any.</summary>
        public string faultEventId;
        /// <summary>
        /// Works at this door (WarningSystem: a warned incident's id): due (no new truck is sent here, the works start when
        /// the door is clear) or under way (the dock is offline until they finish). Missing on a dock without any.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string works;
        public int trucksToday;
        public double busyTime;
        /// <summary>Door animation target 0..1.</summary>
        public double door;
    }

    public sealed class Charger
    {
        public string id;
        public string forkliftId;
        public int sessionsToday;
        public double energyToday;
    }

    public sealed class GateState
    {
        public double entryOpen;
        public double exitOpen;
        /// <summary>Truck currently at the entry barrier.</summary>
        public string entryTruck;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Yard tractor
    // -----------------------------------------------------------------------------------------------------------------

    public enum TractorStatus
    {
        /// <summary>In its bay.</summary>
        parked,
        /// <summary>On the way to a dock.</summary>
        driving,
        /// <summary>Beside a dock while a truck reverses onto it.</summary>
        assisting,
        /// <summary>Beside a dock, nothing to do.</summary>
        waiting,
        /// <summary>On the way back to its bay.</summary>
        returning,
        /// <summary>Stopped for a truck.</summary>
        yielding,
    }

    /// <summary>What a planned leg is for; paths are built when the leg starts, from where the tractor really is.</summary>
    public abstract class TractorPlanStep
    {
        [JsonProperty(Order = -2)] public abstract string kind { get; }
    }

    public sealed class TractorBackOut : TractorPlanStep
    {
        public override string kind => "backOut";
        public int dir;
    }

    public sealed class TractorDriveTo : TractorPlanStep
    {
        public override string kind => "driveTo";
        public string to;
    }

    public sealed class TractorBackOff : TractorPlanStep
    {
        public override string kind => "backOff";
        public double metres;
    }

    /// <summary>Getting out of a truck's way along a path worked out on the spot (lead axle; reversing or not).</summary>
    public sealed class TractorEscape : TractorPlanStep
    {
        public override string kind => "escape";
        public List<Vec2> path = new List<Vec2>();
        public bool reverse;
    }

    /// <summary>One stretch of driving: the lead point (front axle, or rear axle when reversing) follows `path`.</summary>
    public sealed class TractorLeg
    {
        /// <summary>The plan step this leg carries out (its `kind`).</summary>
        public string kind;
        public List<Vec2> path = new List<Vec2>();
        public List<double> cum = new List<double>();
        public bool reverse;
    }

    public sealed class YardTractor
    {
        public string id;
        public TractorStatus status;
        /// <summary>[front axle, rear axle].</summary>
        public List<Vec2> pts = new List<Vec2>();
        public List<Vec2> prevPts = new List<Vec2>();
        public double speed;
        /// <summary>Remaining plan; the first entry is under way when `leg` is set.</summary>
        public List<TractorPlanStep> plan = new List<TractorPlanStep>();
        public TractorLeg leg;
        /// <summary>Distance of the lead point along the current leg.</summary>
        public double s;
        /// <summary>Spot it is parked at ('bay' or a dock gap 'G0'…'G5'), or null while driving.</summary>
        public string at;
        /// <summary>Spot it is heading for.</summary>
        public string dest;
        /// <summary>Dock and truck it is helping (or on its way to help).</summary>
        public string dockId;
        public string truckId;
        /// <summary>Sent by the player: stays at that dock until a truck needs it elsewhere.</summary>
        public bool manual;
        /// <summary>Sim time since which no truck has needed it.</summary>
        public double quietSince;
        public double blockedFor;
        public double ghostUntil;
        /// <summary>Recent front-axle positions, newest last (for backing off the way it came).</summary>
        public List<Vec2> trail = new List<Vec2>();
        /// <summary>Trucks helped onto a dock today, and the reversing time saved (sim seconds).</summary>
        public int helpedToday;
        public double savedToday;
        /// <summary>Trucks already counted today.</summary>
        public List<string> helped = new List<string>();
    }

    public sealed class YardState
    {
        public YardTractor tractor;
    }
}
