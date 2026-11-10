using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Economy, metrics, events, progression
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// 'fee' is a one-off spend by decision (training, repairs, cancellation and reorder fees): it counts in the day's costs
    /// and in the fees as well. 'loan' is the rescue loan paid in and its repayments: money moved, neither revenue nor a cost.
    /// The real business (Config/Business) adds 'receipt', a client paying an invoice, and 'payment', money out for what was
    /// booked as a cost already or is paid ahead (payroll at midnight, the day's bills, a month's rent): money moved too.
    /// </summary>
    public enum LedgerKind { revenue, cost, fee, penalty, purchase, loan, receipt, payment }

    /// <summary>How hard a career plays (Config.DIFFICULTY), chosen at New game.</summary>
    public enum Difficulty { relaxed, standard, demanding }

    /// <summary>The rescue loan (LOAN), once taken: when, how much, and what is still owed.</summary>
    public sealed class RescueLoan
    {
        /// <summary>The game day it was paid in, and the sim time.</summary>
        public int day;
        public double at;
        /// <summary>What the bank lent, and what it was owed with its charge (LOAN.fee).</summary>
        public double amount;
        public double total;
        /// <summary>Still to repay (0 once repaid), and the last day whose takings it was repaid from.</summary>
        public double owed;
        public int repaidThrough;
    }

    public sealed class LedgerEntry
    {
        public double t;
        public LedgerKind kind;
        public double amount;
        public string label;
    }

    public sealed partial class DayRecord
    {
        public int day;
        public double revenue;
        public double costs;
        public double penalties;
        public int shipments;
        public int late;
        /// <summary>Time lost that day by cause (sim seconds).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<DelayCause, double> delays;
        /// <summary>XP the site's shipments earned that day; missing on days saved before it was kept.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? xp;
        /// <summary>The floor's routines that day (Config.Operations); missing on days before them.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FloorDay floor;
    }

    /// <summary>A day's floor routines (Config.Operations): rest breaks taken, pre-use checks made, defects they found, frozen pallets out too long.</summary>
    public sealed class FloorDay
    {
        public int breaks;
        public int checks;
        public int defects;
        public int cold;
    }

    public sealed partial class Economy
    {
        public double cash;
        public double revenueToday;
        public double costsToday;
        public double penaltiesToday;
        public double revenueTotal;
        public double costsTotal;
        public double penaltiesTotal;
        /// <summary>One-off fees, repairs and training paid today (already part of `costsToday`).</summary>
        public double feesToday;
        /// <summary>One-off fees, repairs and training since the site opened (already part of `costsTotal`).</summary>
        public double feesTotal;
        /// <summary>Staff wages booked today (already part of `costsToday`; the staff's own `wagesToday` also counts what is not booked yet).</summary>
        public double wagesPaidToday;
        /// <summary>Accumulated fractional operating cost not yet booked.</summary>
        public double costAccumulator;
        public List<LedgerEntry> ledger = new List<LedgerEntry>();
        public List<DayRecord> days = new List<DayRecord>();
    }

    public sealed class MetricSample
    {
        public double t;
        public double stock;
        public double onTime;
        public double dockUtil;
        public double cash;
        public double throughput;
        public double queue;
    }

    public sealed class Metrics
    {
        /// <summary>Rolling on-time outcomes, newest last (true = on time).</summary>
        public List<bool> onTimeWindow = new List<bool>();
        public double onTimeAtDayStart;
        public double stockAtDayStart;
        public List<double> turnaroundSamples = new List<double>();
        public List<double> waitSamples = new List<double>();
        public double dockBusy;
        public double dockTotal;
        public double forkliftBusy;
        public double forkliftTotal;
        public int completedToday;
        public int lateToday;
        public int putawayToday;
        public int outboundTrucksToday;
        public int inboundTrucksToday;
        /// <summary>Sim timestamps of pallet moves completed recently (for throughput/hour).</summary>
        public List<double> moveStamps = new List<double>();
        public List<MetricSample> series = new List<MetricSample>();
        public double lastSampleAt;
        /// <summary>Units written off or found during recounts today.</summary>
        public double shrinkToday;
        /// <summary>Slotting: metres driven for completed put-away, pick and move jobs today, and how many there were.</summary>
        public double travelToday;
        public int travelMovesToday;
        /// <summary>The same for the previous day (shown for comparison).</summary>
        public double travelYesterday;
        public int travelMovesYesterday;
        /// <summary>Time lost today by cause (sim seconds, over every truck) and today's late shipments by main cause.</summary>
        public Dictionary<DelayCause, double> delayToday = new Dictionary<DelayCause, double>();
        public Dictionary<DelayCause, int> lateByCause = new Dictionary<DelayCause, int>();
        /// <summary>Reputation gained (+) and lost (−) today by cause; missing in a save from before it was kept.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<ReputationCause, double> repToday;
        /// <summary>Pallets scanned in the sorting area today; missing in a save from before it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? sortedToday;
        /// <summary>Forklift seconds today with work in hand, and those spent waiting for a lane or held up in traffic.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? forkliftWorkToday;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? forkliftWaitToday;
        /// <summary>Cages and pallets the conveyors carried from the docks to the sorting area today.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? conveyedToday;
        /// <summary>Damaged cages repacked at the hub's repack bench today.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? repackedToday;
        /// <summary>Cages the hub's sorters pushed from the bank to the holding rows (and the repack bench) today.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? pushedToday;
        /// <summary>Sorted cages and pallets sent straight from the sort lanes to an order today (cross-docked).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? crossDockedToday;
        /// <summary>Shipments finished today on time, in full and undamaged (perfect orders).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? perfectToday;
        /// <summary>Recent deliveries' dock-to-stock times (game minutes from the gate to the last pallet stocked), newest last.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<double> dockToStockSamples;
        /// <summary>XP this site's shipments earned today; missing in a save from before it was kept.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? xpToday;
        /// <summary>
        /// Reputation the hourly cap held back today (REPUTATION.hourCap): losses that would have come off had the cap not
        /// been reached. Missing until the cap first holds one back.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? repSparedToday;
        /// <summary>Rest breaks taken today, forklift pre-use checks made and the defects they found (Config.Operations); missing until the first.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? breaksToday;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? checksToday;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? defectsToday;
        /// <summary>Frozen pallets out of the cold chain too long today (systems/ColdChain); missing until the first.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? coldBreachesToday;
    }

    /// <summary>
    /// The game hour a site's capped reputation losses are counted in (REPUTATION.hourCap), and how much it has lost in it.
    /// </summary>
    public sealed class ReputationHour
    {
        /// <summary>Game hours since the network clock began (Helpers.GameHourOf).</summary>
        public int hour;
        public double lost;
    }

    /// <summary>
    /// What a decision card is about. The first eight are the random incidents (EventSystem); the warned ones come with
    /// notice ahead of time (WarningSystem: sick calls before a shift, works at a dock door, a power limit), and a staff
    /// notice is an Expert handing theirs in (MoraleSystem). New kinds go at the end: saves name kinds by their words.
    /// </summary>
    public enum EventKind { rushOrder, forkliftBreakdown, trafficDelay, dockFault, inventoryMismatch, earlyArrival, peakSurge, damagedPallet, sickCall, dockWorks, powerLimit, staffNotice, rackDamage }

    public enum OptionTone { primary, neutral, danger }

    public sealed class EventOption
    {
        public string id;
        public string label;
        public OptionTone tone;
        public string hint;
        /// <summary>What choosing it costs, when it is not free (refused past the credit line).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? cost;
    }

    public enum EntityKind
    {
        truck, forklift, pallet, dock, slot, stall, charger, warehouse, gate, shipment, site,
        /// <summary>YT-1, the yard tractor (upgrade).</summary>
        tractor,
        /// <summary>A member of staff (operator, dock checker, gate clerk).</summary>
        staff,
    }

    public sealed class EntityRef
    {
        public EntityKind kind;
        public string id;
        public EntityRef() { }
        public EntityRef(EntityKind kind, string id)
        {
            this.kind = kind;
            this.id = id;
        }
    }

    public enum EventSeverity { info, warning, critical }

    public sealed class EventData
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string truckId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string forkliftId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string dockId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string sku;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? units;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string palletId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string shipmentId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? amount;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? minutes;
        /// <summary>A warned incident's id in WarningBook (sick call, dock works, power limit); missing on every other card.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string warningId;
        /// <summary>The member of staff a notice card is about; missing on every other card.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string staffId;
    }

    public sealed class GameEvent
    {
        public string id;
        public EventKind kind;
        public string title;
        public string message;
        public EventSeverity severity;
        public double createdAt;
        public double expiresAt;
        public List<EventOption> options = new List<EventOption>();
        public string defaultOption;
        public bool resolved;
        public string chosen;
        public EntityRef entity;
        public EventData data = new EventData();
    }

    public enum NotificationSeverity { info, success, warning, critical }

    /// <summary>Where a notification's button goes: the Contracts tab, the goals list, ... or the Finance tab (the real business).</summary>
    public enum NotificationLink { contracts, goals, upgrades, staff, performance, company, finance }

    public sealed class GameNotification
    {
        public string id;
        public double t;
        public NotificationSeverity severity;
        public string title;
        public string body;
        public EntityRef entity;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public NotificationLink? link;
        public bool read;
    }

    public enum UpgradeId
    {
        extraDock, inboundDock, expandedStorage, automatedSorting, improvedYard, fastCharger, opsSoftware, coldRoom,
        buyForklift, forkliftSpeed, forkliftBattery, yardTractor, trainingCentre,
        /// <summary>The site office: desks for the office roles (config/office).</summary>
        siteOffice,
        /// <summary>Sort lanes and scan benches in the east hall: deliveries are scanned before they are put away.</summary>
        sortingArea,
        /// <summary>More bays in the staff car park (layout/carPark).</summary>
        carPark,
        /// <summary>A proper staff breakroom, then a welfare suite (config/welfare).</summary>
        breakroom,
        /// <summary>Guard rails and marked walkways between people and forklifts (config/safety).</summary>
        pedestrianBarriers,
        /// <summary>Forklift and pedestrian safety training for every crew (config/safety).</summary>
        safetyTraining,
    }

    /// <summary>
    /// What a day's target asks for (config/daily): enough shipments with most on time, a punctual day, a net result, a
    /// clean day (enough shipments with penalties a small share of the revenue) or a day's takings.
    /// </summary>
    public enum DailyKind { shipments, punctual, profit, clean, revenue }

    /// <summary>The day's target (config/daily): shipments to complete by midnight, enough of them on time, or a net result, for a reward.</summary>
    public sealed class DailyTarget
    {
        /// <summary>The day it is for.</summary>
        public int day;
        /// <summary>What it asks for; missing on a target from before kinds, which asks for shipments.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public DailyKind? kind;
        /// <summary>Shipments to complete (none for a profit target).</summary>
        public int shipments;
        /// <summary>On-time share needed (0..1; none for a profit target).</summary>
        public double onTime;
        /// <summary>A profit target's net result for the day (revenue less costs and penalties), in dollars.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? net;
        /// <summary>A takings target's revenue for the day, in dollars.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? revenue;
        /// <summary>A clean day's most penalties, claims and detention, as a share of the day's revenue (0..1).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? penaltyShare;
        public double reward;
        /// <summary>Days met in a row before this one, and the best run so far.</summary>
        public int streak;
        public int best;
    }

    /// <summary>The peak season's notices (config/peak): the calendar years it was announced for, began in and was reported on.</summary>
    public sealed class PeakNotices
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? announcedYear;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? startedYear;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? reportedYear;
        /// <summary>Every peak season reported, oldest first, with its grade and score; missing until the first report.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<PeakRecord> history;
        /// <summary>The best score so far (shipments on time in one peak) and the year it was made; missing until the first report.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? best;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? bestYear;
    }

    /// <summary>One peak season as reported (config/peak): what the company moved in it, its grade, score and bonus.</summary>
    public sealed class PeakRecord
    {
        public int year;
        public int shipments;
        public int late;
        public double revenue;
        /// <summary>A to E (Peak.GRADES), from the share of its shipments on time.</summary>
        public string grade;
        /// <summary>Shipments on time in it: the best to beat.</summary>
        public int score;
        public double bonus;
    }

    public sealed class AchievementRecord
    {
        public string id;
        public double at;
        public int day;
    }

    /// <summary>What the shipment system counts for the achievements: on-time shipments by night and in each kind of weather.</summary>
    public sealed class AchievementTally
    {
        public int night;
        public int rain;
        public int fog;
        public int snow;
        public int heat;
    }

    public sealed partial class Progress
    {
        public int level;
        public double xp;
        /// <summary>The level curve the XP was earned under (config/levels XP_CURVE.version); missing in a save from 1.5.2 or before, which is version 1.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? xpCurve;
        public int shipmentsCompleted;
        /// <summary>Today's target; missing until the first is set.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public DailyTarget daily;
        /// <summary>Career goals already met (ids from config/goals); missing in a save from before goals.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> goals;
        /// <summary>Goals a career from before goals had already met when it was first loaded: counted as done, never paid.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> goalsCarried;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public PeakNotices peak;
        /// <summary>Achievements earned (config/achievements ids), with when; missing until the first check.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<AchievementRecord> achievements;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public AchievementTally tally;
        /// <summary>A debug command (the developer tools) has changed this career: for good, so achievements and leaderboards can leave it out.</summary>
        public bool devToolsUsed;
        /// <summary>How hard the career plays (DIFFICULTY), chosen at New game; missing for Standard, as every career before it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Difficulty? difficulty;
        /// <summary>The career's rescue loan (LOAN), once the bank has paid one in: there is only one a career. Missing until then.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public RescueLoan loan;
        /// <summary>
        /// What each client remembers of the company (Contracts.STANDING), by client name, across every site: missing until a
        /// first term is seen out or a client is lost.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, ClientStanding> clients;
    }

    /// <summary>A client's memory of the company (Contracts.STANDING): terms seen out on target, and the times it was lost.</summary>
    public sealed class ClientStanding
    {
        /// <summary>Terms seen out in good standing: renewed, or run to their end on target.</summary>
        public int goodTerms;
        /// <summary>Times it ended a contract over poor service, and times the company cancelled one of its contracts.</summary>
        public int walkedOut;
        public int cancelled;
        /// <summary>Sim time before which it makes no new offer (after it walked away or was cancelled); missing when it would.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? awayUntil;
    }

    /// <summary>
    /// A site's building under the warehouse sizes (config/warehouse): 1 small unit (vans), 2 warehouse (lorries),
    /// 3 distribution centre (artics). Missing on a site saved before sizes, which keeps the fixtures it had.
    /// </summary>
    public sealed class BuildingState
    {
        public int size;
        /// <summary>Times the player has grown this building.</summary>
        public int expansions;
        /// <summary>It came with a sorting area and its conveyors; missing on one from before, which buys the sorting area as an upgrade.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? sorting;
        /// <summary>A parcel hub (layout HUB). Missing on a building from before the hub came (the classic layout).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? hub;
    }

    /// <summary>
    /// The guided first shift (ProgressionSystem.TutorialSystem): whether it runs, the step it is on, and how long that step
    /// has waited for the player, so the yard never waits with it for the whole day (ProgressionSystem.TUTORIAL_WAIT_YARD).
    /// </summary>
    public sealed class TutorialState
    {
        public bool active;
        public int step;
        public bool done;
        /// <summary>The title screen offered the guided shift (New game and Quick start alike); false on saves from before.</summary>
        public bool offered;
        /// <summary>
        /// Sim time the current step began (ProgressionSystem.SetTutorialStep). Missing on a save from before it was kept:
        /// the step's wait is then unknown and is counted from the load (the next tutorial check notes the time).
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? stepAt;
        /// <summary>
        /// Sim time the shift handed the yard to the autopilot because a step had waited for the player too long (the clients'
        /// trucks come from then on); null until it does, and on saves from before.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? handoverAt;
        /// <summary>
        /// Sim seconds the shift's own two trucks waited for a dock assignment (DelayCause.assign) while it held them for the
        /// player, on the shift's day (ProgressionSystem.ShiftWaitDay): their orders' wait so far at the shift's first check,
        /// then what the delay system books on them while the shift runs and holds the yard, or once it has handed the yard
        /// over, keeps them for the player that day (ProgressionSystem.NoteShiftWait); read off their orders again at the
        /// hand-over, the same value. No more once the shift is over. The advice for that day's wait for a door reads it
        /// (DelayViews.CauseAdvice), so it still says whose the wait was once the shift has ended and its orders have left the
        /// list of shipments. Null until the shift's first check, and on saves from before: one with the shift running has it
        /// noted from its orders at the next check; one made after the shift ended keeps the usual advice for that day.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? ownAssignWait;
    }

    public enum TaskPolicy { balanced, inbound, outbound }

    public sealed class SimSettings
    {
        public bool autopilot;
        public TaskPolicy taskPolicy;
        /// <summary>Forklifts head to a charger automatically below this battery level.</summary>
        public double chargeThreshold;
        /// <summary>Forklifts on one dock door's work at once (taskSystem DOCK_LANE): 2 or 1. Missing in a save from before the setting: 2.</summary>
        public int forkliftsPerDoor;
    }

    public sealed class Counters
    {
        public int truck;
        public int shipment;
        public int pallet;
        public int task;
        public int @event;
        public int notification;
        public int lot;
    }

    /// <summary>Where a warned incident is (WarningSystem): planned, warned (its card is up or answered), under way, over.</summary>
    public enum WarnPhase { planned, warned, due, on, over }

    /// <summary>
    /// One incident the site is warned of ahead of time (WarningSystem): a sick call before a shift, works at a dock door,
    /// or a power limit. Planned at WARN.planHour for the day, warned WARN lead minutes before it starts.
    /// </summary>
    public sealed class WarnedIncident
    {
        public string id;
        /// <summary>sickCall, dockWorks or powerLimit.</summary>
        public EventKind kind;
        public int day;
        public WarnPhase phase;
        /// <summary>When its card goes up, when it starts and when it ends (sim times).</summary>
        public double warnAt;
        public double at;
        public double until;
        /// <summary>Its card, and the option the player took (or the card's default).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string eventId;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string choice;
        /// <summary>A sick call's shift and the people who called in sick.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ShiftId? shift;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> staffIds;
        /// <summary>The dock door the works are at.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string dockId;
    }

    /// <summary>The warned incidents a site has coming or under way (WarningSystem); missing while it has none.</summary>
    public sealed class WarningBook
    {
        public List<WarnedIncident> list = new List<WarnedIncident>();
    }

    public sealed class Scheduler
    {
        public double nextEventAt;
        public List<EventKind> lastEventKinds = new List<EventKind>();
        /// <summary>Outstanding extra inbound trucks from a peak surge.</summary>
        public int surge;
    }
}
