using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    public enum CapacityId { forklifts, docks, sorting, sorters, doorLanes, charging, storage }

    /// <summary>How a figure is known: from a model calibrated on the simulation, a rougher estimate, or not at all.</summary>
    public enum Confidence { modelled, estimated, unknown }

    public enum CapacityStatus { room, stretched, overloaded, unknown }

    public enum Assumption { rushHours, steadyStock, evenDoors, crewRoster, autoCrew, measuredLanes, doorQueues }

    public enum RiskKind { shiftShort, noSorters, chargeThreshold, breakdowns, racksNearFull, zoneFull, oneDoor, doorQueue }

    public sealed class CapacityDimension
    {
        public CapacityId id;
        /// <summary>False where the site has no such limit (no sorting area: no sorting figure, rather than 0%).</summary>
        public bool applicable;
        /// <summary>Share of the limit used at the busiest hour of the tightest shift (1 = flat out); null when not applicable.</summary>
        public double? utilisation;
        public Confidence confidence;
        /// <summary>The shift whose rush it is tightest in (for the crew-dependent limits).</summary>
        public ShiftId? shift;
        public double? demandPerHour;
        public double? capacityPerHour;
        /// <summary>The lane it is tightest in ('sort').</summary>
        public string zone;
        /// <summary>The doors only: the direction whose doors give first, where one does before the doors as a whole.</summary>
        public QueueDirection? side;
        /// <summary>Nobody or nothing to do the work: utilisation is shown as overloaded.</summary>
        public bool? noSupply;
        /// <summary>The doors only: each direction's likely wait for a door at the rush.</summary>
        public List<DirectionQueue> queue;
    }

    /// <summary>Something that can still go wrong that the figures do not include (only the fields of its kind are set).</summary>
    public sealed class Risk
    {
        public RiskKind kind;
        public ShiftId? shift;
        public int? operators;
        public int? forklifts;
        public double? threshold;
        public double? fill;
        public SlotZone? zone;
        public QueueDirection? direction;
        public double? minutes;
        public double? doors;
        public QueueRisk? risk;
        public QueueCause? cause;
        public bool? shared;
    }

    public sealed class ForecastPallets
    {
        public double inPerHour;
        public double outPerHour;
        public double conveyedShare;
    }

    public sealed class CapacityForecastResult
    {
        /// <summary>The largest utilisation among the limits that apply (null with no contracts and no change to weigh).</summary>
        public double? overall;
        public CapacityId? bottleneck;
        public CapacityStatus status;
        public List<CapacityDimension> dimensions = new List<CapacityDimension>();
        public ForecastPallets pallets;
        public List<Assumption> assumptions = new List<Assumption>();
        public List<Risk> risks = new List<Risk>();

        public CapacityDimension Dim(CapacityId id) => dimensions.Find(d => d.id == id);
    }

    public sealed class ForecastAdd
    {
        public ContractTerms terms;
        public List<string> skus;
    }

    public sealed class ForecastReplace
    {
        public string contractId;
        public ContractTerms terms;
    }

    public sealed class CrewChange
    {
        public ShiftId shift;
        public FloorRole role;
        public int delta;
    }

    /// <summary>What the forecast weighs on top of the site as it is.</summary>
    public sealed class ForecastChange
    {
        /// <summary>An offer: its terms and products.</summary>
        public ForecastAdd add;
        /// <summary>A renewal: these terms in place of contract `contractId`'s.</summary>
        public ForecastReplace replace;
        /// <summary>One more level of an upgrade.</summary>
        public UpgradeId? upgrade;
        /// <summary>Crew changes: operators or sorters added (or taken off) on a shift.</summary>
        public List<CrewChange> crew;
    }

    public sealed class ZoneStock
    {
        public double general;
        public double cold;
        public double hazard;

        public double this[SlotZone z]
        {
            get => z == SlotZone.cold ? cold : z == SlotZone.hazard ? hazard : general;
            set
            {
                if (z == SlotZone.cold) cold = value;
                else if (z == SlotZone.hazard) hazard = value;
                else general = value;
            }
        }
    }

    public sealed class Demand
    {
        public double inPallets;
        public double outPallets;
        public double inDockMinutes;
        public double outDockMinutes;
        public double inTrucks;
        public double outTrucks;
        /// <summary>Share of the deliveries that can come at the rush: clients on off-peak deliveries send none then.</summary>
        public double inRushShare;
        public ZoneStock extraStock = new ZoneStock();
        public int contracts;
    }

    public struct RackCount
    {
        public double used;
        public double capacity;
    }

    public sealed class Supply
    {
        public bool hub;
        public int forklifts;
        public Dictionary<ShiftId, int> crew = new Dictionary<ShiftId, int>();
        public bool autoCrew;
        public int docks;
        public int inForkliftDoors;
        public int conveyorDoors;
        public int outDoors;
        public int bothDoors;
        public double conveyedShare;
        public bool sortingArea;
        public Dictionary<ShiftId, int> sorters = new Dictionary<ShiftId, int>();
        public double sortRate;
        public double speed;
        public double laneVisit;
        public int chargers;
        public double chargeRate;
        public double energyPerMove;
        public double chargeThreshold;
        public RackCount general, cold, hazard;

        public RackCount Racks(SlotZone z) => z == SlotZone.cold ? cold : z == SlotZone.hazard ? hazard : general;

        public Supply Copy()
        {
            var o = (Supply)MemberwiseClone();
            o.crew = new Dictionary<ShiftId, int>(crew);
            o.sorters = new Dictionary<ShiftId, int>(sorters);
            return o;
        }
    }

    /// <summary>
    /// Capacity forecast (the original `systems/capacityForecast.ts`): how close a site's signed contracts (plus an offer
    /// or a renewal being weighed, or with an upgrade or a crew change in mind) bring each of its real limits at the
    /// busiest hour of each shift, and which one gives first: the forklifts on each shift's crew, the doors (and their
    /// queues), the sorting area's one-forklift lane, the sorters, the busiest door's lane, the chargers and the racks.
    /// Demand comes from the contracts' terms alone (no random draw), so the same site always gets the same forecast.
    /// Pure: it reads the state and changes nothing.
    /// </summary>
    public static class CapacityForecast
    {
        static readonly ShiftId[] SHIFT_IDS = { ShiftId.day, ShiftId.evening, ShiftId.night };

        /// <summary>The terms a forecast counts: the active contracts', with a renewal's in place and an offer's added.</summary>
        static List<ContractTerms> TermsFor(GameState s, ForecastChange change)
        {
            var o = new List<ContractTerms>();
            foreach (var c in s.contracts.active.ValuesInPlace)
            {
                if (c.status != ContractStatus.active) continue;
                o.Add(change?.replace != null && change.replace.contractId == c.id ? change.replace.terms : c.terms);
            }
            if (change?.add != null) o.Add(change.add.terms);
            return o;
        }

        /// <summary>Pallets a delivery brings in steady state: what the orders take (smaller loads, the same number of trucks).</summary>
        static double SteadyIn(ContractTerms t) => Math.Min(InboundPallets(t.pallets), (t.outPerDay * OutboundPallets(t.pallets)) / Math.Max(0.1, t.inPerDay));

        /// <summary>Stock a client keeps on site at these terms (pallets): COVER_HOURS of its orders.</summary>
        public static double CoverStock(ContractTerms t) => (t.outPerDay * OutboundPallets(t.pallets) * COVER_HOURS) / 24;

        static SlotZone RackZoneOf(string sku)
        {
            var st = Products.Product(sku).storage;
            return st == StorageType.cold ? SlotZone.cold : st == StorageType.hazard ? SlotZone.hazard : SlotZone.general;
        }

        public static Demand DemandOf(GameState s, Supply sup, ForecastChange change = null)
        {
            var terms = TermsFor(s, change);
            double inPallets = 0, outPallets = 0, inDockMinutes = 0, outDockMinutes = 0, inTrucks = 0, outTrucks = 0, inRush = 0;
            double inPerPallet = sup.conveyedShare * WORKLOAD.conveyorPerPallet + (1 - sup.conveyedShare) * WORKLOAD.dockPerPallet;
            bool hub = s.building?.hub == true;
            foreach (var t in terms)
            {
                double pOut = OutboundPallets(t.pallets);
                double pIn = SteadyIn(t);
                inPallets += (t.inPerDay * pIn) / 24;
                outPallets += (t.outPerDay * pOut) / 24;
                inDockMinutes += t.inPerDay * UnloadMinutes(hub, pIn, inPerPallet);
                outDockMinutes += t.outPerDay * LoadMinutes(hub, pOut);
                inTrucks += t.inPerDay;
                outTrucks += t.outPerDay;
                if (t.offPeak != true) inRush += t.inPerDay;
            }
            // the stock an offer's client will keep (and, for a renewal, the change in it), by the zone its products need
            var extra = new ZoneStock();
            if (change?.add != null)
            {
                var skus = change.add.skus != null && change.add.skus.Count > 0 ? change.add.skus : new List<string> { "?" };
                double each = CoverStock(change.add.terms) / skus.Count;
                foreach (var sku in skus) extra[sku == "?" ? SlotZone.general : RackZoneOf(sku)] += each;
            }
            if (change?.replace != null)
            {
                var c = s.contracts.active[change.replace.contractId];
                if (c != null)
                {
                    double each = (CoverStock(change.replace.terms) - CoverStock(c.terms)) / Math.Max(1, c.skus.Count);
                    var skus = c.skus.Count > 0 ? c.skus : new List<string> { "?" };
                    foreach (var sku in skus) extra[sku == "?" ? SlotZone.general : RackZoneOf(sku)] += each;
                }
            }
            return new Demand
            {
                inPallets = inPallets,
                outPallets = outPallets,
                inDockMinutes = inDockMinutes,
                outDockMinutes = outDockMinutes,
                inTrucks = inTrucks,
                outTrucks = outTrucks,
                inRushShare = inTrucks > 0 ? inRush / inTrucks : 1,
                extraStock = extra,
                contracts = terms.Count,
            };
        }

        /// <summary>The speed kit's effect on a lane visit: the driving half of it is quicker (the sim's +12% a level), the lifting is not.</summary>
        static double LaneVisitFactor(int speedLevel) => 0.5 + 0.5 / (1 + 0.12 * speedLevel);

        public static Supply SupplyOf(GameState s)
        {
            var fx = Sites.EffectiveFixtures(s);
            var docks = s.docks.Values;
            int belts = docks.Count(d => d.conveyor == DockConveyor.fitted);
            int both = docks.Count(d => d.conveyor == null && d.mode == DockMode.any);
            int forklifts = s.forklifts.Count;
            bool autoCrew = s.staffing.roster.autoCrew;
            var crew = new Dictionary<ShiftId, int>();
            var sorters = new Dictionary<ShiftId, int>();
            foreach (var sh in SHIFT_IDS)
            {
                crew[sh] = autoCrew ? forklifts : Math.Min(forklifts, StaffSystem.Wanted(s, sh, StaffRole.@operator));
                sorters[sh] = fx.sortingArea ? StaffSystem.Wanted(s, sh, StaffRole.sorter) : 0;
            }
            var L = GetLayout(s);
            RackCount Zone(SlotZone z)
            {
                var c = Helpers.StorageCounts(s, L, z);
                return new RackCount { used = c.used + c.reserved, capacity = c.capacity };
            }
            bool hub = s.building?.hub == true;
            bool auto = s.upgrades.Get(UpgradeId.automatedSorting) > 0;
            return new Supply
            {
                forklifts = forklifts,
                crew = crew,
                autoCrew = autoCrew,
                docks = fx.docks + fx.inDocks,
                inForkliftDoors = docks.Count(d => d.conveyor == null && d.mode != DockMode.outbound),
                conveyorDoors = belts,
                outDoors = docks.Count(d => d.conveyor == null && d.mode != DockMode.inbound),
                bothDoors = both,
                conveyedShare = belts != 0 ? (double)belts / (belts + both) : 0,
                sortingArea = fx.sortingArea,
                hub = hub,
                sorters = sorters,
                sortRate = (hub ? CAPACITY.hubSorterPerHour : CAPACITY.sorterPerHour) * (auto ? 2 : 1),
                speed = (1 + 0.04 * s.upgrades.Get(UpgradeId.forkliftSpeed)) * (auto ? 1.05 : 1),
                laneVisit = LaneVisitFactor(s.upgrades.Get(UpgradeId.forkliftSpeed)),
                chargers = fx.chargers,
                chargeRate = FORKLIFT.chargeRate * (1 + 0.6 * s.upgrades.Get(UpgradeId.fastCharger)),
                energyPerMove = CAPACITY.energyPerMove * (s.upgrades.Get(UpgradeId.forkliftBattery) > 0 ? 0.65 : 1),
                chargeThreshold = s.settings.chargeThreshold,
                general = Zone(SlotZone.general),
                cold = Zone(SlotZone.cold),
                hazard = Zone(SlotZone.hazard),
            };
        }

        /// <summary>
        /// The site with one more level of an upgrade, or a crew change, as far as the forecast is concerned (a copy; the
        /// state is not touched). Upgrades the forecast does not model come back unchanged.
        /// </summary>
        public static Supply ApplyChange(GameState s, Supply sup, ForecastChange change = null)
        {
            var o = sup.Copy();
            var id = change?.upgrade;
            if (id != null)
            {
                int lvl = s.upgrades.Get(id.Value);
                switch (id.Value)
                {
                    case UpgradeId.buyForklift:
                        o.forklifts++;
                        // a new forklift is crewed only where every forklift is crewed; a roster set by hand needs another operator
                        if (o.autoCrew) foreach (var sh in SHIFT_IDS) o.crew[sh]++;
                        break;
                    case UpgradeId.extraDock:
                        o.docks++;
                        // at a hub the new door loads orders only; the classic building's is open to both
                        if (s.building?.hub == true) o.outDoors++;
                        else
                        {
                            o.inForkliftDoors++;
                            o.outDoors++;
                            o.bothDoors++;
                        }
                        o.conveyedShare = o.conveyorDoors != 0 ? (double)o.conveyorDoors / (o.conveyorDoors + o.bothDoors) : 0;
                        break;
                    case UpgradeId.inboundDock:
                        o.docks++;
                        o.conveyorDoors++;
                        o.conveyedShare = o.conveyorDoors != 0 ? (double)o.conveyorDoors / (o.conveyorDoors + o.bothDoors) : 0;
                        break;
                    case UpgradeId.forkliftSpeed:
                        o.speed *= (1 + 0.04 * (lvl + 1)) / (1 + 0.04 * lvl);
                        o.laneVisit = LaneVisitFactor(lvl + 1);
                        break;
                    case UpgradeId.automatedSorting:
                        if (lvl == 0)
                        {
                            o.speed *= 1.05;
                            o.sortRate *= 2;
                        }
                        break;
                    case UpgradeId.fastCharger:
                        o.chargeRate = FORKLIFT.chargeRate * (1 + 0.6 * (lvl + 1));
                        o.chargers = Math.Min(Sites.FIXTURE_LIMITS.chargers, Math.Max(o.chargers, 3));
                        break;
                    case UpgradeId.forkliftBattery:
                        if (lvl == 0) o.energyPerMove *= 0.65;
                        break;
                    case UpgradeId.sortingArea:
                        if (!o.sortingArea)
                        {
                            o.sortingArea = true;
                            // the purchase puts a sorter on every shift that has none
                            foreach (var sh in SHIFT_IDS) o.sorters[sh] = Math.Max(1, o.sorters[sh]);
                        }
                        break;
                    case UpgradeId.expandedStorage:
                    {
                        // another rack line: as many positions as an average line of the general racks now
                        var fx = Sites.EffectiveFixtures(s);
                        double per = fx.rackFaces > 0 ? o.general.capacity / fx.rackFaces : 0;
                        o.general = new RackCount { used = o.general.used, capacity = o.general.capacity + JsMath.Round(per) };
                        break;
                    }
                }
            }
            if (change?.crew != null)
                foreach (var c in change.crew)
                {
                    if (c.role == FloorRole.@operator) o.crew[c.shift] = Math.Max(0, Math.Min(o.forklifts, o.crew[c.shift] + c.delta));
                    else if (o.sortingArea) o.sorters[c.shift] = Math.Max(0, Math.Min(Config.Staff.STAFF.maxSorters, o.sorters[c.shift] + c.delta));
                }
            return o;
        }

        /// <summary>Upgrades whose effect the forecast models (the others change nothing it measures, and the view says so).</summary>
        public static readonly UpgradeId[] FORECAST_UPGRADES =
        {
            UpgradeId.buyForklift, UpgradeId.extraDock, UpgradeId.inboundDock, UpgradeId.forkliftSpeed, UpgradeId.automatedSorting,
            UpgradeId.fastCharger, UpgradeId.forkliftBattery, UpgradeId.sortingArea, UpgradeId.expandedStorage,
        };

        /// <summary>
        /// The door the Contracts tab offers for a door shortage: at a hub, an inbound door when the deliveries' doors give
        /// first (the queue's direction, or the share), otherwise another loading dock; the classic building's dock is open
        /// to both directions, so it is always that.
        /// </summary>
        public static UpgradeId DoorRemedy(GameState s, CapacityDimension docks)
        {
            if (s.building?.hub != true || docks == null) return UpgradeId.extraDock;
            var q = HighestQueue(docks);
            bool inbound = q != null ? q.direction == QueueDirection.inbound : docks.side == QueueDirection.inbound;
            return inbound && Sites.CanBuyUpgrade(s, UpgradeId.inboundDock) ? UpgradeId.inboundDock : UpgradeId.extraDock;
        }

        /// <summary>The door queue with a high risk and the longest wait, or null (the views' common pick).</summary>
        public static DirectionQueue HighestQueue(CapacityDimension docks)
        {
            if (docks?.queue == null) return null;
            var high = docks.queue.Filter(x => x.risk == QueueRisk.high);
            high.StableSort((a, b) => b.waitMinutes - a.waitMinutes);
            return high.Count > 0 ? high[0] : null;
        }

        public static bool UpgradeModelled(UpgradeId id) => Array.IndexOf(FORECAST_UPGRADES, id) >= 0;

        /// <summary>Load at a shift's busiest hour relative to the day's average (the rush hours for day and evening).</summary>
        public static double ShiftPeak(ShiftId shift)
        {
            var def = Config.Staff.SHIFT_BY_ID[shift];
            double top = 0;
            for (int q = 0; q < 24 * 4; q++)
            {
                double h = q / 4.0;
                bool inShift = def.start < def.end ? h >= def.start && h < def.end : h >= def.start || h < def.end;
                if (inShift) top = Math.Max(top, RateAt(h));
            }
            return top / RATE_MEAN;
        }

        const double HOUR = CAPACITY.simSecondsPerHour;
        /// <summary>Rack fill from which the racks can be named the bottleneck (put-aways slow from STORAGE.nearFull).</summary>
        const double STORAGE_MARK = 0.85;
        /// <summary>Utilisation shown for a limit with no supply at all (nobody to do the work).</summary>
        public const double NO_SUPPLY = 9.99;

        static (double u, bool none) Ratio(double demand, double capacity)
        {
            if (demand <= 0) return (0, false);
            if (!(capacity > 0)) return (NO_SUPPLY, true);
            double u = demand / capacity;
            return (Js.Finite(u) ? Math.Min(NO_SUPPLY, u) : NO_SUPPLY, false);
        }

        public static CapacityForecastResult ForecastFrom(Demand d, Supply sup, double? threshold = null)
        {
            var dims = new List<CapacityDimension>();
            double conveyed = sup.sortingArea ? sup.conveyedShare : 0;
            // forklift moves per pallet (at the hub the sorters push every cage to a holding row: no forklift move until the pick)
            double inMoves = sup.hub ? 0 : conveyed + (1 - conveyed) * (sup.sortingArea ? WORKLOAD.sortedInboundMoves : 1);
            double movesAvg = d.inPallets * inMoves + d.outPallets * WORKLOAD.outboundMoves;
            bool any = d.contracts > 0;

            // forklifts, on each shift's crew at its busiest hour
            {
                CapacityDimension worst = null;
                foreach (var sh in SHIFT_IDS)
                {
                    double demand = movesAvg * ShiftPeak(sh);
                    int n = sup.crew[sh];
                    double cap = n > 0 ? WORKLOAD.movesPerHour * JsMath.Pow(n, WORKLOAD.fleetExponent) * sup.speed : 0;
                    var r = Ratio(demand, cap);
                    if (worst == null || r.u > worst.utilisation.Value)
                        worst = new CapacityDimension { id = CapacityId.forklifts, applicable = true, utilisation = r.u, confidence = Confidence.modelled, shift = sh, demandPerHour = demand, capacityPerHour = cap, noSupply = r.none };
                }
                dims.Add(worst);
            }

            // doors (all doors, and each direction at the doors it may use), at the rush
            {
                double day = 24 * 60 * WORKLOAD.dockUsable;
                int takesIn = sup.inForkliftDoors + sup.conveyorDoors;
                // deliveries at the rush: none from clients on off-peak deliveries
                double inRushMinutes = d.inDockMinutes * d.inRushShare;
                double s0 = (inRushMinutes + d.outDockMinutes) / (Math.Max(1, sup.docks) * day);
                double s1 = inRushMinutes != 0 ? inRushMinutes / (Math.Max(1, takesIn) * day) : 0;
                double s2 = d.outDockMinutes != 0 ? d.outDockMinutes / (Math.Max(1, sup.outDoors) * day) : 0;
                double u = Math.Max(Math.Max(s0, s1), s2) * PEAK_LOAD;
                QueueDirection? side = s1 > s0 && s1 >= s2 ? QueueDirection.inbound : s2 > s0 ? QueueDirection.outbound : (QueueDirection?)null;
                bool noDoor = (d.inDockMinutes > 0 && takesIn == 0) || (d.outDockMinutes > 0 && sup.outDoors == 0);
                double PerHour(double perDay) => (perDay * PEAK_LOAD) / 24;
                var queue = DockQueue.DoorQueues(
                    new DoorSet { inOnly = sup.conveyorDoors + sup.inForkliftDoors - sup.bothDoors, outOnly = sup.outDoors - sup.bothDoors, both = sup.bothDoors },
                    new DoorStream { trucksPerHour = PerHour(d.inTrucks * d.inRushShare), minutesPerTruck = d.inTrucks > 0 ? (d.inDockMinutes / d.inTrucks) * DockQueue.DOOR_QUEUE.inScale : 0 },
                    new DoorStream { trucksPerHour = PerHour(d.outTrucks), minutesPerTruck = d.outTrucks > 0 ? (d.outDockMinutes / d.outTrucks) * DockQueue.DOOR_QUEUE.outScale : 0 },
                    DockQueue.DOOR_QUEUE);
                dims.Add(new CapacityDimension { id = CapacityId.docks, applicable = true, utilisation = noDoor ? NO_SUPPLY : Math.Min(NO_SUPPLY, u), confidence = Confidence.modelled, noSupply = noDoor, queue = queue, side = side });
            }

            // the sorting area's lane: one forklift at a time (the classic building's; at the hub the sorters are the limit)
            if (sup.sortingArea && !sup.hub)
            {
                double drops = d.inPallets * (1 - conveyed) * PEAK_LOAD;
                double takes = d.inPallets * PEAK_LOAD;
                double busy = (drops * CAPACITY.sortDropSeconds + takes * CAPACITY.sortTakeSeconds) * sup.laneVisit;
                var r = Ratio(busy, HOUR * CAPACITY.laneUsable);
                dims.Add(new CapacityDimension { id = CapacityId.sorting, applicable = true, utilisation = r.u, confidence = Confidence.modelled, zone = "sort", demandPerHour = drops + takes, capacityPerHour = busy > 0 ? ((drops + takes) / busy) * HOUR * CAPACITY.laneUsable : (double?)null });
            }
            else dims.Add(new CapacityDimension { id = CapacityId.sorting, applicable = false, utilisation = null, confidence = Confidence.modelled });

            // the sorters, on each shift's roster at its busiest hour
            if (sup.sortingArea)
            {
                CapacityDimension worst = null;
                foreach (var sh in SHIFT_IDS)
                {
                    double demand = d.inPallets * ShiftPeak(sh);
                    double cap = sup.sorters[sh] * sup.sortRate;
                    // with nobody at the benches the classic building's lanes are cleared unsorted: not a limit on the flow;
                    // at the hub the cages wait at the chutes for a sorter, so a shift with none has no supply
                    (double u, bool none) r = sup.sorters[sh] > 0 ? Ratio(demand, cap) : sup.hub ? Ratio(demand, 0) : (0.0, false);
                    if (worst == null || r.u > worst.utilisation.Value)
                        worst = new CapacityDimension { id = CapacityId.sorters, applicable = true, utilisation = r.u, confidence = Confidence.estimated, shift = sh, demandPerHour = demand, capacityPerHour = cap, noSupply = r.none };
                }
                dims.Add(worst);
            }
            else dims.Add(new CapacityDimension { id = CapacityId.sorters, applicable = false, utilisation = null, confidence = Confidence.modelled });

            // the busiest door's lane
            {
                double inEach = sup.inForkliftDoors > 0 ? (d.inPallets * (1 - conveyed) * PEAK_LOAD) / sup.inForkliftDoors : 0;
                double outEach = sup.outDoors > 0 ? (d.outPallets * PEAK_LOAD) / sup.outDoors : 0;
                // a door open to both takes its share of each
                double both = sup.bothDoors > 0 ? inEach + outEach : 0;
                double inOnly = sup.inForkliftDoors - sup.bothDoors > 0 ? inEach : 0;
                double outOnly = sup.outDoors - sup.bothDoors > 0 ? outEach : 0;
                double Visits(double inPal, double outPal) => (inPal * CAPACITY.doorInSeconds + outPal * CAPACITY.doorOutSeconds * CAPACITY.doorOutVisits) * sup.laneVisit;
                double busiest = Math.Max(Math.Max(sup.bothDoors > 0 ? Visits(inEach, outEach) : 0, Visits(inOnly, 0)), Visits(0, outOnly)) * CAPACITY.doorSkew;
                var r = Ratio(busiest, HOUR * CAPACITY.laneUsable);
                // `both || inOnly || outOnly` (the first that is not 0)
                double shown = both != 0 && !double.IsNaN(both) ? both : inOnly != 0 && !double.IsNaN(inOnly) ? inOnly : outOnly;
                dims.Add(new CapacityDimension { id = CapacityId.doorLanes, applicable = sup.docks > 0, utilisation = r.u, confidence = Confidence.estimated, demandPerHour = shown });
            }

            // chargers: the energy the day's work takes against what the chargers put back
            {
                double need = movesAvg * sup.energyPerMove;
                double give = sup.chargers * sup.chargeRate * HOUR * CAPACITY.chargerUsable;
                var r = Ratio(need, give);
                dims.Add(new CapacityDimension { id = CapacityId.charging, applicable = sup.forklifts > 0, utilisation = sup.forklifts > 0 ? r.u : (double?)null, confidence = Confidence.estimated, demandPerHour = need, capacityPerHour = give, noSupply = r.none });
            }

            // racks: the general racks' fill today plus the stock an offer's client keeps; the cold room and the hazard cage
            // only for an offer whose goods need them
            {
                var g = sup.general;
                double worst = g.capacity > 0 ? (g.used + Math.Max(0, d.extraStock.general)) / g.capacity : 0;
                foreach (var z in new[] { SlotZone.cold, SlotZone.hazard })
                {
                    double extra = d.extraStock[z];
                    if (extra <= 0.5) continue;
                    var r = sup.Racks(z);
                    worst = Math.Max(worst, r.capacity > 0 ? (r.used + extra) / r.capacity : NO_SUPPLY);
                }
                bool anyRacks = g.capacity > 0 || worst > 0;
                dims.Add(new CapacityDimension { id = CapacityId.storage, applicable = anyRacks, utilisation = anyRacks ? Math.Min(NO_SUPPLY, worst) : (double?)null, confidence = Confidence.modelled, noSupply = worst >= NO_SUPPLY });
            }

            // the overall figure and the bottleneck: the largest of the limits that apply (an estimate names the
            // bottleneck only when it is clearly the tightest; the racks only once they are nearly full)
            var live = dims.Filter(x => x.applicable && x.utilisation != null);
            double Rank(CapacityDimension x) => x.id == CapacityId.storage && x.utilisation.Value < STORAGE_MARK ? 0 : x.utilisation.Value * (x.confidence == Confidence.estimated ? CAPACITY.estimateWeight : 1);
            CapacityDimension top = null;
            foreach (var x in live) if (top == null || Rank(x) > Rank(top)) top = x;
            double? overall = null;
            if (any && top != null)
            {
                double m = double.NegativeInfinity;
                foreach (var x in live) m = Math.Max(m, x.utilisation.Value);
                overall = m;
            }
            var status = overall == null ? CapacityStatus.unknown : overall >= 1 ? CapacityStatus.overloaded : overall >= 0.85 ? CapacityStatus.stretched : CapacityStatus.room;
            // a door queue with a high risk: trucks are likely to wait for a door at the rush although every limit is under
            // the mark. The site is stretched, and the doors are what gives first unless another limit is already at the mark
            var docks = dims.Find(x => x.id == CapacityId.docks);
            bool queued = docks.queue != null && docks.queue.Any(q => q.risk == QueueRisk.high);
            if (any && queued && status == CapacityStatus.room)
            {
                status = CapacityStatus.stretched;
                top = docks;
            }
            var assumptions = new List<Assumption> { Assumption.rushHours, Assumption.steadyStock, Assumption.evenDoors, sup.autoCrew ? Assumption.autoCrew : Assumption.crewRoster, Assumption.measuredLanes, Assumption.doorQueues };
            var risks = new List<Risk>();
            if (!sup.autoCrew)
            {
                int most = int.MinValue;
                foreach (var sh in SHIFT_IDS) most = Math.Max(most, sup.crew[sh]);
                foreach (var sh in SHIFT_IDS)
                    if (sup.crew[sh] < Math.Min(most, sup.forklifts)) risks.Add(new Risk { kind = RiskKind.shiftShort, shift = sh, operators = sup.crew[sh], forklifts = sup.forklifts });
            }
            if (sup.sortingArea)
                foreach (var sh in SHIFT_IDS)
                    if (sup.sorters[sh] == 0 && d.inPallets > 0) risks.Add(new Risk { kind = RiskKind.noSorters, shift = sh });
            double th = threshold ?? sup.chargeThreshold;
            if (th >= CAPACITY.highThreshold) risks.Add(new Risk { kind = RiskKind.chargeThreshold, threshold = th });
            {
                var g = sup.general;
                double fill = g.capacity > 0 ? g.used / g.capacity : 0;
                if (fill > STORAGE.nearFull) risks.Add(new Risk { kind = RiskKind.racksNearFull, fill = fill });
            }
            foreach (var z in new[] { SlotZone.cold, SlotZone.hazard })
            {
                var r = sup.Racks(z);
                if (r.capacity > 0 && r.used >= r.capacity * 0.95) risks.Add(new Risk { kind = RiskKind.zoneFull, zone = z });
            }
            // the door queues worth a note (medium or high)
            if (docks.queue != null)
                foreach (var q in docks.queue)
                    if (q.risk != QueueRisk.low)
                        risks.Add(new Risk { kind = RiskKind.doorQueue, direction = q.direction, minutes = q.waitMinutes, doors = q.doors, risk = q.risk, cause = q.cause == QueueCause.none ? QueueCause.bunching : q.cause, shared = q.shared });
            risks.Add(new Risk { kind = RiskKind.breakdowns });
            return new CapacityForecastResult
            {
                overall = overall,
                bottleneck = any && top != null ? top.id : (CapacityId?)null,
                status = status,
                dimensions = dims,
                pallets = new ForecastPallets { inPerHour = d.inPallets * PEAK_LOAD, outPerHour = d.outPallets * PEAK_LOAD, conveyedShare = conveyed },
                assumptions = assumptions,
                risks = risks,
            };
        }

        /// <summary>The site's capacity forecast, with an offer, a renewal, an upgrade or a crew change weighed in.</summary>
        public static CapacityForecastResult Forecast(GameState s, ForecastChange change = null)
        {
            var sup = ApplyChange(s, SupplyOf(s), change);
            return ForecastFrom(DemandOf(s, sup, change), sup);
        }
    }
}
