using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Weather
    // -----------------------------------------------------------------------------------------------------------------

    public enum WeatherKind { clear, overcast, rain, fog, snow, heat }

    /// <summary>One spell of weather: sim times, and how hard it comes (0..1; its effects scale with it).</summary>
    public sealed class WeatherSpell
    {
        public WeatherKind kind;
        public double from;
        public double to;
        public double intensity;
    }

    public sealed class WeatherState
    {
        /// <summary>Yesterday's, today's and tomorrow's spells in time order, with no gaps between midnight and midnight.</summary>
        public List<WeatherSpell> spells = new List<WeatherSpell>();
        /// <summary>The last game day the spells cover.</summary>
        public int plannedToDay;
        /// <summary>Today's midday temperature, °C.</summary>
        public double tempC;
        /// <summary>The kind under way, as last announced.</summary>
        public WeatherKind current;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // The site office
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// What the office staff did today, for the Performance tab: penalties, claims and detention the accountant
    /// disputed, running costs they cut, and stock records the IT technician put right from the system.
    /// </summary>
    public sealed class OfficeLedger
    {
        public double disputedToday;
        public double costSavedToday;
        public int recordsFixedToday;
        /// <summary>What customers paid today for the tracking the logistics coordinators sent with their orders (dollars).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? trackingToday;
        /// <summary>Deliveries booked in today from their suppliers' shipping notices (logistics coordinators).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? advisedToday;
        /// <summary>Sim time of the next records check by IT.</summary>
        public double nextReconcileAt;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Storage strategy (slotting)
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>Where put-aways go: the nearest free slot, by demand class, or next to the same product.</summary>
    public enum SlottingStrategy { nearest, demand, grouped }

    /// <summary>Demand class: A fast movers (half of all picks), B, C slow movers.</summary>
    public enum DemandClass { A, B, C }

    /// <summary>A forklift job measured for the travel-per-move metric.</summary>
    public sealed class SlottingTrip
    {
        public string forkliftId;
        public TaskType type;
        /// <summary>The forklift's distanceToday and movesToday when the job started, and the day.</summary>
        public double odo;
        public int moves;
        public int day;
    }

    public enum ReslotKind { forward, back }

    /// <summary>The re-slot move in progress.</summary>
    public sealed class ReslotMove
    {
        public string taskId;
        public string palletId;
        public string from;
        public string to;
        /// <summary>'forward': a fast mover brought nearer the docks; 'back': a slow mover moved out of prime space.</summary>
        public ReslotKind kind;
    }

    public sealed class SlottingState
    {
        public SlottingStrategy strategy;
        /// <summary>Completed outbound picks per SKU, decaying with a half-life of a few game hours.</summary>
        public OrderedMap<double> demand = new OrderedMap<double>();
        public double lastDecayAt;
        /// <summary>Demand has been seeded from the site's customer mix and stock.</summary>
        public bool seeded;
        /// <summary>Re-slot move under way (one at a time).</summary>
        public ReslotMove move;
        /// <summary>Sim time the last re-slot move ended (cooldown before the next).</summary>
        public double lastMoveAt;
        /// <summary>Re-slot moves completed today and the metres driven for them.</summary>
        public int movesToday;
        public double reslotTravelToday;
        /// <summary>Day the daily counters belong to.</summary>
        public int day;
        /// <summary>Jobs being measured for the travel metric, by task id.</summary>
        public OrderedMap<SlottingTrip> trips = new OrderedMap<SlottingTrip>();
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Safety, car park, traffic, maintenance
    // -----------------------------------------------------------------------------------------------------------------

    public sealed class SafetyState
    {
        public int nearMissesToday;
        /// <summary>Near misses and accidents since the site opened.</summary>
        public int nearMisses;
        public int accidents;
        /// <summary>Game days with an accident, newest last (the last few).</summary>
        public List<int> accidentDays = new List<int>();
        /// <summary>Sim time of the last accident, or -1.</summary>
        public double lastAccidentAt;
    }

    public sealed class CarParkState
    {
        /// <summary>People who found the car park full today and parked on the public road.</summary>
        public int overflowToday;
    }

    /// <summary>
    /// What the forklift lanes went through, in ten-game-minute buckets (systems/trafficMeter): per zone, the sim
    /// seconds it was held by a forklift, forklift-seconds spent queueing for it, job-seconds held back by it, and the
    /// forklifts that went in. Passive: read once a sim second, never read by the simulation.
    /// </summary>
    public sealed class TrafficRecord
    {
        /// <summary>Oldest first; the last is the bucket filling now.</summary>
        public List<TrafficBucket> buckets = new List<TrafficBucket>();
        /// <summary>The forklift holding each locked zone at the last reading (to count the ones that went in).</summary>
        public OrderedMap<string> holders = new OrderedMap<string>();
    }

    public sealed class TrafficBucket
    {
        /// <summary>Bucket number: sim time / TRAFFIC.bucketSeconds, floored.</summary>
        public int at;
        /// <summary>Sim seconds read into it.</summary>
        public double secs;
        /// <summary>Per zone id: [held, queued, jobs held back, went in].</summary>
        public OrderedMap<double[]> zones = new OrderedMap<double[]>();
    }

    /// <summary>A service log line: booked, done, called off, a fault a service caught, or a worn part that failed (WEAR).</summary>
    /// <summary>What a maintenance log entry records; `found` is a worn part found at a pre-use check (systems/PreUseCheck). New kinds go at the end.</summary>
    public enum MaintenanceKind { booked, serviced, cancelled, caught, worn, sold, found }

    public sealed class MaintenanceEntry
    {
        public double at;
        public string forkliftId;
        /// <summary>A service booked, done, called off, or a fault caught by one.</summary>
        public MaintenanceKind kind;
        /// <summary>Dollars paid (a service).</summary>
        public double cost;
    }

    /// <summary>The forklift service record: its own random stream (the faults it catches) and a short log.</summary>
    public sealed class MaintenanceRecord
    {
        /// <summary>State of the service's own random stream (seeded from the game's seed on first use).</summary>
        public int rng;
        /// <summary>Newest last.</summary>
        public List<MaintenanceEntry> log = new List<MaintenanceEntry>();
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Client contracts
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>What a client contract asks for and pays. Fixed for a term; a renewal can change it.</summary>
    public sealed partial class ContractTerms
    {
        /// <summary>Deliveries (inbound trucks) and orders (outbound trucks) per day, on average.</summary>
        public double inPerDay;
        public double outPerDay;
        /// <summary>Pallets per truck: [min, max].</summary>
        public int[] pallets = new int[2];
        public List<TruckKind> truckKinds = new List<TruckKind>();
        /// <summary>Share of orders that are express (tighter deadline, better pay).</summary>
        public double expressShare;
        /// <summary>Game minutes from a delivery's booked arrival until it must be unloaded.</summary>
        public double unloadWindow;
        /// <summary>Game minutes from an order's booked pickup until its loaded truck must be out of the gate.</summary>
        public double loadWindow;
        /// <summary>Dollars per pallet received and per pallet shipped (express orders pay more).</summary>
        public double rateIn;
        public double rateOut;
        /// <summary>On-time share the client expects over its recent shipments (0..1).</summary>
        public double sla;
        public int termDays;
        /// <summary>Off-peak deliveries agreed (systems/offPeak): the client's deliveries avoid the rush hours. Missing: any time, as offered.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? offPeak;

        /// <summary>A shallow copy, as the original's `{ ...terms }` (the pallet range and truck kinds are shared).</summary>
        public ContractTerms Copy() => (ContractTerms)MemberwiseClone();
    }

    public enum ContractStatus { active, ended, terminated, cancelled }

    /// <summary>An off-peak change agreed and waiting for the next midnight, when it takes effect (systems/offPeak).</summary>
    public sealed class OffPeakChange
    {
        public bool on;
        public double at;
    }

    public sealed partial class Contract
    {
        /// <summary>CT-101…</summary>
        public string id;
        public string client;
        /// <summary>Short line of business ("Retail", "Frozen food"…).</summary>
        public string category;
        public List<string> skus = new List<string>();
        /// <summary>Places its orders go to (see DESTINATIONS).</summary>
        public List<string> destinations = new List<string>();
        public ContractTerms terms = new ContractTerms();
        public ContractStatus status;
        public double signedAt;
        /// <summary>The current term ends here (sim time).</summary>
        public double endsAt;
        public double endedAt;
        /// <summary>When its next delivery and next order are booked.</summary>
        public double nextInAt;
        public double nextOutAt;
        /// <summary>Recent outcomes, newest last (true = on time): the service level the client judges.</summary>
        public List<bool> record = new List<bool>();
        public int shipments;
        public int onTime;
        public double revenue;
        public double penalties;
        /// <summary>Sim time of an open service warning, or -1 in good standing.</summary>
        public double warnedAt;
        /// <summary>Outcomes since the warning (it ends the contract if the service is still poor after a few more).</summary>
        public int sinceWarning;
        /// <summary>A renewal offer has been made for the current term.</summary>
        public bool renewalOffered;
        /// <summary>Signed before the player took over (the site's opening clients).</summary>
        public bool starter;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public OffPeakChange offPeakChange;
        /// <summary>The client's ask for more this term (Config.Volume), open or answered; missing until it asks, and again after a renewal.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public VolumeAsk ask;
        /// <summary>A key account: its work goes ahead of other clients' (Config.KeyAccounts); missing on any other.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? key;
    }

    /// <summary>A client's ask to send more work for the rest of its term (Config.Volume, Systems.VolumeSystem).</summary>
    public sealed class VolumeAsk
    {
        /// <summary>How much more: a share of its deliveries and orders a day (0.25 is a quarter more).</summary>
        public double share;
        /// <summary>When it asked, and when it takes the work elsewhere if nobody answers (sim times).</summary>
        public double at;
        public double until;
        /// <summary>
        /// Missing while open; then "yes" (taken on), "better" (taken on at a better rate), "refused" (it would not pay more:
        /// the work went elsewhere), "no" (let pass) or "lapsed" (nobody answered).
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string answer;
    }

    public sealed partial class ContractOffer
    {
        /// <summary>OF-12…</summary>
        public string id;
        public string client;
        public string category;
        public List<string> skus = new List<string>();
        public List<string> destinations = new List<string>();
        public ContractTerms terms = new ContractTerms();
        /// <summary>Size class (1 small … 4 largest), from the network level when it was made.</summary>
        public int tier;
        public double expiresAt;
        /// <summary>Renewing this contract (accepting extends it with these terms).</summary>
        public string renewalOf;
        /// <summary>
        /// The player asked for more once (ContractSystem.CounterOffer): "yes" (the client met it), "half" (half way) or
        /// "no" (the terms stand, and it wants an answer soon). Missing until asked.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string counter;
    }

    /// <summary>
    /// The terms the player signs an offer on (Contracts.OFFER_TERMS): as offered, stricter on-time terms for more pay, or
    /// easier ones for less.
    /// </summary>
    public enum TermsChoice { standard, strict, relaxed }

    public sealed class ContractBook
    {
        public OrderedMap<Contract> active = new OrderedMap<Contract>();
        public List<ContractOffer> offers = new List<ContractOffer>();
        /// <summary>Ended, terminated or cancelled contracts, newest first (a few kept for the panel).</summary>
        public List<Contract> past = new List<Contract>();
        public double nextOfferAt;
        /// <summary>Last contract and offer numbers handed out.</summary>
        public int seq;
        public int offerSeq;
    }
}
