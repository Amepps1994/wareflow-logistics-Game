using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.UiModel.Describe;

namespace WareFlow.Sim.UiModel
{
    public sealed class Kpis
    {
        public double stock;
        public double stockDelta;
        public int stockPallets;
        public int trucksOnSite;
        public int trucksActive;
        public int trucksWaiting;
        public double onTime;
        public double onTimeDelta;
        public int activeShipments;
        public int inboundShipments;
        public int outboundShipments;
        public int late;
    }

    public sealed class WarehouseSummary
    {
        public string status;
        public Tone statusTone;
        public int docked;
        public int arriving;
        public int staged;
        public int docksBusy;
        public int docksTotal;
        public int docksOffline;
        public int stallsUsed;
        public int stallsTotal;
        public int outboundToday;
        public int inboundToday;
        public int putawayToday;
        public int used;
        public int capacity;
        public double utilization;
        public double stockUnits;
        public int coldUsed;
        public int coldCapacity;
        public int hazardUsed;
        public int hazardCapacity;
    }

    public sealed class InventoryRow
    {
        public string sku;
        public string name;
        public double qty;
        public int pallets;
        public double incoming;
        public double staged;
        public int reserved;
        public string status;
        public Tone tone;
        public StorageType storage;
        /// <summary>A current client orders it, so it can be reordered.</summary>
        public bool active;
        /// <summary>Stock nobody orders any more: whether its collection is booked yet ('' for a product a client orders).</summary>
        public string note;
    }

    public sealed class ForkliftRow
    {
        public string id;
        public string status;
        public Tone tone;
        public string activity;
        public double battery;
        public double efficiency;
        public string @operator;
    }

    public sealed class DockRow
    {
        public string id;
        public int number;
        public string name;
        public string label;
        public Tone tone;
        public double? progress;
        public string truckId;
        public string carrier;
        public int queue;
        public DockMode mode;
        public string cargo;
    }

    public sealed class TruckRow
    {
        public string id;
        public string carrier;
        public string status;
        public Tone tone;
        public string where;
        public TruckDirection direction;
        public double? progress;
        public string eta;
        public double sort;
    }

    public enum StepState { done, current, pending }

    public sealed class TimelineStep
    {
        public string key;
        public string label;
        public string time;
        public StepState state;
        /// <summary>What the step is, in the logistics flow's words (the timeline's tooltip).</summary>
        public string hint;
    }

    public sealed class TrackingView
    {
        public string id;
        public string siteCode;
        public ShipmentType type;
        public string status;
        public Tone tone;
        public string route;
        public string truckId;
        public string carrier;
        public List<TimelineStep> steps = new List<TimelineStep>();
        public string detail;
        public Priority priority;
        public string pallets;
        public bool late;
        /// <summary>Time lost and its main causes, or ''.</summary>
        public string lost;
        /// <summary>Time lost in all ("31 min"), or ''.</summary>
        public string lostTotal;
    }

    public sealed class PerfView
    {
        public double onTime;
        public double turnaround;
        public double dockUtil;
        public double accuracy;
        public double warehouseUtil;
        public double forkliftUtil;
        public double avgWait;
        public int completed;
        public int late;
        public double revenueToday;
        public double costsToday;
        public double wagesToday;
        public double feesToday;
        public double penaltiesToday;
        public double throughput;
        public double reputation;
        public double? dockToStock;
        public double? perfectRate;
        public double? movesPerLabourHour;
        public int crossDocked;
    }

    public sealed class TripSummary
    {
        public string shipmentId;
        public bool inbound;
        public string from;
        public string to;
        public int moved;
        public int total;
        public string outcome;
        public Tone tone;
        public double earned;
        public double charged;
        public string lost;
    }

    public sealed class ReputationLine
    {
        public ReputationCause cause;
        public string label;
        public double change;
    }

    public sealed class ShipmentPick
    {
        public string id;
        public string label;
        public Tone tone;
        public ShipmentType type;
    }

    public sealed class Bottleneck
    {
        public string id;
        public Tone tone;
        public string title;
        public string detail;
        public EntityRef entity;
        /// <summary>Upgrade that would help, if any.</summary>
        public UpgradeId? upgrade;
        /// <summary>Fixed in the Staff tab (crew, checkers, clerks).</summary>
        public bool? staff;
        /// <summary>Dealt with in the Contracts tab (an unhappy client, offers waiting).</summary>
        public bool? contracts;
        /// <summary>Dealt with in the Dock schedule (booked arrivals bunched at the doors).</summary>
        public bool? schedule;
    }

    public sealed class LedgerRow
    {
        public string t;
        public string label;
        public double amount;
        public LedgerKind kind;
    }

    /// <summary>
    /// View models for the HUD panels (the original `ui-model/views.ts`): plain data derived from the game state, for the
    /// Overview's numbers and tables, the shipment tracker, the Performance tab and the Needs attention list.
    /// </summary>
    public static class Views
    {
        public static Kpis KpisOf(GameState s)
        {
            var L = GetLayout(s);
            double stock = Helpers.StockOnHand(s, L);
            int pallets = 0;
            foreach (var p in s.pallets.ValuesInPlace)
                if (p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack) pallets++;
            int onSite = 0, waiting = 0;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!Helpers.IsOnSite(t)) continue;
                onSite++;
                if (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued || t.status == TruckStatus.waiting) waiting++;
            }
            int active = 0, inbound = 0, outbound = 0, late = 0;
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) continue;
                active++;
                if (sh.type == ShipmentType.inbound) inbound++;
                else outbound++;
                if (RunningLate(s, sh)) late++;
            }
            double rate = MetricsSystem.OnTimeRate(s) * 100;
            return new Kpis
            {
                stock = stock,
                stockDelta = stock - s.metrics.stockAtDayStart,
                stockPallets = pallets,
                trucksOnSite = onSite,
                trucksActive = onSite - waiting,
                trucksWaiting = waiting,
                onTime = JsMath.Round(rate * 10) / 10,
                onTimeDelta = JsMath.Round((rate - s.metrics.onTimeAtDayStart * 100) * 10) / 10,
                activeShipments = active,
                inboundShipments = inbound,
                outboundShipments = outbound,
                late = late,
            };
        }

        static readonly Dictionary<SlotZone, string> ZONE_LABEL = new Dictionary<SlotZone, string> { [SlotZone.cold] = "Cold room", [SlotZone.hazard] = "Hazard cage" };
        static readonly Dictionary<SlotZone, string> ZONE_GOODS = new Dictionary<SlotZone, string> { [SlotZone.cold] = "frozen", [SlotZone.hazard] = "hazardous" };

        /// <summary>A special zone (cold room, hazard cage): how full it is and how many of its pallets are stuck because it has no room.</summary>
        static (int taken, int capacity, bool full, int waiting) ZoneState(GameState s, SiteLayout L, SlotZone zone)
        {
            var c = Helpers.StorageCounts(s, L, zone);
            int taken = c.used + c.reserved;
            int waiting = 0;
            if (c.capacity != 0)
                foreach (var k in s.tasks.ValuesInPlace)
                {
                    if (k.status != TaskStatus.pending || string.IsNullOrEmpty(k.palletId) || k.blockedReason == null || k.blockedReason.IndexOf("storage full", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var p = s.pallets[k.palletId];
                    if (p != null && Products.Product(p.sku).storage == ZoneStorage(zone)) waiting++;
                }
            return (taken, c.capacity, c.capacity > 0 && taken >= c.capacity, waiting);
        }

        static StorageType ZoneStorage(SlotZone z) => z == SlotZone.cold ? StorageType.cold : z == SlotZone.hazard ? StorageType.hazard : StorageType.general;

        public static WarehouseSummary Summary(GameState s)
        {
            var L = GetLayout(s);
            var c = Helpers.StorageCounts(s, L);
            var cold = ZoneState(s, L, SlotZone.cold);
            var hazard = ZoneState(s, L, SlotZone.hazard);
            int docked = 0, arriving = 0;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting) docked++;
                if (t.status == TruckStatus.approaching || t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking) arriving++;
            }
            int busy = s.docks.CountWhere(d => !string.IsNullOrEmpty(d.truckId));
            int offline = s.docks.CountWhere(d => d.status == DockStatus.offline);
            int stallsUsed = s.stalls.Count(x => !string.IsNullOrEmpty(x));
            double util = c.capacity != 0 ? (double)c.used / c.capacity : 0;
            int waiting = s.trucks.CountWhere(t => Helpers.IsOnSite(t) && (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued));
            string status = "Operational";
            var tone = Tone.good;
            if (util >= 0.99) { status = "Storage full"; tone = Tone.bad; }
            else if (cold.full && cold.waiting > 0) { status = "Cold room full"; tone = Tone.bad; }
            else if (hazard.full && hazard.waiting > 0) { status = "Hazard cage full"; tone = Tone.bad; }
            else if (offline > 0) { status = "Dock offline"; tone = Tone.warn; }
            else if (util >= 0.9) { status = "Nearly full"; tone = Tone.warn; }
            else if (cold.full || hazard.full) { status = cold.full ? "Cold room full" : "Hazard cage full"; tone = Tone.warn; }
            else if (waiting >= 4) { status = "Congested"; tone = Tone.warn; }
            return new WarehouseSummary
            {
                status = status,
                statusTone = tone,
                docked = docked,
                arriving = arriving,
                staged = stallsUsed,
                docksBusy = busy,
                docksTotal = s.docks.Count,
                docksOffline = offline,
                stallsUsed = stallsUsed,
                stallsTotal = s.stalls.Count,
                outboundToday = s.metrics.outboundTrucksToday,
                inboundToday = s.metrics.inboundTrucksToday,
                putawayToday = s.metrics.putawayToday,
                used = c.used,
                capacity = c.capacity,
                utilization = util,
                stockUnits = Helpers.StockOnHand(s, L),
                coldUsed = cold.taken,
                coldCapacity = cold.capacity,
                hazardUsed = hazard.taken,
                hazardCapacity = hazard.capacity,
            };
        }

        public static List<InventoryRow> InventoryRows(GameState s)
        {
            var L = GetLayout(s);
            var inv = Helpers.ComputeInventory(s, L);
            var rows = new List<InventoryRow>();
            var collected = new HashSet<string>();
            foreach (var sh in s.shipments.ValuesInPlace)
                if (ContractSystem.Collecting(sh))
                    foreach (var l in sh.lines) collected.Add(l.sku);
            foreach (var p in Products.PRODUCTS)
            {
                var e = inv[p.sku];
                if (e == null) continue;
                bool active = s.activeSkus.Contains(p.sku);
                if (!active && e.quantity == 0 && e.incoming == 0) continue;
                bool low = e.quantity < p.reorderThreshold;
                string status = e.quantity == 0 ? "Out of stock" : low ? "Low stock" : "In stock";
                var tone = e.quantity == 0 ? Tone.bad : low ? Tone.warn : Tone.good;
                if (!active)
                {
                    // stock left from a client who has gone: nobody orders it and a reorder would be refused
                    status = "No client";
                    tone = Tone.neutral;
                }
                else if (low && (Helpers.InboundFor(s, p.sku) != null || e.quantity + e.incoming >= p.reorderThreshold))
                {
                    // a truck already brings some, or pallets already unloaded into the staging lanes cover the shortfall
                    status = "Arriving";
                    tone = Tone.info;
                }
                rows.Add(new InventoryRow
                {
                    sku = p.sku,
                    name = p.name,
                    qty = e.quantity,
                    pallets = e.pallets,
                    incoming = e.incoming,
                    staged = e.staged,
                    reserved = e.reserved,
                    status = status,
                    tone = tone,
                    storage = p.storage,
                    active = active,
                    // the client who stocked it collects it (contractSystem)
                    note = active ? "" : collected.Contains(p.sku) ? "Collection booked" : "Awaiting collection",
                });
            }
            return rows;
        }

        public static List<ForkliftRow> ForkliftRows(GameState s)
        {
            var L = GetLayout(s);
            var fs = s.forklifts.Values;
            fs.StableSort((a, b) => string.CompareOrdinal(a.id, b.id));
            return fs.Map(f => new ForkliftRow
            {
                id = f.id,
                status = ForkliftStatusLabel(s, f),
                tone = FORKLIFT_STATUS_TONE[f.status],
                activity = ForkliftActivity(s, f, L),
                battery = JsMath.Round(f.battery),
                efficiency = JsMath.Round(f.efficiency * 100),
                @operator = f.@operator,
            });
        }

        public static List<DockRow> DockRows(GameState s)
        {
            var docks = s.docks.Values;
            docks.StableSort((a, b) => a.number - b.number);
            return docks.Map(d =>
            {
                var a = DockActivity(s, d.id);
                var t = a.truck;
                var sh = t != null ? s.shipments[t.shipmentId] : null;
                return new DockRow
                {
                    id = d.id,
                    number = d.number,
                    name = DockName(d),
                    label = a.label,
                    tone = a.tone,
                    progress = a.progress == null ? (double?)null : JsMath.Round(a.progress.Value * 100) / 100,
                    truckId = t?.id,
                    carrier = t != null ? Carriers.Carrier(t.carrierId).name : "",
                    queue = d.queue.Count,
                    mode = d.mode,
                    cargo = t != null && sh != null ? (t.direction == TruckDirection.inbound ? $"{sh.totalPallets - t.cargo.Count}/{sh.totalPallets}" : $"{t.cargo.Count}/{sh.totalPallets}") : "",
                };
            });
        }

        static readonly Dictionary<TruckStatus, double> STATUS_ORDER = new Dictionary<TruckStatus, double>
        {
            [TruckStatus.loading] = 0, [TruckStatus.unloading] = 0, [TruckStatus.waiting] = 1, [TruckStatus.docking] = 2, [TruckStatus.movingToDock] = 3,
            [TruckStatus.waitingAtGate] = 4, [TruckStatus.queued] = 5, [TruckStatus.approaching] = 6, [TruckStatus.leaving] = 7, [TruckStatus.scheduled] = 8,
            [TruckStatus.delayed] = 8, [TruckStatus.inTransit] = 9, [TruckStatus.completed] = 10,
        };

        public static List<TruckRow> TruckRows(GameState s)
        {
            var rows = new List<TruckRow>();
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (t.status == TruckStatus.inTransit && !t.spawned) continue;
                string dock = DoorName(s, t.assignedDock);
                string where;
                string eta = "";
                switch (t.status)
                {
                    case TruckStatus.scheduled:
                    case TruckStatus.delayed:
                        // (held at the truck stop off the map while the yard has no place for it: TruckSystem.YardFullForDelivery)
                        bool stop = TruckSystem.AtTruckStop(s, t);
                        where = stop ? "Truck stop" : $"To {Sites.SiteDef(s.siteId).@short}";
                        eta = stop ? "yard full" : $"{Js.S(Math.Max(0, JsMath.Round(Format.GameMinutes(t.eta - s.time))))} min";
                        break;
                    case TruckStatus.approaching:
                        where = "On the road";
                        eta = "arriving";
                        break;
                    case TruckStatus.waitingAtGate:
                        where = "At the gate";
                        eta = WaitText(s, t);
                        break;
                    case TruckStatus.queued:
                        where = t.stall != null ? $"Staging bay {t.stall.Value + 1}" : t.goal is TruckGoalDock ? "North dock lane" : "To staging";
                        eta = WaitText(s, t);
                        break;
                    case TruckStatus.leaving:
                        where = t.direction == TruckDirection.outbound ? $"To {t.destination}" : "To exit gate";
                        break;
                    case TruckStatus.inTransit:
                        where = $"To {t.destination}";
                        break;
                    default:
                        where = dock != "" ? dock : "—";
                        break;
                }
                bool docked = t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting;
                rows.Add(new TruckRow
                {
                    id = t.id,
                    carrier = Carriers.Carrier(t.carrierId).name,
                    status = t.status == TruckStatus.scheduled ? "En route" : TRUCK_STATUS_LABEL[t.status],
                    tone = TRUCK_STATUS_TONE[t.status],
                    where = where,
                    direction = t.direction,
                    progress = docked ? JsMath.Round(TruckSystem.TruckProgress(s, t) * 100) / 100 : (double?)null,
                    eta = eta,
                    sort = (STATUS_ORDER.TryGetValue(t.status, out var o) ? o : 9) * 1e6 + t.eta,
                });
            }
            rows.StableSort((a, b) => a.sort - b.sort);
            return rows;
        }

        static string WaitText(GameState s, Truck t)
        {
            double since = Format.IsSet(t.waitStartAt) ? t.waitStartAt : t.statusSince;
            return $"waiting {Format.FmtDuration(Format.GameMinutes(s.time - since))}";
        }

        /// <summary>What each step of the inbound and outbound flows is.</summary>
        static readonly Dictionary<string, string> STEP_HINT = new Dictionary<string, string>
        {
            ["in:order"] = "Purchasing and sourcing: the client ordered the goods from its supplier",
            ["in:recorded"] = "Recording and receipts: the purchase order, invoice and receipt are on record",
            ["in:notice"] = "Real-time information: the supplier sent word that the goods have shipped",
            ["in:arrived"] = "Load arrival: the truck reached the gate",
            ["in:received"] = "Receiving: unloaded, checked and sent to storage",
            ["out:order"] = "Customer order: the customer placed the order",
            ["out:processed"] = "Order processing: the order was checked and its stock allocated",
            ["out:replenished"] = "Replenishment: every pallet of it is in stock and on hand to pick",
            ["out:picked"] = "Picking: forklifts picked it to the staging lane at its door",
            ["out:loaded"] = "Packing, staging and loading: packed, staged and loaded onto the truck",
            ["out:shipped"] = "Shipping and documenting: the truck left and the customer has the paperwork",
            ["out:delivered"] = "Delivered at the customer",
        };

        /// <summary>The shipment's steps, as the logistics flow runs them, with where it stands and what is next.</summary>
        public static TrackingView Tracking(GameState s, Shipment sh)
        {
            string T(double? x) => x == null ? "" : Format.ClockString(x.Value);
            var st = sh.steps;
            var cur = sh.status;
            var truck = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            var clock = Clock(s, sh);
            string At(string prefix, double x) => $"{prefix} {Format.ClockString(x)}";
            string dir = sh.type == ShipmentType.inbound ? "in" : "out";
            TimelineStep Step(string key, string label, string time, bool done) => new TimelineStep
            {
                key = key, label = label, time = time, state = done ? StepState.done : StepState.pending,
                hint = STEP_HINT.TryGetValue($"{dir}:{key}", out var h) ? h : "",
            };
            List<TimelineStep> steps;
            if (sh.type == ShipmentType.inbound)
            {
                // where it is once it has arrived: at the gate, in the yard, at its door
                double? arrivedAt = st.arrived ?? (truck != null && Format.IsSet(truck.gateInAt) ? truck.gateInAt : (double?)null);
                string arrivedLabel = arrivedAt == null
                    ? "Arrival"
                    : truck?.status == TruckStatus.waitingAtGate
                        ? "At the gate"
                        : truck != null && (truck.status == TruckStatus.queued || truck.status == TruckStatus.movingToDock || truck.status == TruckStatus.docking)
                            ? "In the yard"
                            : "Arrived";
                string arrivedTime = arrivedAt != null ? T(arrivedAt) : cur == ShipmentStatus.cancelled ? "" : At("ETA", Math.Max(s.time, truck?.eta ?? sh.eta));
                bool conveyor = truck != null && !string.IsNullOrEmpty(truck.assignedDock) && s.docks[truck.assignedDock]?.conveyor == DockConveyor.fitted;
                string receivedLabel = cur == ShipmentStatus.unloading ? $"{(conveyor ? "On the belt" : "Unloading")} {sh.picked}/{sh.totalPallets}" : cur == ShipmentStatus.delivered ? "Received" : cur == ShipmentStatus.cancelled ? "Turned away" : "Receiving";
                string receivedTime = st.delivered != null ? T(st.delivered) : cur == ShipmentStatus.cancelled ? "" : cur == ShipmentStatus.unloading && truck != null && Format.IsSet(truck.dockedAt) ? At("since", truck.dockedAt) : At("by", sh.deadline);
                steps = new List<TimelineStep>
                {
                    Step("order", "Ordered", T(st.confirmed), true),
                    Step("recorded", "Recorded", T(st.recorded), st.recorded != null),
                    Step("notice", sh.advised == true ? "Booked in" : "Shipped", T(st.transit), st.transit != null),
                    Step("arrived", arrivedLabel, arrivedTime, arrivedAt != null),
                    Step("received", receivedLabel, receivedTime, st.delivered != null),
                };
            }
            else
            {
                string loadedLabel = cur == ShipmentStatus.loading || (cur == ShipmentStatus.picked && sh.loaded > 0) ? $"Loading {sh.loaded}/{sh.totalPallets}" : "Loaded";
                string pickedLabel = st.picked == null && sh.released ? $"Picking {Math.Min(sh.picked, sh.totalPallets)}/{sh.totalPallets}" : "Picked";
                string replenishedLabel = st.replenished == null && sh.released && sh.@short > 0 ? $"{sh.@short} short" : "In stock";
                // an outbound load still at the site has its leave-by and due times to go by; once on its way, its ETA
                string deliverTime = cur == ShipmentStatus.cancelled ? "" : clock.eta != null ? At("ETA", clock.eta.Value) : sh.collection ? "" : At("due", sh.deadline);
                string loadedTime = !sh.collection && cur != ShipmentStatus.cancelled ? At("by", Helpers.LeaveBy(sh)) : "";
                steps = new List<TimelineStep>
                {
                    Step("order", "Ordered", T(st.confirmed), true),
                    Step("processed", "Processed", T(st.processed), st.processed != null || sh.released),
                    Step("replenished", replenishedLabel, T(st.replenished), st.replenished != null),
                    Step("picked", pickedLabel, T(st.picked), st.picked != null),
                    Step("loaded", loadedLabel, st.loaded != null ? T(st.loaded) : loadedTime, st.loaded != null),
                    Step("shipped", sh.tracking == true ? "Tracked" : "Shipped", T(st.transit), st.transit != null),
                    Step("delivered", cur == ShipmentStatus.cancelled ? "Cancelled" : "Delivered", st.delivered != null ? T(st.delivered) : deliverTime, st.delivered != null),
                };
            }
            // a step a later one has passed is done, with or without its own time
            bool later = false;
            for (int i = steps.Count - 1; i >= 0; i--)
            {
                if (later && steps[i].state != StepState.done) steps[i].state = StepState.done;
                if (steps[i].state == StepState.done) later = true;
            }
            // the first step not yet done is the one in progress
            if (sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled)
            {
                int first = steps.FindIndexOf(x => x.state == StepState.pending);
                if (first >= 0) steps[first].state = StepState.current;
            }
            string detail;
            if (sh.status == ShipmentStatus.delivered) detail = $"Delivered {Format.ClockString(st.delivered ?? s.time)}{(sh.late ? " (late)" : "")}";
            else if (sh.status == ShipmentStatus.cancelled) detail = "Cancelled";
            else
            {
                bool away = OnItsWay(s, sh);
                string where = sh.dockId ?? sh.plannedDock;
                string dockText = away ? "" : truck != null && !string.IsNullOrEmpty(truck.assignedDock) ? DoorName(s, truck.assignedDock) : !string.IsNullOrEmpty(where) ? DoorName(s, where) : "";
                // an outbound load at the site counts down to when it must leave; once on its way, to delivery. A collection has no deadline.
                string when = sh.collection ? "no deadline" : clock.due != "" ? $"leave by {clock.text}" : away ? $"due {clock.text}" : clock.countdown;
                detail = dockText != "" && when != "" ? $"{dockText} · {when}" : dockText != "" ? dockText : when;
            }
            var site = Sites.SiteDef(s.siteId);
            return new TrackingView
            {
                id = sh.id,
                type = sh.type,
                status = ShipmentStatusText(sh, s),
                tone = ShipmentTone(sh, s),
                route = sh.type == ShipmentType.inbound ? $"{sh.origin} → {site.@short}" : $"{site.@short} → {sh.destination}",
                siteCode = site.code,
                truckId = sh.truckId,
                carrier = Carriers.Carrier(sh.carrierId).name,
                steps = steps,
                detail = detail,
                priority = sh.priority,
                pallets = $"{(sh.type == ShipmentType.inbound ? sh.picked : sh.loaded)}/{sh.totalPallets} pallets",
                late = RunningLate(s, sh),
                lost = DelayViews.ShipmentDelayText(sh),
                lostTotal = DelayViews.ShipmentLostText(sh),
            };
        }

        public static PerfView Perf(GameState s)
        {
            var m = s.metrics;
            double moves = 0;
            foreach (var f in s.forklifts.ValuesInPlace) moves += f.movesToday;
            moves += (m.conveyedToday ?? 0) + (m.sortedToday ?? 0);
            double hours = s.staffing.hoursToday ?? 0;
            var L = GetLayout(s);
            var c = Helpers.StorageCounts(s, L);
            return new PerfView
            {
                onTime = JsMath.Round(MetricsSystem.OnTimeRate(s) * 1000) / 10,
                turnaround = JsMath.Round(MetricsSystem.Average(m.turnaroundSamples)),
                dockUtil = JsMath.Round(MetricsSystem.DockUtilization(s) * 100),
                accuracy = JsMath.Round(Helpers.InventoryAccuracy(s) * 10) / 10,
                warehouseUtil = c.capacity != 0 ? JsMath.Round(((double)c.used / c.capacity) * 100) : 0,
                forkliftUtil = JsMath.Round(MetricsSystem.ForkliftUtilization(s) * 100),
                avgWait = JsMath.Round(MetricsSystem.Average(m.waitSamples)),
                completed = m.completedToday,
                late = m.lateToday,
                revenueToday = JsMath.Round(s.economy.revenueToday),
                costsToday = JsMath.Round(s.economy.costsToday),
                // the wages on the books, not those still accruing, so the running costs left over never go down as the clock runs
                wagesToday = JsMath.Round(s.economy.wagesPaidToday),
                feesToday = JsMath.Round(s.economy.feesToday),
                penaltiesToday = JsMath.Round(s.economy.penaltiesToday),
                throughput = MetricsSystem.ThroughputPerHour(s),
                reputation = JsMath.Round(s.reputation),
                dockToStock = m.dockToStockSamples != null && m.dockToStockSamples.Count > 0 ? JsMath.Round(MetricsSystem.Average(m.dockToStockSamples)) : (double?)null,
                perfectRate = m.completedToday != 0 ? JsMath.Round(((double)(m.perfectToday ?? 0) / m.completedToday) * 100) : (double?)null,
                movesPerLabourHour = hours >= 0.25 ? JsMath.Round((moves / hours) * 10) / 10 : (double?)null,
                crossDocked = m.crossDockedToday ?? 0,
            };
        }

        /// <summary>What became of a truck that has left the site, from its shipment. Null once the shipment has gone too.</summary>
        public static TripSummary Trip(GameState s, string truckId)
        {
            var sh = s.shipments.Find(x => x.truckId == truckId);
            if (sh == null) return null;
            bool inbound = sh.type == ShipmentType.inbound;
            int moved = inbound ? sh.picked : sh.loaded;
            bool part = moved < sh.totalPallets;
            string outcome;
            Tone tone;
            if (sh.status == ShipmentStatus.cancelled) (outcome, tone) = (inbound ? "Turned away at the gate" : "Order called off", Tone.bad);
            else if (sh.status != ShipmentStatus.delivered) (outcome, tone) = ($"On its way · due at {sh.destination} {Format.ClockString(sh.deadline)}", Tone.info);
            else if (sh.collection) (outcome, tone) = ("Collected by the client", Tone.neutral);
            else if (sh.late) (outcome, tone) = ($"Delivered {Js.S(JsMath.Round(Format.GameMinutes((sh.steps.delivered ?? sh.deadline) - sh.deadline)))} min late", Tone.bad);
            else if (part) (outcome, tone) = (inbound ? "Part unloaded, the rest sent back" : "Delivered on time, short of the order", Tone.warn);
            else (outcome, tone) = ("Delivered on time", Tone.good);
            return new TripSummary
            {
                shipmentId = sh.id,
                inbound = inbound,
                from = inbound ? sh.origin : s.siteName,
                to = inbound ? s.siteName : sh.destination,
                moved = moved,
                total = sh.totalPallets,
                outcome = outcome,
                tone = tone,
                earned = sh.revenueEarned,
                charged = sh.penaltyCharged,
                lost = DelayViews.ShipmentDelayText(sh),
            };
        }

        /// <summary>What each cause of a reputation change is called on the Performance tab.</summary>
        public static readonly Dictionary<ReputationCause, string> REPUTATION_CAUSE_LABEL = new Dictionary<ReputationCause, string>
        {
            [ReputationCause.safety] = "Accidents on the floor", [ReputationCause.onTime] = "Shipments on time", [ReputationCause.late] = "Late shipments",
            [ReputationCause.@short] = "Loads short of the order", [ReputationCause.road] = "Trucks queued on the road", [ReputationCause.damaged] = "Damaged goods shipped",
            [ReputationCause.declined] = "Rush orders declined", [ReputationCause.clients] = "Clients lost", [ReputationCause.refused] = "Trucks turned away",
        };

        /// <summary>What moved reputation today at this site, biggest first (changes under 0.1 left out), rounded to tenths.</summary>
        public static List<ReputationLine> ReputationToday(GameState s)
        {
            var o = new List<ReputationLine>();
            if (s.metrics.repToday != null)
                foreach (var kv in s.metrics.repToday)
                {
                    double change = JsMath.Round(kv.Value * 10) / 10;
                    if (Math.Abs(change) >= 0.1) o.Add(new ReputationLine { cause = kv.Key, label = REPUTATION_CAUSE_LABEL[kv.Key], change = change });
                }
            o.StableSort((a, b) => Math.Abs(b.change) - Math.Abs(a.change));
            return o;
        }

        static double FinishedAt(Shipment x) => x.steps.delivered ?? x.eta;

        /// <summary>Shipments under way (not delivered or turned away), the one expected first first.</summary>
        static List<Shipment> ActiveShipments(GameState s)
        {
            var o = s.shipments.Values.Filter(x => x.status != ShipmentStatus.delivered && x.status != ShipmentStatus.cancelled);
            o.StableSort((a, b) => a.eta - b.eta);
            return o;
        }

        /// <summary>Shipments worth showing in pickers: active first, then the six most recently finished (and `keep`).</summary>
        public static List<ShipmentPick> ShipmentList(GameState s, string keep = null)
        {
            var active = ActiveShipments(s);
            var done = s.shipments.Values.Filter(x => x.status == ShipmentStatus.delivered || x.status == ShipmentStatus.cancelled);
            done.StableSort((a, b) => FinishedAt(b) - FinishedAt(a));
            var kept = new List<Shipment>();
            for (int i = 0; i < done.Count; i++) if (i < 6 || done[i].id == keep) kept.Add(done[i]);
            var all = new List<Shipment>(active);
            all.AddRange(kept);
            return all.Map(x => new ShipmentPick
            {
                id = x.id,
                label = $"{x.id} · {(x.type == ShipmentType.inbound ? $"from {x.origin}" : $"to {x.destination}")}",
                tone = ShipmentTone(x, s),
                type = x.type,
            });
        }

        /// <summary>Game minutes a finished shipment the player did not pick stays on the tracker before it moves on.</summary>
        public const double TRACK_LINGER_MINUTES = 5;

        /// <summary>Where the tracker moves on to from shipment `id` when the player did not pick it, or null.</summary>
        public static string NextTracked(GameState s, string id)
        {
            var sh = !string.IsNullOrEmpty(id) ? s.shipments[id] : null;
            if (sh == null || (sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled)) return null;
            if (Format.GameMinutes(s.time - FinishedAt(sh)) < TRACK_LINGER_MINUTES) return null;
            var a = ActiveShipments(s);
            return a.Count > 0 ? a[0].id : null;
        }

        public static string ProductName(string sku) => Products.Product(sku).name;

        public enum IssueTab { staff, contracts, upgrades, schedule }

        /// <summary>The tab where an issue is dealt with, if any.</summary>
        public static IssueTab? BottleneckTab(Bottleneck b) =>
            b.staff == true ? IssueTab.staff : b.contracts == true ? IssueTab.contracts : b.schedule == true ? IssueTab.schedule : b.upgrade != null ? IssueTab.upgrades : (IssueTab?)null;

        static bool Takes(Dock d, TruckDirection dir) => d.mode == DockMode.any || (dir == TruckDirection.inbound ? d.mode == DockMode.inbound : d.mode == DockMode.outbound);

        static string LowerFirst(string t) => string.IsNullOrEmpty(t) ? t : char.ToLowerInvariant(t[0]) + t.Substring(1);

        static double WaitSince(Truck t) => Format.IsSet(t.waitStartAt) ? t.waitStartAt : t.statusSince;

        /// <summary>Jobs held back by full or shut lanes before Needs attention lists them.</summary>
        public const int HELD_NOTICE = 3;

        /// <summary>
        /// A warned incident in Needs attention (WarningSystem): what is coming and when, as the player answered its card, or
        /// one under way that no other line names (a door shut by works is listed as offline above). Null for one that is
        /// still only planned, called off or over.
        /// </summary>
        static Bottleneck WarnedLine(GameState s, WarnedIncident w)
        {
            string Clock(double t) => Format.ClockString(t);
            switch (w.kind)
            {
                case EventKind.sickCall:
                {
                    var sick = (w.staffIds ?? new List<string>()).Map(id => s.staff?[id]).Filter(m => m != null);
                    if (sick.Count == 0 || w.shift == null || (w.phase != WarnPhase.warned && w.phase != WarnPhase.on)) return null;
                    bool covered = w.choice == "cover";
                    string label = Staff.SHIFT_BY_ID[w.shift.Value].label;
                    var who = new EntityRef(EntityKind.staff, sick[0].id);
                    if (w.phase == WarnPhase.warned)
                        return new Bottleneck
                        {
                            id = $"warn:{w.id}", tone = covered ? Tone.info : Tone.warn, staff = true, entity = who,
                            title = $"{label} shift: {sick.Count} off sick from {Clock(w.at)}",
                            detail = covered ? "Agency temps stand in for them." : w.choice == null ? $"Unless you call agency cover on the card, the shift runs {sick.Count} short." : $"The shift runs {sick.Count} short.",
                        };
                    if (covered) return null;
                    return new Bottleneck { id = $"warn:{w.id}", tone = Tone.warn, staff = true, entity = who, title = $"{label} shift {sick.Count} short", detail = $"Off sick until {Clock(w.until)}." };
                }
                case EventKind.dockWorks:
                {
                    var d = s.docks[w.dockId ?? ""];
                    if (d == null || w.choice == "move") return null;
                    var at = new EntityRef(EntityKind.dock, d.id);
                    if (w.phase == WarnPhase.warned)
                    {
                        double clear = w.at - Warnings.WARN.worksKeepClearMinutes * SIM_SECONDS_PER_GAME_MINUTE;
                        return new Bottleneck
                        {
                            id = $"warn:{w.id}", tone = s.time >= clear ? Tone.warn : Tone.info, entity = at,
                            title = $"Works at {DockName(d)} from {Clock(w.at)}",
                            detail = $"About {Format.FmtDuration(Format.GameMinutes(w.until - w.at))}; no new truck goes to the door from {Clock(clear)}.",
                        };
                    }
                    if (w.phase == WarnPhase.due)
                    {
                        var t = d.truckId != null ? s.trucks[d.truckId] : null;
                        return new Bottleneck
                        {
                            id = $"warn:{w.id}", tone = Tone.warn, entity = at,
                            title = $"Works at {DockName(d)} are due",
                            detail = $"They start once {(t != null ? t.id : "the truck")} leaves the door, by {Clock(w.at + Warnings.WARN.worksWaitMinutes * SIM_SECONDS_PER_GAME_MINUTE)} at the latest.",
                        };
                    }
                    return null;
                }
                case EventKind.powerLimit:
                {
                    bool generator = w.choice == "generator";
                    string pct = $"{Js.S(JsMath.Round(Warnings.WARN.powerFactor * 100))}%";
                    if (w.phase == WarnPhase.warned)
                        return new Bottleneck
                        {
                            id = $"warn:{w.id}", tone = generator ? Tone.info : Tone.warn,
                            title = $"Power limit {Clock(w.at)}–{Clock(w.until)}",
                            detail = generator ? "A generator keeps the chargers going." : w.choice == "topup" ? $"Topping up: a free forklift below {Js.S(Warnings.WARN.topUpTo)}% charges until then; after, the chargers run at {pct}." : $"The chargers will run at {pct} of their rate.",
                        };
                    if (w.phase == WarnPhase.on && !generator)
                        return new Bottleneck { id = $"warn:{w.id}", tone = Tone.warn, title = "Power limit", detail = $"Chargers at {pct} of their rate until {Clock(w.until)}." };
                    return null;
                }
                default:
                    return null;
            }
        }

        /// <summary>What is currently slowing the warehouse down, most severe first, from live state.</summary>
        public static List<Bottleneck> Bottlenecks(GameState s)
        {
            var o = new List<Bottleneck>();
            var L = GetLayout(s);
            // an upgrade is only worth pointing at where the site can still buy it
            UpgradeId? Buyable(UpgradeId id) => Sites.CanBuyUpgrade(s, id) ? id : (UpgradeId?)null;
            // docks offline
            foreach (var d in s.docks.ValuesInPlace)
            {
                if (d.status != DockStatus.offline) continue;
                bool repairing = Helpers.DockRepairing(s, d);
                o.Add(new Bottleneck
                {
                    id = $"off:{d.id}", tone = Tone.bad, title = $"{DockName(d)} is offline",
                    // works at the door (WarningSystem) run their time: no repair crew for them
                    detail = d.works != null ? $"Works at the door until {Format.ClockString(d.offlineUntil)}."
                        : repairing ? $"Back {Format.ClockString(d.offlineUntil)}." : $"Back {Format.ClockString(d.offlineUntil)}, or repair it now for {Format.FmtMoney(EventSystem.DockRepairCost(s))}.",
                    entity = new EntityRef(EntityKind.dock, d.id),
                });
            }
            // incidents the site was warned of (WarningSystem): coming up, or under way where nothing else lists them
            if (s.warnings != null)
                foreach (var w in s.warnings.list)
                {
                    var b = WarnedLine(s, w);
                    if (b != null) o.Add(b);
                }
            // late shipments: an outbound load is once its leave-by time has passed; a collection has no deadline to miss
            var late = s.shipments.Values.Filter(x => RunningLate(s, x));
            if (late.Count > 0)
            {
                late.StableSort((a, b) => Helpers.LeaveBy(a) - Helpers.LeaveBy(b));
                var first = late[0];
                o.Add(new Bottleneck
                {
                    id = "late", tone = Tone.bad,
                    title = late.Count == 1 ? $"#{first.id} is late" : $"{late.Count} shipments are late",
                    detail = "Late shipments pay penalties and cost reputation.",
                    entity = !string.IsNullOrEmpty(first.truckId) && s.trucks[first.truckId] != null ? new EntityRef(EntityKind.truck, first.truckId) : new EntityRef(EntityKind.shipment, first.id),
                });
            }
            // trucks waiting for a dock; the guided shift's trucks wait their turn until the tutorial reaches the outbound step
            bool holdTutorialTrucks = s.tutorial.active && s.tutorial.step < Tutorial.TUTORIAL_STEP.load;
            var waiting = s.trucks.Values.Filter(t =>
                Helpers.IsOnSite(t) && string.IsNullOrEmpty(t.assignedDock) && (t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.queued) &&
                !(holdTutorialTrucks && (t.tutorial || t.id == Tutorial.TUTORIAL_OUTBOUND_TRUCK)));
            if (waiting.Count > 0)
            {
                var longest = waiting[0];
                for (int i = 1; i < waiting.Count; i++) longest = WaitSince(longest) <= WaitSince(waiting[i]) ? longest : waiting[i];
                double min = JsMath.Round(Format.GameMinutes(s.time - WaitSince(longest)));
                bool inboundMost = waiting.Count(t => t.direction == TruckDirection.inbound) * 2 > waiting.Count;
                var moreDocks = waiting.Count >= 3 ? Buyable(s.building?.hub == true && inboundMost ? UpgradeId.inboundDock : UpgradeId.extraDock) : null;
                // a door one of them may use stands free: assign it; otherwise every such door is taken
                bool free = waiting.Any(t => s.docks.Some(d => string.IsNullOrEmpty(d.truckId) && d.status == DockStatus.available && d.conveyor != DockConveyor.fitting && Takes(d, t.direction)));
                // order trucks queueing while a second conveyor door stands free: one taken out loads orders too (never at a hub)
                var belt = !free && waiting.Any(t => t.direction == TruckDirection.outbound) ? Capacity.SpareConveyorDock(s) : null;
                string tip = belt != null && string.IsNullOrEmpty(belt.truckId) ? $" {Capacity.ConveyorDoorTip(belt)}" : "";
                string what = free ? $"Assign a dock{(moreDocks != null ? " or add another one" : "")}." : $"Every door they may use is taken: they go to the next one free{(moreDocks != null ? ", and another door adds one" : "")}.{tip}";
                o.Add(new Bottleneck
                {
                    id = "yard",
                    tone = waiting.Count >= 3 || min >= 25 ? Tone.warn : Tone.info,
                    title = waiting.Count == 1 ? $"{longest.id} is waiting for a dock" : $"{waiting.Count} trucks waiting for a dock",
                    detail = $"Longest wait {Format.FmtDuration(min)}. {YardWhy(s, waiting)}{what}",
                    entity = new EntityRef(EntityKind.truck, longest.id),
                    upgrade = moreDocks,
                });
            }
            // booked trucks the door timeline expects to queue, when the Dock schedule could spread them with today's free changes
            var bunched = Schedule.BunchedArrivals(s);
            if (bunched != null) o.Add(new Bottleneck { id = "bunched", tone = Tone.info, title = bunched.title, detail = bunched.detail, entity = null, schedule = true });
            // docked trucks that cannot progress
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (t.status != TruckStatus.waiting || string.IsNullOrEmpty(t.assignedDock)) continue;
                o.Add(new Bottleneck { id = $"stuck:{t.id}", tone = Tone.warn, title = $"{t.id} stuck at {DoorName(s, t.assignedDock)}", detail = !string.IsNullOrEmpty(t.note) ? t.note : "Waiting", entity = new EntityRef(EntityKind.truck, t.id) });
            }
            // people and forklifts crossing paths
            var safety = SafetySystem.SiteSafety(s);
            if (safety.nearMissesToday >= SAFETY.warnMisses || safety.accidentsRecent > 0)
            {
                int n = safety.nearMissesToday;
                o.Add(new Bottleneck
                {
                    id = "safety",
                    tone = safety.accidentsRecent > 0 ? Tone.bad : Tone.warn,
                    title = safety.accidentsRecent > 0 ? $"Accident on the floor: safety {Js.S(safety.score)}/100" : $"{n} near miss{(n == 1 ? "" : "es")} on the floor today",
                    detail = "People on foot and forklifts are crossing paths. Pedestrian barriers keep them apart; safety training makes an accident less likely.",
                    entity = new EntityRef(EntityKind.warehouse, "site"),
                    upgrade = Buyable(UpgradeId.pedestrianBarriers) ?? Buyable(UpgradeId.safetyTraining),
                });
            }
            // storage
            var c = Helpers.StorageCounts(s, L);
            double util = c.capacity != 0 ? (double)c.used / c.capacity : 0;
            if (util >= 0.88)
                o.Add(new Bottleneck
                {
                    id = "storage",
                    tone = util >= 0.97 ? Tone.bad : Tone.warn,
                    title = $"Racks {Js.S(JsMath.Round(util * 100))}% full",
                    detail = util >= 0.97 ? "Inbound unloading stops when there is nowhere to put pallets." : "Inbound pallets will soon have nowhere to go.",
                    entity = new EntityRef(EntityKind.warehouse, "site"),
                    upgrade = Buyable(UpgradeId.expandedStorage),
                });
            // the cold room and hazard cage fill up on their own, out of sight of the general racks' numbers
            foreach (var zone in new[] { SlotZone.cold, SlotZone.hazard })
            {
                var z = ZoneState(s, L, zone);
                if (!z.full) continue;
                o.Add(new Bottleneck
                {
                    id = $"zone:{zone}",
                    tone = z.waiting > 0 ? Tone.bad : Tone.warn,
                    title = $"{ZONE_LABEL[zone]} full",
                    detail = $"{z.taken}/{z.capacity} positions taken. {(z.waiting > 0 ? $"{z.waiting} {ZONE_GOODS[zone]} pallet{(z.waiting == 1 ? "" : "s")} waiting with nowhere to go." : $"The next {ZONE_GOODS[zone]} delivery has nowhere to go.")}",
                    entity = new EntityRef(EntityKind.warehouse, "site"),
                });
            }
            // short orders
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (sh.type != ShipmentType.outbound || sh.@short <= 0 || sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled || sh.collection) continue;
                o.Add(new Bottleneck { id = $"short:{sh.id}", tone = Tone.warn, title = $"#{sh.id} short {sh.@short} pallet{(sh.@short == 1 ? "" : "s")}", detail = "Not enough stock to fill the order. Reorder the product or ship it partial.", entity = new EntityRef(EntityKind.shipment, sh.id) });
            }
            // forklifts
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                bool broken = f.brokenUntil > s.time;
                // a forklift off the floor for a service it was sent to is no problem to flag
                if (broken && !Maintenance.InService(s, f)) o.Add(new Bottleneck { id = $"broken:{f.id}", tone = Tone.bad, title = $"{f.id} broken down", detail = $"Back in service {Format.ClockString(f.brokenUntil)}.", entity = new EntityRef(EntityKind.forklift, f.id) });
                else if (f.battery < 20 && string.IsNullOrEmpty(f.chargerId)) o.Add(new Bottleneck { id = $"bat:{f.id}", tone = Tone.warn, title = $"{f.id} battery {Js.S(JsMath.Round(f.battery))}%", detail = "Send it to a charger before it runs flat.", entity = new EntityRef(EntityKind.forklift, f.id), upgrade = Buyable(UpgradeId.fastCharger) });
                if (!broken && f.status != ForkliftStatus.charging && f.blockedFor > 20)
                {
                    // why, in the same words as its panel: the lane it queues for, the junction, a breakdown or a held forklift ahead
                    var w = Waiting.ForkliftWait(s, f);
                    string detail;
                    if (w != null) detail = w.detail != "" && w.action != "" ? $"{w.detail} {w.action}" : w.detail != "" ? w.detail : w.action;
                    else detail = $"Held up for {Js.S(JsMath.Round(f.blockedFor))} s; it drives on once the way ahead clears.";
                    o.Add(new Bottleneck
                    {
                        id = $"blocked:{f.id}", tone = Tone.warn,
                        title = w != null ? $"{f.id}: {LowerFirst(w.title)}" : $"{f.id} is blocked",
                        detail = detail,
                        entity = new EntityRef(EntityKind.forklift, f.id),
                    });
                }
            }
            // the fleet waiting on itself: lanes and junctions are the limit, not the number of forklifts
            var jam = DelayViews.Congestion(s);
            if (jam.congested)
                o.Add(new Bottleneck
                {
                    id = "traffic",
                    tone = jam.share >= 0.4 ? Tone.warn : Tone.info,
                    title = $"Forklift traffic: {Js.S(JsMath.Round(jam.share * 100))}% of working time spent waiting",
                    detail = s.settings.forkliftsPerDoor != 1
                        ? "Forklifts are queueing for lanes and each other. Another forklift would add to it; One forklift per door (Settings, Operations) or another dock spreads them out."
                        : "Forklifts are queueing for lanes and each other. Another forklift would add to it; another dock gives them more lanes.",
                    entity = null,
                    upgrade = Buyable(UpgradeId.extraDock),
                });
            // crew: forklifts nobody drives, docks without a checker, the gate on self-service
            bool Coming(Func<StaffMember, bool> p) => s.staff.Some(m => m.status != StaffStatus.offsite && m.status != StaffStatus.leaving && p(m));
            foreach (var f in StaffSystem.UncrewedForklifts(s))
                o.Add(new Bottleneck { id = $"crew:{f.id}", tone = Tone.warn, title = $"{f.id} has no operator", detail = "A forklift with nobody aboard stays parked. Add an operator for this shift.", entity = new EntityRef(EntityKind.forklift, f.id), staff = true });
            foreach (var d in s.docks.ValuesInPlace)
            {
                if (!StaffSystem.DockNeedsChecker(s, d.id) || StaffSystem.CheckerAt(s, d.id) != null || Coming(m => m.post is PostDock pd && pd.id == d.id)) continue;
                string detail = d.conveyor != null ? "The driver lifts the load onto the conveyor alone, at about half the pace." : "Unloading and loading are slower: the operator signs for every pallet.";
                o.Add(new Bottleneck { id = $"chk:{d.id}", tone = Tone.info, title = $"No dock checker at {DockName(d)}", detail = detail, entity = new EntityRef(EntityKind.dock, d.id), staff = true });
            }
            if (StaffSystem.ClerksAtGate(s) == 0 && !Coming(m => m.role == StaffRole.clerk))
                o.Add(new Bottleneck { id = "kiosk", tone = Tone.info, title = "Gate on self-service", detail = "With no gate clerk, check-in takes 2.5 times as long.", entity = new EntityRef(EntityKind.gate, "gate"), staff = true });
            {
                int onRoad = StaffSystem.ParkedOnRoad(s);
                if (onRoad > 0)
                    o.Add(new Bottleneck
                    {
                        id = "carpark", tone = Tone.warn,
                        title = $"Car park full: {onRoad} parked on the road",
                        detail = "They walk in through the gate and reach their posts later. More bays: Upgrades → Site → Staff car park.",
                        entity = null,
                        upgrade = Buyable(UpgradeId.carPark),
                    });
            }
            if (L.sortingArea && StaffSystem.SortersOnDuty(s) == 0 && !Coming(m => m.role == StaffRole.sorter))
            {
                var lanes = Helpers.SortLaneCounts(s, L);
                if (lanes.unsorted > 0)
                {
                    int n = lanes.unsorted;
                    // at the hub nobody else clears the chutes: the cages wait there and the line backs up to the inbound doors
                    o.Add(new Bottleneck
                    {
                        id = "sorters", tone = Tone.warn,
                        title = L.hub ? "Nobody in the sort hall" : "Nobody at the sort benches",
                        detail = L.hub
                            ? $"{n} cage{(n == 1 ? " waits" : "s wait")} at the chutes unscanned, and nothing reaches the holding rows. Add a sorter for this shift."
                            : $"{n} pallet{(n == 1 ? "" : "s")} in the sort lanes go into the racks unscanned. Add a sorter for this shift.",
                        entity = new EntityRef(EntityKind.slot, L.sortSlotIds[0]),
                        staff = true,
                    });
                }
            }
            double fu = MetricsSystem.ForkliftUtilization(s);
            var pending = s.tasks.Values.Filter(k => k.status == TaskStatus.pending);
            // jobs a full (or shut) lane holds back are not waiting for a forklift: another forklift would only wait too
            var held = pending.Filter(k => !string.IsNullOrEmpty(k.heldBy));
            int pendingTasks = pending.Count - held.Count;
            if (fu >= 0.85 && pendingTasks >= 4)
                o.Add(new Bottleneck { id = "fleet", tone = Tone.warn, title = $"Forklifts {Js.S(JsMath.Round(fu * 100))}% busy", detail = $"{pendingTasks} jobs waiting for a free forklift.", entity = null, upgrade = Buyable(UpgradeId.buyForklift) });
            if (held.Count >= HELD_NOTICE)
            {
                var by = new List<(string lane, int n)>();
                foreach (var k in held)
                {
                    int i = by.FindIndex(x => x.lane == k.heldBy);
                    if (i < 0) by.Add((k.heldBy, 1));
                    else by[i] = (by[i].lane, by[i].n + 1);
                }
                by.StableSort((a, b) => b.n != a.n ? b.n - a.n : string.CompareOrdinal(a.lane, b.lane) < 0 ? -1 : 1);
                var (lane, count) = by[0];
                string holderId = s.locks[lane];
                var holder = !string.IsNullOrEmpty(holderId) ? s.forklifts[holderId] : null;
                bool broken = holder != null && holder.brokenUntil > s.time;
                var dock = lane == "sort" ? ConveyorSystem.ConveyorDockFor(s) : null;
                o.Add(new Bottleneck
                {
                    id = "lanes",
                    tone = broken ? Tone.warn : Tone.info,
                    title = $"{held.Count} jobs wait for a lane",
                    detail = broken
                        ? $"{count} for {Waiting.LaneTitle(lane)}, shut until {holder.id} is repaired (its breakdown card). The forklifts take other work meanwhile."
                        : $"{count} for {Waiting.LaneTitle(lane)}, which has all the forklifts it takes. They wait in the list rather than queue on the cross aisle, and the forklifts take other work: another forklift would only wait too.{(dock != null ? $" A conveyor at Dock {dock.number} (its panel) takes deliveries to the sort lanes without a forklift." : "")}",
                    entity = holder != null ? new EntityRef(EntityKind.forklift, holder.id) : null,
                });
            }
            // a sorting area with no conveyor yet (bought before conveyors came with it): every delivery takes two forklift trips
            if (L.sortingArea && !s.docks.Some(d => d.conveyor != null))
            {
                var dock = ConveyorSystem.ConveyorDockFor(s);
                if (dock != null)
                    o.Add(new Bottleneck
                    {
                        id = "conveyor", tone = Tone.info,
                        title = $"Fit a conveyor at Dock {dock.number}",
                        detail = $"Deliveries there would ride a conveyor straight to the sorting area, one forklift trip instead of two. {Format.FmtMoney(Conveyors.CONVEYOR.fitCost)}, from the dock's panel.",
                        entity = new EntityRef(EntityKind.dock, dock.id),
                    });
            }
            o.AddRange(CapacityIssue(s));
            o.AddRange(ClientIssues(s));
            // round 7: a side of the work no forklift's role takes (Gameplay7Views)
            o.AddRange(Gameplay7Views.Issues(s));
            int Order(Tone t) => t == Tone.bad ? 0 : t == Tone.warn ? 1 : t == Tone.info ? 2 : t == Tone.accent ? 3 : t == Tone.neutral ? 4 : 5;
            o.StableSort((a, b) => Order(a.tone) - Order(b.tone));
            if (o.Count > 6) o.RemoveRange(6, o.Count - 6);
            return o;
        }

        /// <summary>What a truck held at a door is waiting for, as Needs attention puts it.</summary>
        static readonly Dictionary<DelayCause, string> HELD_FOR = new Dictionary<DelayCause, string>
        {
            [DelayCause.stock] = "stock", [DelayCause.forklift] = "a forklift", [DelayCause.storage] = "rack space", [DelayCause.picking] = "its picks",
            [DelayCause.lanes] = "a lane", [DelayCause.sorting] = "the conveyor to clear", [DelayCause.fault] = "a repair",
        };

        /// <summary>
        /// Why trucks wait for a door, from the doors themselves: each direction's waiting trucks against the doors it may
        /// use, the doors shut for a fault, and the doors held by a truck that is itself waiting. "2 orders for 1 order door
        /// (Dock 1's truck waits for stock). " or ''.
        /// </summary>
        public static string YardWhy(GameState s, List<Truck> waiting)
        {
            var parts = new List<string>();
            foreach (var dir in new[] { TruckDirection.outbound, TruckDirection.inbound })
            {
                int n = waiting.Count(t => t.direction == dir);
                if (n == 0) continue;
                var may = s.docks.Values.Filter(d => d.conveyor != DockConveyor.fitting && Takes(d, dir));
                var open = may.Filter(d => d.status != DockStatus.offline);
                var notes = new List<string>();
                int shut = may.Count - open.Count;
                if (shut > 0) notes.Add($"{shut} shut for a fault");
                foreach (var d in open)
                {
                    var t = !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                    if (t?.status == TruckStatus.waiting && t.assignedDock == d.id && t.waitCause != null)
                        notes.Add($"{DockName(d)}'s truck waits for {(HELD_FOR.TryGetValue(t.waitCause.Value, out var w) ? w : "its work")}");
                }
                string what = dir == TruckDirection.inbound ? Format.Plural(n, "delivery", "deliveries") : Format.Plural(n, "order");
                parts.Add($"{what} for {may.Count} {(dir == TruckDirection.inbound ? "delivery" : "order")} door{(may.Count == 1 ? "" : "s")}{(notes.Count > 0 ? $" ({string.Join(", ", notes)})" : "")}");
            }
            return parts.Count > 0 ? $"{string.Join("; ", parts)}. " : "";
        }

        /// <summary>The rush-hour forecast over capacity: the limit that gives first, why and what would help, pointing at its place.</summary>
        static List<Bottleneck> CapacityIssue(GameState s)
        {
            var none = new List<Bottleneck>();
            var f = CapacityForecast.Forecast(s);
            if (f.bottleneck == null) return none;
            var d = f.Dim(f.bottleneck.Value);
            // a door queue with a high risk names the doors below the mark too: trucks are likely to wait at the rush
            var q = d.id == CapacityId.docks ? CapacityForecast.HighestQueue(d) : null;
            if (f.status != CapacityStatus.overloaded && !(q != null && f.status == CapacityStatus.stretched)) return none;
            var v = Capacity.View(s, f);
            var L = GetLayout(s);
            var docks = s.docks.Values;
            // the doors the queue is for (a conveyor door only takes deliveries)
            Dock firstDock = q != null
                ? docks.FindFirst(x => q.direction == QueueDirection.inbound ? x.conveyor == DockConveyor.fitted || (x.conveyor == null && x.mode != DockMode.outbound) : x.conveyor == null && x.mode != DockMode.inbound) ?? docks.At(0)
                : docks.At(0);
            var upgrade = v.actions.FindFirst(a => a.kind == CapacityActionKind.upgrade);
            string detail = v.why != "" && v.advice != "" ? $"{v.why} {v.advice}" : v.why != "" ? v.why : v.advice;
            if (q != null && f.status != CapacityStatus.overloaded)
                return new List<Bottleneck>
                {
                    new Bottleneck
                    {
                        id = "capacity", tone = Tone.info,
                        title = $"Rush-hour forecast: trucks likely to queue for the {(q.shared ? "doors" : q.direction == QueueDirection.inbound ? "delivery door" : "order door")}{(!q.shared && q.doors > 1 ? "s" : "")}",
                        detail = detail,
                        entity = firstDock != null ? new EntityRef(EntityKind.dock, firstDock.id) : null,
                        upgrade = upgrade?.id,
                    },
                };
            var chargers = s.chargers.Keys;
            string charger = chargers.Count > 0 ? chargers[0] : null;
            EntityRef entity =
                d.id == CapacityId.sorting || d.id == CapacityId.sorters
                    ? (L.sortSlotIds.Count > 0 && !string.IsNullOrEmpty(L.sortSlotIds[0]) ? new EntityRef(EntityKind.slot, L.sortSlotIds[0]) : null)
                    : (d.id == CapacityId.docks || d.id == CapacityId.doorLanes) && firstDock != null
                        ? new EntityRef(EntityKind.dock, firstDock.id)
                        : d.id == CapacityId.charging && charger != null
                            ? new EntityRef(EntityKind.charger, charger)
                            : d.id == CapacityId.storage
                                ? new EntityRef(EntityKind.warehouse, "site")
                                : null;
            return new List<Bottleneck>
            {
                new Bottleneck
                {
                    id = "capacity", tone = Tone.warn,
                    title = $"Rush-hour forecast: {Capacity.LIMIT_LABEL[d.id]} {Js.S(JsMath.Round((d.utilisation ?? 0) * 100))}%",
                    detail = detail,
                    entity = entity,
                    upgrade = upgrade?.id,
                    staff = v.actions.Any(a => a.kind == CapacityActionKind.staff) && upgrade == null,
                },
            };
        }

        /// <summary>Clients unhappy with the service, and contract offers waiting for an answer.</summary>
        static List<Bottleneck> ClientIssues(GameState s)
        {
            var o = new List<Bottleneck>();
            foreach (var c in s.contracts.active.ValuesInPlace)
            {
                if (c.status != ContractStatus.active || c.warnedAt < 0) continue;
                int left = Math.Max(0, Contracts.SLA.grace - c.sinceWarning);
                // an opening client in its first term stays to its end: what is at stake is the renewal
                string then = ContractSystem.InStarterTerm(s, c) ? "Put it right, or they will not renew." : $"{left} more shipment{(left == 1 ? "" : "s")} to put it right, or they leave.";
                o.Add(new Bottleneck
                {
                    id = $"sla:{c.id}", tone = Tone.bad,
                    title = $"{c.client} is unhappy with the service",
                    detail = $"{Js.S(JsMath.Round(ContractSystem.OnTimeShare(c) * 100))}% on time against {Js.S(JsMath.Round(c.terms.sla * 100))}% agreed. {then}",
                    entity = null,
                    contracts = true,
                });
            }
            var offers = new List<ContractOffer>(s.contracts.offers);
            offers.StableSort((a, b) => a.expiresAt - b.expiresAt);
            if (offers.Count > 0)
            {
                var first = offers[0];
                bool renewal = offers.Count == 1 && !string.IsNullOrEmpty(first.renewalOf);
                o.Add(new Bottleneck
                {
                    id = "offers", tone = Tone.info,
                    title = offers.Count > 1 ? $"{offers.Count} contract offers waiting" : renewal ? $"{first.client} would like to renew" : $"Contract offer from {first.client}",
                    detail = $"{(offers.Count > 1 ? "The first expires" : "Expires")} in {ContractViews.Remaining(first.expiresAt - s.time)}.{OfferLine(s, first)} Weigh the extra work in the Contracts tab.",
                    entity = null,
                    contracts = true,
                });
            }
            return o;
        }

        /// <summary>" If accepted: Sorting area 109%, likely the bottleneck." (the Contracts tab's estimate), or ''.</summary>
        static string OfferLine(GameState s, ContractOffer o)
        {
            var c = !string.IsNullOrEmpty(o.renewalOf) ? s.contracts.active[o.renewalOf] : null;
            var w = Capacity.Offer(s, c != null ? new ForecastChange { replace = new ForecastReplace { contractId = c.id, terms = o.terms } } : new ForecastChange { add = new ForecastAdd { terms = o.terms, skus = o.skus } });
            return w.summary != "" ? $" {(c != null ? "Renewed" : "If accepted")}, rush-hour estimate: {w.summary}" : "";
        }

        /// <summary>Recent ledger lines for the economy panel.</summary>
        public static List<LedgerRow> LedgerRows(GameState s, int n = 6)
        {
            var o = new List<LedgerRow>();
            var l = s.economy.ledger;
            for (int i = l.Count - 1; i >= Math.Max(0, l.Count - n); i--)
                o.Add(new LedgerRow { t = Format.ClockString(l[i].t), label = l[i].label, amount = JsMath.Round(l[i].amount), kind = l[i].kind });
            return o;
        }
    }
}
