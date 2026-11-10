using System.Collections.Generic;
using Newtonsoft.Json;

// The WareFlow core data model (the original `types/game.ts`). The whole simulation is one plain, JSON-serialisable
// GameState object; the systems mutate it in place on every fixed tick, and the Unity side only reads it. Member
// names and enum members keep the TypeScript names and string literals, so the systems translate line for line and
// the JSON a save writes matches the original game's field for field.

namespace WareFlow.Sim
{
    public enum StorageType { general, fragile, cold, hazard, oversize }

    /// <summary>Visual style of a pallet load; picks the mesh it is drawn with (mail and parcels come in roll cages).</summary>
    public enum LoadStyle { cartons, crates, wrapped, drums, frozen, helmets, machinery, fragile, mailbags, parcels }

    /// <summary>
    /// What a delivery or an order is made of, as the client sees it: sacks of mail, parcels, or goods (pallets of a
    /// product). Each product is one of them; mail and parcels travel in roll cages, a cage to a pallet position.
    /// </summary>
    public enum Freight { mail, parcels, goods }

    public sealed class Product
    {
        public string sku;
        public string name;
        public string category;
        public Freight freight;
        /// <summary>Units on a full pallet.</summary>
        public int unitsPerPallet;
        /// <summary>Kilograms per unit.</summary>
        public double unitWeight;
        /// <summary>Dollar value of one unit (used for shrinkage / damage write-offs).</summary>
        public double unitValue;
        public StorageType storage;
        /// <summary>Low-stock threshold in units.</summary>
        public double reorderThreshold;
        public LoadStyle style;
        /// <summary>Network level at which contracts for this product start to appear.</summary>
        public int unlockLevel;
    }

    /// <summary>Derived per-SKU inventory view (computed from pallets, never stored).</summary>
    public sealed class InventoryEntry
    {
        public string sku;
        /// <summary>System (recorded) units in storage: what the WMS believes.</summary>
        public double quantity;
        /// <summary>Physical units actually in storage.</summary>
        public double physical;
        /// <summary>Pallets in rack storage.</summary>
        public int pallets;
        /// <summary>Pallets in storage already allocated to outbound orders.</summary>
        public int reserved;
        /// <summary>Units on inbound trucks that have not been put away yet.</summary>
        public double incoming;
        /// <summary>Units picked/staged for outbound but not loaded yet.</summary>
        public double staged;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Pallets & storage
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>Where a pallet is: on a truck, in a slot, on a forklift, pushed by a member of staff, or on a conveyor.</summary>
    public abstract class PalletLocation
    {
        [JsonProperty(Order = -2)] public abstract string kind { get; }
    }

    public sealed class PalletOnTruck : PalletLocation
    {
        public override string kind => "truck";
        public string truckId;
        public PalletOnTruck() { }
        public PalletOnTruck(string truckId) => this.truckId = truckId;
    }

    public sealed class PalletInSlot : PalletLocation
    {
        public override string kind => "slot";
        public string slotId;
        public PalletInSlot() { }
        public PalletInSlot(string slotId) => this.slotId = slotId;
    }

    public sealed class PalletOnForklift : PalletLocation
    {
        public override string kind => "forklift";
        public string forkliftId;
        public PalletOnForklift() { }
        public PalletOnForklift(string forkliftId) => this.forkliftId = forkliftId;
    }

    /// <summary>A roll cage pushed by a member of staff (a hub's sorter, from the chute bank to a holding row or the repack bench).</summary>
    public sealed class PalletWithStaff : PalletLocation
    {
        public override string kind => "staff";
        public string memberId;
        public PalletWithStaff() { }
        public PalletWithStaff(string memberId) => this.memberId = memberId;
    }

    /// <summary>
    /// On an inbound conveyor (layout/conveyors): on segment `seg`, `s` metres along it (`ps` where it was last tick, for
    /// drawing), unloaded at dock `dockId`. `lane` is the sort lane it has been given once it reaches the sorting area
    /// (reserved for it), and `held` how long it has stood at the end of its segment waiting to join the next.
    /// </summary>
    public sealed class PalletOnConveyor : PalletLocation
    {
        public override string kind => "conveyor";
        public string dockId;
        public string seg;
        public double s;
        public double ps;
        public string lane;
        public double held;
    }

    public sealed partial class Pallet
    {
        public string id;
        public string sku;
        /// <summary>Physical units on the pallet.</summary>
        public double units;
        /// <summary>Units the system has on record (differs after shrinkage until recounted).</summary>
        public double recordedUnits;
        public string lot;
        public double receivedAt;
        public PalletLocation loc;
        /// <summary>Outbound shipment this pallet is allocated to (or inbound it arrived on).</summary>
        public string shipmentId;
        /// <summary>Task currently responsible for moving this pallet.</summary>
        public string taskId;
        public bool damaged;
        /// <summary>Visual variation seed (0..1).</summary>
        public double variant;
        /// <summary>Scanned, checked and labelled in the sorting area: its records are right and it is put away by demand (staffSystem).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? sorted;
        /// <summary>Repacked at the hub's repack bench after arriving damaged: sound again, no claim on delivery (staffSystem).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? repacked;
        /// <summary>
        /// Frozen goods out of the cold chain (systems/ColdChain): the sim time it left its reefer or freezer rack, missing
        /// while it is in one (or on its outbound truck); and whether it has been out too long (its claim is paid once).
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? warmSince;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? thawed;
    }

    /// <summary>
    /// A rack position, a staging position by a dock door, a lane in the sorting area (deliveries wait there to be
    /// scanned), a position on the parcel hub's repack bench (a damaged cage is repacked there) or one in its holding
    /// strip (a sorted cage waits there for its van's door).
    /// </summary>
    public enum SlotKind { rack, stage, sort, repack, hold }

    public enum SlotZone { general, cold, hazard }

    /// <summary>Dynamic occupancy for a storage location; geometry lives in the layout.</summary>
    public sealed partial class SlotState
    {
        public string palletId;
        /// <summary>Task that has reserved this slot as its destination.</summary>
        public string reservedBy;
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Tasks & shipments
    // -----------------------------------------------------------------------------------------------------------------

    public enum TaskType { unload, putaway, pick, load, move, recount }

    public enum TaskStatus { pending, active, done, cancelled }

    public abstract class TaskEndpoint
    {
        [JsonProperty(Order = -2)] public abstract string kind { get; }
    }

    public sealed class EndpointTruck : TaskEndpoint
    {
        public override string kind => "truck";
        public string truckId;
        public EndpointTruck() { }
        public EndpointTruck(string truckId) => this.truckId = truckId;
    }

    public sealed class EndpointSlot : TaskEndpoint
    {
        public override string kind => "slot";
        public string slotId;
        public EndpointSlot() { }
        public EndpointSlot(string slotId) => this.slotId = slotId;
    }

    /// <summary>Resolve to a compatible rack slot when the forklift picks up.</summary>
    public sealed class EndpointStorage : TaskEndpoint
    {
        public override string kind => "storage";
    }

    /// <summary>Resolve to the outbound truck (if docked) or its dock staging.</summary>
    public sealed class EndpointOutbound : TaskEndpoint
    {
        public override string kind => "outbound";
        public string shipmentId;
        public EndpointOutbound() { }
        public EndpointOutbound(string shipmentId) => this.shipmentId = shipmentId;
    }

    public sealed class Task
    {
        public string id;
        public TaskType type;
        public TaskStatus status;
        public double priority;
        public string palletId;
        public string shipmentId;
        public string truckId;
        public string dockId;
        public TaskEndpoint from;
        public TaskEndpoint to;
        public string forkliftId;
        public double createdAt;
        public double startedAt;
        /// <summary>Destination slot reserved for the drop.</summary>
        public string destSlot;
        public bool manual;
        public string blockedReason = "";
        /// <summary>
        /// The lane holding this job back in the list while it cannot take another forklift: full (one inside and one on
        /// its way), or shut by a forklift broken down in it (taskSystem's LANE_ADMIT). Absent when nothing holds it back.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string heldBy;
    }

    public enum ShipmentType { inbound, outbound }

    public enum ShipmentStatus { orderConfirmed, picked, loading, loaded, inTransit, arriving, unloading, delivered, delayed, cancelled }

    public enum Priority { standard, express, rush }

    /// <summary>
    /// Why a shipment's truck lost time (see delaySystem): late on the road, at the gate, waiting for a dock (none free)
    /// or for a dock assignment (one stands free), held up in yard traffic, or at the door waiting for a forklift, for
    /// its picks, for stock, for rack space or for a dock repair, or with its jobs held back for a full lane.
    /// </summary>
    public enum DelayCause { road, weather, gate, dock, assign, traffic, forklift, lanes, picking, stock, storage, fault, sorting }

    /// <summary>
    /// What moved reputation: shipments on time and late, loads short of the order, trucks queued on the public road,
    /// damaged goods shipped, rush orders declined, clients lost (walked away or cancelled) and trucks turned away.
    /// </summary>
    public enum ReputationCause { onTime, late, @short, road, damaged, declined, clients, refused, safety }

    public sealed class ShipmentLine
    {
        public string sku;
        public int pallets;
        public ShipmentLine() { }
        public ShipmentLine(string sku, int pallets)
        {
            this.sku = sku;
            this.pallets = pallets;
        }
    }

    /// <summary>
    /// When a shipment passed each step of the inbound or outbound flow. The four newer steps are missing on shipments
    /// from before them.
    /// </summary>
    public sealed class ShipmentSteps
    {
        public double? confirmed;
        public double? picked;
        public double? loaded;
        public double? transit;
        public double? delivered;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? recorded;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? arrived;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? processed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? replenished;
    }

    public sealed partial class Shipment
    {
        public string id;
        public ShipmentType type;
        public string carrierId;
        public string customer;
        public string origin;
        public string destination;
        public List<ShipmentLine> lines = new List<ShipmentLine>();
        public int totalPallets;
        /// <summary>Outbound: pallets picked from storage. Inbound: pallets off the truck.</summary>
        public int picked;
        /// <summary>Outbound: pallets loaded on the truck. Inbound: pallets put away.</summary>
        public int loaded;
        /// <summary>Pallets that could not be allocated (stock-out).</summary>
        public int @short;
        public double eta;
        public double deadline;
        public ShipmentStatus status;
        public Priority priority;
        public string truckId;
        public string dockId;
        /// <summary>Dock where outbound pallets are being staged.</summary>
        public string plannedDock;
        public double revenue;
        public double penalty;
        public double createdAt;
        public ShipmentSteps steps = new ShipmentSteps();
        /// <summary>Outbound: sim seconds between departure and delivery.</summary>
        public double transitTime;
        public double deliverAt;
        public bool late;
        public double revenueEarned;
        public double penaltyCharged;
        /// <summary>Pallet ids on this shipment (outbound allocations / inbound cargo).</summary>
        public List<string> palletIds = new List<string>();
        /// <summary>Picking/loading released (outbound).</summary>
        public bool released;
        /// <summary>Damaged pallets that were shipped anyway (claims on delivery).</summary>
        public int damagedShipped;
        /// <summary>Time lost per cause (sim seconds) on the way in and on site.</summary>
        public Dictionary<DelayCause, double> delays = new Dictionary<DelayCause, double>();
        /// <summary>Client contract this shipment belongs to (null for one-off loads).</summary>
        public string contractId;
        /// <summary>Outbound: it left with its shipping documents and tracking for the customer (logistics coordinators), who pays more for it.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? tracking;
        /// <summary>Inbound: logistics coordinators booked it in from the supplier's shipping notice.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? advised;
        /// <summary>Inbound: pallets of it cross-docked straight to an order from the sort lanes (never in the racks).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? crossDocked;
        /// <summary>Inbound: every pallet off it has reached the racks or gone to an order (its dock-to-stock time is booked).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? stocked;
        /// <summary>
        /// Outbound: a client who has gone collecting its leftover stock. It pays a handling fee, has no deadline to
        /// miss, and stays out of the on-time record, the client's service level, XP and the shipment counts.
        /// </summary>
        public bool collection;
        /// <summary>
        /// A collection the player asked a running client for: its slow stock taken back (Config.SlowStock), so it is not
        /// called off for being under contract. Missing on every other shipment.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? returned;
    }
}
