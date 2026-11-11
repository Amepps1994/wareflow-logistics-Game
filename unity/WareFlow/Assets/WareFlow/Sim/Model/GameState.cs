using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    /// <summary>
    /// One site's whole simulation state: a plain, JSON-serialisable object the systems mutate in place on every fixed
    /// tick. A save is `Json.Stringify(state)`, field for field what the TypeScript game writes.
    /// </summary>
    public sealed partial class GameState : Config.ISizedSite
    {
        string Config.ISizedSite.SiteId => siteId;
        Dictionary<UpgradeId, int> Config.ISizedSite.Upgrades => upgrades;
        BuildingState Config.ISizedSite.Building => building;

        public int schema;
        public int seed;
        /// <summary>The mulberry32 generator's state (a 32-bit integer).</summary>
        public int rng;
        /// <summary>Sim seconds since the save began.</summary>
        public double time;
        public long tick;
        public int day;
        public string siteId;
        public string siteName;
        public OrderedMap<Dock> docks = new OrderedMap<Dock>();
        public OrderedMap<Truck> trucks = new OrderedMap<Truck>();
        public OrderedMap<Forklift> forklifts = new OrderedMap<Forklift>();
        public OrderedMap<Pallet> pallets = new OrderedMap<Pallet>();
        public OrderedMap<SlotState> slots = new OrderedMap<SlotState>();
        public OrderedMap<Task> tasks = new OrderedMap<Task>();
        public OrderedMap<Shipment> shipments = new OrderedMap<Shipment>();
        public OrderedMap<Charger> chargers = new OrderedMap<Charger>();
        /// <summary>Staging stall occupancy (truck id per stall).</summary>
        public List<string> stalls = new List<string>();
        public GateState gate = new GateState();
        /// <summary>Zone locks for narrow forklift areas: zone -> forklift id.</summary>
        public OrderedMap<string> locks = new OrderedMap<string>();
        /// <summary>FIFO waiting lists per zone.</summary>
        public OrderedMap<List<string>> lockQueue = new OrderedMap<List<string>>();
        public Economy economy = new Economy();
        public Metrics metrics = new Metrics();
        public Progress progress = new Progress();
        public double reputation;
        /// <summary>This site's capped reputation losses in the current game hour (Helpers.CapLoss); missing until the first.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ReputationHour repHour;
        public Dictionary<UpgradeId, int> upgrades = new Dictionary<UpgradeId, int>();
        /// <summary>The building's size (vans, lorries, artics); missing on a site from before sizes.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public BuildingState building;
        public List<GameEvent> events = new List<GameEvent>();
        public List<GameNotification> notifications = new List<GameNotification>();
        public Scheduler scheduler = new Scheduler();
        public Counters counters = new Counters();
        public TutorialState tutorial = new TutorialState();
        public SimSettings settings = new SimSettings();
        /// <summary>Ids of products whose contracts are active at this level.</summary>
        public List<string> activeSkus = new List<string>();
        public bool gameOver;
        /// <summary>
        /// Settings → Rescue loan, as the network last passed it to this site (Network.rescueLoan): the player's setting, not
        /// the career's, so never saved.
        /// </summary>
        [JsonIgnore] public bool rescueLoanOn;
        /// <summary>Last time a "storage nearly full" alert fired.</summary>
        public double lastCapacityAlert;
        /// <summary>SKUs currently flagged as low stock (alert sent).</summary>
        public List<string> lowStockAlerted = new List<string>();
        /// <summary>Last time a road-queue warning fired.</summary>
        public double lastQueueAlert;
        /// <summary>
        /// Since when every door an outbound truck could use has held a delivery that cannot unload, with every staging
        /// bay full and an outbound truck waiting to load (NOT_SET while it has not).
        /// </summary>
        public double yardJamSince;
        /// <summary>Last time the low-cash warning fired; -1 until it has.</summary>
        public double cashWarnedAt;
        /// <summary>Storage strategy (slotting): where put-aways go, product demand, re-slotting.</summary>
        public SlottingState slotting = new SlottingState();
        /// <summary>The yard tractor, once bought.</summary>
        public YardState yard = new YardState();
        /// <summary>Everyone on this site's payroll by id (ST-001…), on duty or at home.</summary>
        public OrderedMap<StaffMember> staff = new OrderedMap<StaffMember>();
        /// <summary>Shift roster and wage bookkeeping.</summary>
        public Staffing staffing = new Staffing();
        /// <summary>Client contracts (where the work comes from) and open offers.</summary>
        public ContractBook contracts = new ContractBook();
        /// <summary>What the site office did for the business today (config/office).</summary>
        public OfficeLedger office = new OfficeLedger();
        /// <summary>The staff car park (layout/carPark).</summary>
        public CarParkState carPark = new CarParkState();
        /// <summary>The site's weather, planned a day ahead (systems/weatherSystem).</summary>
        public WeatherState weather = new WeatherState();
        /// <summary>Near misses and accidents between people on foot and forklifts (systems/safetySystem).</summary>
        public SafetyState safety = new SafetyState();
        /// <summary>Booked arrivals moved in the Dock schedule today (systems/appointments).</summary>
        public AppointmentBook appointments = new AppointmentBook();
        /// <summary>Forklift traffic by zone over the last hours, for the heat map (systems/trafficMeter).</summary>
        public TrafficRecord traffic = new TrafficRecord();
        /// <summary>Forklift services and the faults they caught (systems/maintenance).</summary>
        public MaintenanceRecord maintenance = new MaintenanceRecord();
        /// <summary>Incidents the site is warned of ahead of time (systems/WarningSystem); missing while none is coming.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public WarningBook warnings;
        /// <summary>How the player runs the site: pay, the pallet bonus, energy and charging (Model/Policy); missing while all are as built.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public SitePolicy policy;
    }
}
