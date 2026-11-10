using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Levels;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Config.Vehicles;
using static WareFlow.Sim.Layout.Site;
using static WareFlow.Sim.Layout.TruckRoutes;

namespace WareFlow.Sim
{
    public sealed class NewGameOptions
    {
        public bool tutorial;
        public int? seed;
        /// <summary>true: a new career's small van unit; false (the default): the three-dock building from before warehouse sizes.</summary>
        public bool unit;
        /// <summary>How hard the career plays (DIFFICULTY); null or Standard: as it always was.</summary>
        public Difficulty? difficulty;
        /// <summary>Keep the real books (Config/Business): invoices on terms, rent and bills, recruitment; false: the classic economy.</summary>
        public bool business;
    }

    public sealed class SiteOpening
    {
        public int seed;
        /// <summary>Network clock: a new site starts in step with the others.</summary>
        public double time;
        public long tick;
        public int day;
        public double cash;
        public double reputation;
        public Progress progress;
        /// <summary>Operating preferences carried over from the site the player is running (null: the defaults).</summary>
        public SimSettings settings;
    }

    /// <summary>
    /// New game (the original `simulation/createInitialState.ts`): Southfield at 08:00 on day 1. A new career (`unit`) opens
    /// in the small unit: two van doors, three rack lines and two forklifts, with vans in the yard. The classic opening
    /// (the default) is the acceptance-test scenario, the building as it was before warehouse sizes. Both play the same
    /// scene with the same trucks, scaled to the building.
    /// </summary>
    public static class InitialState
    {
        static double Min(double m) => m * SIM_SECONDS_PER_GAME_MINUTE;

        public static GameState EmptyState(int seed, string siteId = "southfield")
        {
            var site = Sites.SiteDef(siteId);
            var stalls = new List<string>();
            foreach (var _ in STALL_XS) stalls.Add(null);
            return new GameState
            {
                schema = SAVE.version,
                seed = seed,
                rng = seed,
                time = 0,
                tick = 0,
                day = 1,
                siteId = site.id,
                siteName = site.name,
                docks = new OrderedMap<Dock>(),
                trucks = new OrderedMap<Truck>(),
                forklifts = new OrderedMap<Forklift>(),
                pallets = new OrderedMap<Pallet>(),
                slots = new OrderedMap<SlotState>(),
                tasks = new OrderedMap<Task>(),
                shipments = new OrderedMap<Shipment>(),
                chargers = new OrderedMap<Charger>(),
                stalls = stalls,
                gate = new GateState { entryOpen = 0, exitOpen = 0, entryTruck = null },
                locks = new OrderedMap<string>(),
                lockQueue = new OrderedMap<List<string>>(),
                economy = new Economy
                {
                    cash = START_CASH,
                    revenueToday = 0,
                    costsToday = 0,
                    penaltiesToday = 0,
                    revenueTotal = 0,
                    costsTotal = 0,
                    penaltiesTotal = 0,
                    feesToday = 0,
                    feesTotal = 0,
                    wagesPaidToday = 0,
                    costAccumulator = 0,
                    ledger = new List<LedgerEntry>(),
                    days = new List<DayRecord>(),
                },
                metrics = new Metrics
                {
                    onTimeWindow = new List<bool>(),
                    onTimeAtDayStart = 1,
                    stockAtDayStart = 0,
                    turnaroundSamples = new List<double>(),
                    waitSamples = new List<double>(),
                    dockBusy = 0,
                    dockTotal = 0,
                    forkliftBusy = 0,
                    forkliftTotal = 0,
                    completedToday = 0,
                    lateToday = 0,
                    putawayToday = 0,
                    outboundTrucksToday = 0,
                    inboundTrucksToday = 0,
                    moveStamps = new List<double>(),
                    series = new List<MetricSample>(),
                    lastSampleAt = 0,
                    shrinkToday = 0,
                    travelToday = 0,
                    travelMovesToday = 0,
                    travelYesterday = 0,
                    travelMovesYesterday = 0,
                    delayToday = new Dictionary<DelayCause, double>(),
                    lateByCause = new Dictionary<DelayCause, int>(),
                    repToday = new Dictionary<ReputationCause, double>(),
                    sortedToday = 0,
                    xpToday = 0,
                },
                progress = new Progress { level = 1, xp = 0, xpCurve = XP_CURVE.version, shipmentsCompleted = 0, goals = new List<string>(), devToolsUsed = false },
                reputation = START_REPUTATION,
                upgrades = new Dictionary<UpgradeId, int>(),
                events = new List<GameEvent>(),
                notifications = new List<GameNotification>(),
                scheduler = new Scheduler { nextEventAt = EVENTS.firstAfter, lastEventKinds = new List<EventKind>(), surge = 0 },
                counters = new Counters { truck = site.counters.truck, shipment = site.counters.shipment, pallet = site.counters.pallet, lot = site.counters.lot, task = 0, @event = 0, notification = 0 },
                tutorial = new TutorialState { active = false, step = 0, done = false, offered = false },
                settings = new SimSettings { autopilot = true, taskPolicy = TaskPolicy.balanced, chargeThreshold = 20, forkliftsPerDoor = TaskSystem.DOCK_LANE_comfortable },
                activeSkus = new List<string>(),
                gameOver = false,
                lastCapacityAlert = -1000,
                lowStockAlerted = new List<string>(),
                lastQueueAlert = -1000,
                yardJamSince = Format.NOT_SET,
                cashWarnedAt = -1,
                slotting = SlottingSystem.EmptySlotting(),
                yard = new YardState { tractor = null },
                staff = new OrderedMap<StaffMember>(),
                staffing = StaffSystem.EmptyStaffing(),
                contracts = ContractSystem.EmptyContracts(),
                office = OfficeEffects.EmptyOfficeLedger(),
                carPark = new CarParkState { overflowToday = 0 },
                weather = WeatherSystem.EmptyWeather(),
                safety = SafetySystem.EmptySafety(),
                appointments = Appointments.EmptyAppointments(),
                traffic = TrafficMeter.EmptyTraffic(),
                maintenance = Maintenance.EmptyMaintenance(seed),
            };
        }

        /// <summary>Make sure every dock, slot and charger in the current layout has state.</summary>
        public static SiteLayout SyncLayoutState(GameState s)
        {
            var L = GetLayout(s);
            foreach (var id in L.slots.Keys) if (s.slots[id] == null) s.slots[id] = new SlotState { palletId = null, reservedBy = null };
            // a new door at a site whose deliveries ride conveyors loads orders, like the site's other forklift doors; at
            // the hub every door is built for one kind of truck: the south wall's load orders, the north wall's are conveyor doors
            bool split = L.hub || s.docks.Some(d => d.conveyor != null);
            foreach (var d in L.docks)
            {
                if (s.docks[d.id] != null) continue;
                var dock = new Dock
                {
                    id = d.id,
                    number = d.number,
                    status = DockStatus.available,
                    truckId = null,
                    queue = new List<string>(),
                    mode = d.side == DockSide.north ? DockMode.inbound : split ? DockMode.outbound : DockMode.any,
                    offlineUntil = 0,
                    faultEventId = null,
                    trucksToday = 0,
                    busyTime = 0,
                    door = 0,
                };
                if (L.hub) dock.side = d.side;
                if (d.side == DockSide.north)
                {
                    dock.conveyor = DockConveyor.fitted;
                    dock.beltAt = s.time;
                }
                s.docks[d.id] = dock;
            }
            foreach (var c in L.chargers) if (s.chargers[c.id] == null) s.chargers[c.id] = new Charger { id = c.id, forkliftId = null, sessionsToday = 0, energyToday = 0 };
            ProgressionSystem.RefreshActiveSkus(s);
            return L;
        }

        sealed class Keyed
        {
            public string id;
            public double k;
        }

        /// <summary>
        /// Spread starting stock over the racks: general racks in a shuffled order that favours low levels, then the cold
        /// room and hazard cage, each pallet in the first free slot that accepts its product (deterministic per seed).
        /// </summary>
        static void SeedStock(GameState s, SiteLayout L, IEnumerable<KeyValuePair<string, int>> stock)
        {
            var general = L.rackSlotIds.Filter(id => L.slots[id].zone == SlotZone.general);
            var keyed = general.Map(id => new Keyed { id = id, k = Rng.NextRandom(s) + L.slots[id].level * 0.55 });
            keyed.StableSort((a, b) => a.k - b.k);
            var pool = keyed.Map(x => x.id);
            pool.AddRange(L.rackSlotIds.Filter(id => L.slots[id].zone != SlotZone.general));
            foreach (var kv in stock)
            {
                string sku = kv.Key;
                double left = kv.Value;
                int per = Products.Product(sku).unitsPerPallet;
                foreach (var slotId in pool)
                {
                    if (left <= 0) break;
                    if (s.slots[slotId].palletId != null || !Helpers.SlotAccepts(L.slots[slotId], sku)) continue;
                    double u = Math.Min(per, left);
                    var p = Factories.CreatePallet(s, sku, new PalletInSlot(slotId), u);
                    p.receivedAt = s.time - Min(60 * 24 * Rng.NextRandom(s));
                    s.slots[slotId].palletId = p.id;
                    left -= u;
                }
            }
        }

        static int Total(List<ShipmentLine> lines)
        {
            int n = 0;
            foreach (var l in lines) n += l.pallets;
            return n;
        }

        static List<string> Expand(List<ShipmentLine> lines)
        {
            var o = new List<string>();
            foreach (var l in lines) for (int i = 0; i < l.pallets; i++) o.Add(l.sku);
            return o;
        }

        public static GameState CreateInitialState(NewGameOptions opts)
        {
            int seed = opts.seed ?? 20481;
            bool unit = opts.unit;
            var s = EmptyState(seed);
            // the difficulty chosen at New game: its starting cash, and kept with the career (Standard is kept as none)
            if (opts.difficulty != null && opts.difficulty != Difficulty.standard)
            {
                s.progress.difficulty = opts.difficulty;
                s.economy.cash = DIFFICULTY.Of(opts.difficulty).startCash;
            }
            // the small unit plays under the warehouse sizes, as a parcel hub (the classic building keeps its old fixtures)
            if (unit) s.building = Warehouse.NewHubBuilding(1);
            s.tutorial = new TutorialState { active = opts.tutorial, step = 0, done = false, offered = true };
            s.settings.autopilot = !opts.tutorial;
            // Southfield's two opening clients; their own trucks start about 16 min in
            ContractSystem.SignStarters(s, "southfield");
            var L = SyncLayoutState(s);
            s.lowStockAlerted = new List<string>(); // decided below, once the starting stock is in place
            var ctx = SimContext.Make(s, new List<SimEffect>(), TICK);
            // the opening scene's trucks: vans at the small unit
            var kind = unit ? TruckKind.van : TruckKind.box;
            var spec = TRUCK_SPECS[kind];

            // Demo inventory from the brief (the unit's is smaller, to fit its racks).
            SeedStock(s, L, unit
                ? (IEnumerable<KeyValuePair<string, int>>)Sites.SiteDef("southfield").stock
                : new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>("BX-M", 334), new KeyValuePair<string, int>("WTR-24", 364), new KeyValuePair<string, int>("GLV-N", 405), new KeyValuePair<string, int>("PLC-40", 208) });

            // Rolling on-time record: 54 of the last 56 shipments on time (96.4%); the unit's is younger, 22 of 23.
            int recordN = unit ? 23 : 56;
            var recordLate = unit ? new[] { 9 } : new[] { 17, 41 };
            s.metrics.onTimeWindow = new List<bool>();
            for (int k = 0; k < recordN; k++) s.metrics.onTimeWindow.Add(Array.IndexOf(recordLate, k) < 0);
            s.metrics.onTimeAtDayStart = (double)(recordN - recordLate.Length) / recordN;
            s.metrics.turnaroundSamples = new List<double> { 34, 41, 29, 38, 45, 36 };
            s.metrics.waitSamples = new List<double> { 6, 12, 4, 9, 15, 7 };

            // --- Forklifts ----------------------------------------------------------------------------------------------
            var park0 = L.parkSpots[0];
            var fl1 = Factories.CreateForklift(s, 1, park0.x, park0.z, HEADINGS.north);
            fl1.parked = Math.Abs(INTERIOR.crossZ - park0.z);
            fl1.parkedAt = "P:" + Js.S(park0.x);
            fl1.battery = 82;
            fl1.efficiency = 0.68;
            fl1.homeZone = ForkliftHomeZone(ForkliftDocks(L).Count, 1);
            var fl2 = Factories.CreateForklift(s, 2, DOCK_XS[0], -20.2, HEADINGS.south);
            fl2.battery = 61;
            fl2.efficiency = 0.72;
            fl2.homeZone = ForkliftHomeZone(ForkliftDocks(L).Count, 2);
            fl2.movesToday = 14;
            fl1.movesToday = 9;

            // --- TRK-2206: outbound, loading at Dock 1 (5 of 6 pallets on board; the unit's van 3 of 4) -----------------
            var lines2206 = unit
                ? new List<ShipmentLine> { new ShipmentLine("WTR-24", 3), new ShipmentLine("PLC-40", 1) }
                : new List<ShipmentLine> { new ShipmentLine("WTR-24", 4), new ShipmentLine("PLC-40", 2) };
            int n2206 = Total(lines2206);
            var sh2206 = Factories.CreateShipment(s, new ShipmentInit
            {
                id = "SHP-78442",
                type = ShipmentType.outbound,
                carrierId = "northline",
                customer = "Riverside Hub",
                origin = s.siteName,
                destination = "Riverside Hub",
                lines = lines2206,
                eta = -Min(14),
                deadline = Min(55) + Min(40),
                priority = Priority.standard,
                revenue = n2206 * 72,
                penalty = JsMath.Round(n2206 * 72 * 0.45),
                transitTime = Min(40),
            });
            sh2206.steps.confirmed = -Min(62);
            sh2206.steps.picked = -Min(18);
            sh2206.status = ShipmentStatus.loading;
            sh2206.released = true;
            sh2206.plannedDock = "D1";
            sh2206.dockId = "D1";
            sh2206.picked = n2206;
            var t2206 = Factories.CreateTruck(s, new TruckInit
            {
                id = "TRK-2206",
                carrierId = "northline",
                driver = "Luis Ortega",
                plate = "NLH-4471",
                kind = kind,
                direction = TruckDirection.outbound,
                shipmentId = sh2206.id,
                origin = s.siteName,
                destination = "Riverside Hub",
                eta = -Min(14),
                spawnAt = -1,
                deadline = sh2206.deadline,
                fromSide = -1,
                exitSide = 1,
                pts = DockedChain(spec, DOCK_XS[0]),
            });
            sh2206.truckId = t2206.id;
            t2206.spawned = true;
            t2206.checkedIn = true;
            t2206.assignedDock = "D1";
            t2206.gateInAt = -Min(16);
            t2206.dockedAt = -Min(11);
            t2206.doors = 1;
            t2206.goal = new TruckGoalDock { dockId = "D1" };
            TruckSystem.SetTruckStatus(t2206, TruckStatus.loading, 0);
            t2206.note = "Loading";
            // everything aboard but the last PLC-40, which FL-02 is bringing from the staging lane
            var loadSkus = Expand(lines2206);
            loadSkus.RemoveAt(loadSkus.Count - 1);
            foreach (var sku in loadSkus)
            {
                var p = Factories.CreatePallet(s, sku, new PalletOnTruck(t2206.id));
                p.shipmentId = sh2206.id;
                t2206.cargo.Add(p.id);
                sh2206.palletIds.Add(p.id);
            }
            sh2206.loaded = loadSkus.Count;
            var staged = Factories.CreatePallet(s, "PLC-40", new PalletInSlot("S-D1-3"));
            staged.shipmentId = sh2206.id;
            s.slots["S-D1-3"].palletId = staged.id;
            sh2206.palletIds.Add(staged.id);
            s.docks["D1"].status = DockStatus.occupied;
            s.docks["D1"].truckId = t2206.id;
            s.docks["D1"].door = 1;
            s.docks["D1"].trucksToday = 1;
            // FL-02 is mid-way through loading the last pallet
            var loadTask = Factories.CreateTask(s, TaskType.load, new EndpointSlot("S-D1-3"), new EndpointTruck(t2206.id), new TaskOpts
            {
                palletId = staged.id,
                truckId = t2206.id,
                shipmentId = sh2206.id,
                dockId = "D1",
                priority = 62,
            });
            // FL-02 is already inside Dock 1's lane, so it holds that lane's lock.
            s.locks["dock:D1"] = fl2.id;
            fl2.locks = new List<string> { "dock:D1" };
            TaskSystem.StartTask(ctx, fl2, loadTask);

            // --- TRK-2481: inbound, 8 pallets (the unit's van: the post, 3 cages of parcels and 2 of mail), at the gate --
            var lines2481 = unit
                ? new List<ShipmentLine> { new ShipmentLine("PCL-M", 3), new ShipmentLine("MAIL-B", 2) }
                : new List<ShipmentLine> { new ShipmentLine("BX-M", 5), new ShipmentLine("HLM-Y", 3) };
            int n2481 = Total(lines2481);
            string from2481 = unit ? "Larkspur Post" : "Kingsport Packaging";
            var sh2481 = Factories.CreateShipment(s, new ShipmentInit
            {
                id = "SHP-78466",
                type = ShipmentType.inbound,
                carrierId = "atlas",
                customer = from2481,
                origin = from2481,
                destination = s.siteName,
                lines = lines2481,
                eta = 9,
                deadline = 9 + Min(80),
                priority = Priority.standard,
                revenue = n2481 * 48,
                penalty = JsMath.Round(n2481 * 48 * 0.35),
                transitTime = 0,
            });
            sh2481.steps.confirmed = -Min(95);
            sh2481.steps.recorded = -Min(95);
            sh2481.steps.picked = -Min(70);
            sh2481.steps.loaded = -Min(52);
            sh2481.steps.transit = -Min(48);
            sh2481.status = ShipmentStatus.arriving;
            double startX = -58;
            double roadZ = 60.75;
            var chain = new List<Vec2> { new Vec2(startX, roadZ) };
            double cx = startX;
            foreach (var l in spec.links)
            {
                cx -= l;
                chain.Add(new Vec2(cx, roadZ));
            }
            var t2481 = Factories.CreateTruck(s, new TruckInit
            {
                id = Tutorial.TUTORIAL_TRUCK,
                carrierId = "atlas",
                driver = "Maya Okafor",
                plate = "ATF-2481",
                kind = kind,
                direction = TruckDirection.inbound,
                shipmentId = sh2481.id,
                origin = from2481,
                destination = s.siteName,
                eta = 9,
                spawnAt = 0,
                deadline = sh2481.deadline,
                fromSide = -1,
                exitSide = -1,
                pts = chain,
            });
            t2481.capacity = spec.capacity[1];
            t2481.spawned = true;
            t2481.speed = 9;
            t2481.tutorial = opts.tutorial;
            t2481.motion = TruckSystem.MakeMotion(RoadToGate(spec, -1, chain[0]), false, OnArrive.gateStop);
            TruckSystem.SetTruckStatus(t2481, TruckStatus.approaching, 0);
            t2481.note = "On the road to the gate";
            sh2481.truckId = t2481.id;
            foreach (var line in sh2481.lines)
            {
                for (int k = 0; k < line.pallets; k++)
                {
                    var p = Factories.CreatePallet(s, line.sku, new PalletOnTruck(t2481.id));
                    p.shipmentId = sh2481.id;
                    t2481.cargo.Add(p.id);
                    sh2481.palletIds.Add(p.id);
                }
            }

            // --- TRK-2489: outbound, waiting in staging; its order is staged at Dock 3 (the unit's at Dock 1) -----------
            string stageDock = unit ? "D1" : "D3";
            var lines2489 = unit
                ? new List<ShipmentLine> { new ShipmentLine("GLV-N", 2), new ShipmentLine("BX-M", 2) }
                : new List<ShipmentLine> { new ShipmentLine("GLV-N", 3), new ShipmentLine("BX-M", 2) };
            int n2489 = Total(lines2489);
            var sh2489 = Factories.CreateShipment(s, new ShipmentInit
            {
                id = "SHP-78450",
                type = ShipmentType.outbound,
                carrierId = "wareflow",
                customer = "Oakridge Market",
                origin = s.siteName,
                destination = "Oakridge",
                lines = lines2489,
                eta = -Min(6),
                deadline = Min(48) + Min(55),
                priority = Priority.express,
                revenue = JsMath.Round(n2489 * 72 * 1.35),
                penalty = JsMath.Round(n2489 * 72 * 1.35 * 0.45),
                transitTime = Min(55),
            });
            sh2489.steps.confirmed = -Min(44);
            sh2489.steps.picked = -Min(9);
            sh2489.status = ShipmentStatus.picked;
            sh2489.released = true;
            sh2489.plannedDock = stageDock;
            sh2489.picked = n2489;
            int stall = 1;
            var t2489 = Factories.CreateTruck(s, new TruckInit
            {
                id = "TRK-2489",
                carrierId = "wareflow",
                driver = "Kenji Mori",
                plate = "WFL-2489",
                kind = kind,
                direction = TruckDirection.outbound,
                shipmentId = sh2489.id,
                origin = s.siteName,
                destination = "Oakridge",
                eta = -Min(6),
                spawnAt = -1,
                deadline = sh2489.deadline,
                fromSide = 1,
                exitSide = 1,
                pts = StallChain(spec, stall),
            });
            sh2489.truckId = t2489.id;
            t2489.spawned = true;
            t2489.checkedIn = true;
            t2489.stall = stall;
            s.stalls[stall] = t2489.id;
            t2489.gateInAt = -Min(7);
            t2489.waitStartAt = -Min(6);
            t2489.goal = new TruckGoalStall { stall = stall };
            TruckSystem.SetTruckStatus(t2489, TruckStatus.queued, -Min(6));
            t2489.note = TruckSystem.WaitingForDockNote(s);
            // at Dock 1 the order keeps clear of TRK-2206's last pallet (S-D1-3)
            var stageIds = unit ? new[] { "S-D1-0", "S-D1-1", "S-D1-2", "S-D1-4" } : new[] { "S-D3-0", "S-D3-1", "S-D3-2", "S-D3-3", "S-D3-4" };
            var stageSkus = Expand(lines2489);
            for (int k = 0; k < stageIds.Length; k++)
            {
                string sid = stageIds[k];
                var p = Factories.CreatePallet(s, stageSkus[k], new PalletInSlot(sid));
                p.shipmentId = sh2489.id;
                s.slots[sid].palletId = p.id;
                sh2489.palletIds.Add(p.id);
            }

            // --- Two earlier outbound loads still on the road (revenue lands soon) ---------------------------------------
            var inTransit = new[]
            {
                (id: "SHP-78431", customer: "Sunvale Grocers", place: "Sunvale", pallets: unit ? 4 : 6, sku: "WTR-24", deliverIn: 9.0, carrier: "wareflow"),
                (id: "SHP-78437", customer: "Clearwater Clinic", place: "Clearwater", pallets: unit ? 3 : 4, sku: "GLV-N", deliverIn: 26.0, carrier: "meridian"),
            };
            foreach (var o in inTransit)
            {
                var sh = Factories.CreateShipment(s, new ShipmentInit
                {
                    id = o.id,
                    type = ShipmentType.outbound,
                    carrierId = o.carrier,
                    customer = o.customer,
                    origin = s.siteName,
                    destination = o.place,
                    lines = new List<ShipmentLine> { new ShipmentLine(o.sku, o.pallets) },
                    eta = -Min(80),
                    deadline = Min(o.deliverIn + 15),
                    priority = Priority.standard,
                    revenue = o.pallets * 72,
                    penalty = JsMath.Round(o.pallets * 72 * 0.45),
                    transitTime = Min(45),
                });
                sh.status = ShipmentStatus.inTransit;
                sh.released = true;
                sh.picked = o.pallets;
                sh.loaded = o.pallets;
                sh.steps = new ShipmentSteps { confirmed = -Min(150), picked = -Min(95), loaded = -Min(52), transit = -Min(45 - o.deliverIn), delivered = null };
                sh.deliverAt = Min(o.deliverIn);
                sh.dockId = "D2";
            }

            s.metrics.stockAtDayStart = RackUnits(s, L);
            // SKUs that start below their reorder point are listed once in the bell (no pop-up at t=0); the live alert
            // fires again only after they recover.
            var inv0 = Helpers.ComputeInventory(s, L);
            foreach (var sku in s.activeSkus)
            {
                var pr = Products.Product(sku);
                if ((inv0[sku]?.quantity ?? 0) < pr.reorderThreshold)
                {
                    s.lowStockAlerted.Add(sku);
                    s.notifications.Insert(0, new GameNotification
                    {
                        id = $"N-0-{sku}",
                        t = 0,
                        severity = NotificationSeverity.warning,
                        title = $"Low stock: {pr.name}",
                        body = $"{Js.S(inv0[sku]?.quantity ?? 0)} units in storage (reorder point {Js.S(pr.reorderThreshold)}). Reorder from the Inventory list.",
                        entity = null,
                        read = false,
                    });
                }
            }
            s.notifications.Insert(0, new GameNotification
            {
                id = "N-0",
                t = 0,
                severity = NotificationSeverity.info,
                title = "Shift started",
                body = unit
                    ? $"{s.siteName}: a small parcel hub with 2 van doors for the orders, an inbound conveyor door, 2 forklifts and {Format.FmtInt(s.metrics.stockAtDayStart)} units in stock. Grow it to take lorries, then artics."
                    : $"{s.siteName}: 3 docks, 2 forklifts, {Format.FmtInt(s.metrics.stockAtDayStart)} units in stock.",
                entity = null,
                read = false,
            });
            // the opening shipments belong to the starter clients
            ContractSystem.AdoptShipments(s);
            // a dock checker for every door, and a sorter on every shift; deliveries ride the conveyor from the inbound door
            if (unit)
            {
                s.staffing = StaffSystem.EmptyStaffing(L.docks.Count);
                WithSorters(s);
                ConveyorSystem.OpenWithConveyors(s, 1);
            }
            // the day shift's crew at their posts: FL-01 and FL-02 keep their operators
            StaffSystem.CrewAtPosts(s, L, true);
            // the real books open last, on the site as built: its opening clients priced the real way, the month paid ahead
            if (opts.business)
            {
                BusinessSystem.Begin(s.progress, seed, s.day);
                BusinessSystem.OpenSite(ctx, true);
            }
            return s;
        }

        static double RackUnits(GameState s, SiteLayout L)
        {
            double a = 0;
            foreach (var p in s.pallets.ValuesInPlace)
                if (p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack) a += p.recordedUnits;
            return a;
        }

        /// <summary>
        /// The small unit as a career started between 1.7 and the parcel hub has it: the classic building with its sorting
        /// area, a conveyor at Dock 2 and Dock 1 loading orders (for the tests of that building and the peaks suite's A/B).
        /// </summary>
        public static GameState ToClassicUnit(GameState s)
        {
            s.building = new BuildingState { size = 1, expansions = 0, sorting = true };
            foreach (var id in s.docks.Keys) if (id.StartsWith("N", StringComparison.Ordinal)) s.docks.Remove(id);
            foreach (var d in s.docks.ValuesInPlace)
            {
                d.side = null;
                d.conveyor = null;
                d.beltAt = null;
                d.mode = DockMode.outbound;
            }
            var d2 = s.docks["D2"];
            d2.conveyor = DockConveyor.fitted;
            d2.mode = DockMode.inbound;
            d2.beltAt = s.time;
            foreach (var m in s.staff.ValuesInPlace) if (m.post is PostDock pd && s.docks[pd.id] == null) m.post = null;
            return s;
        }

        /// <summary>
        /// A newly opened site (Riverside, Eastport, Regional): its fixtures, fleet and stock from the site catalogue, the
        /// first contracts already booked so the yard comes alive within minutes, and the opening cost on its ledger.
        /// </summary>
        public static GameState CreateSiteState(string siteId, SiteOpening o)
        {
            var site = Sites.SiteDef(siteId);
            var s = EmptyState(o.seed, siteId);
            // a site opened now opens at its size as a parcel hub, with its sort hall and its inbound conveyor doors
            s.building = Warehouse.NewHubBuilding(site.size);
            s.time = o.time;
            s.tick = o.tick;
            s.day = o.day;
            s.progress = o.progress;
            s.reputation = o.reputation;
            s.economy.cash = o.cash;
            s.settings.autopilot = true;
            if (o.settings != null)
            {
                s.settings.autopilot = o.settings.autopilot;
                s.settings.taskPolicy = o.settings.taskPolicy;
                s.settings.chargeThreshold = o.settings.chargeThreshold;
                s.settings.forkliftsPerDoor = o.settings.forkliftsPerDoor;
            }
            s.scheduler.nextEventAt = o.time + EVENTS.firstAfter;
            s.contracts = ContractSystem.EmptyContracts(o.time);
            var starters = ContractSystem.SignStarters(s, siteId);
            s.lastCapacityAlert = o.time - 1000;
            s.lastQueueAlert = o.time - 1000;
            s.metrics.lastSampleAt = o.time;
            var L = SyncLayoutState(s);
            // (the hub's inbound doors come with their conveyors, so the first order is planned at a door the forklifts load at)
            ConveyorSystem.OpenWithConveyors(s, L.docks.Count >= 4 ? 2 : 1);
            s.lowStockAlerted = new List<string>();
            var ctx = SimContext.Make(s, new List<SimEffect>(), TICK);

            SeedStock(s, L, site.stock);

            // forklifts parked along the cross aisle, charged and ready
            for (int i = 0; i < site.forklifts; i++)
            {
                var spot = L.parkSpots[i % L.parkSpots.Count];
                var f = Factories.CreateForklift(s, i + 1, spot.x, spot.z, HEADINGS.north);
                f.parked = Math.Abs(INTERIOR.crossZ - spot.z);
                f.parkedAt = "P:" + Js.S(spot.x);
                f.battery = 78 + JsMath.Round(Rng.NextRandom(s) * 20);
                f.homeZone = ForkliftHomeZone(ForkliftDocks(L).Count, i + 1);
                f.idleSince = o.time;
            }

            // the opening clients' first trucks: a delivery due shortly and an order to pick
            var first = starters.At(0);
            if (first != null)
            {
                ScheduleSystem.ScheduleInbound(ctx, new InboundOpts { booking = ScheduleSystem.ContractBooking(first), etaMinutes = 4 });
                ScheduleSystem.ScheduleOutbound(ctx, new OutboundOpts { booking = ScheduleSystem.ContractBooking(starters.At(1) ?? first), etaMinutes = 10 });
            }

            if (site.openCost > 0) Helpers.Spend(ctx, site.openCost, $"Opened {site.@short}", LedgerKind.purchase);
            s.metrics.stockAtDayStart = RackUnits(s, L);
            var inv0 = Helpers.ComputeInventory(s, L);
            foreach (var sku in s.activeSkus) if ((inv0[sku]?.quantity ?? 0) < Products.Product(sku).reorderThreshold) s.lowStockAlerted.Add(sku);
            s.notifications.Insert(0, new GameNotification
            {
                id = "N-0",
                t = o.time,
                severity = NotificationSeverity.success,
                title = $"{site.name} is open",
                body = $"{L.docks.Count} docks, {site.forklifts} forklifts, {Format.FmtInt(s.metrics.stockAtDayStart)} units in stock. The yard autopilot is on.",
                entity = null,
                read = false,
            });
            // a dock checker for every door and a sorter on every shift; the crew of the shift on the clock is already at work
            s.staffing = StaffSystem.EmptyStaffing(L.docks.Count);
            WithSorters(s);
            StaffSystem.CrewAtPosts(s, L);
            // a career that keeps the real books opens the site's: its opening clients priced the real way, the month paid ahead
            if (Business.On(s)) BusinessSystem.OpenSite(ctx, true);
            return s;
        }

        /// <summary>A sorter on every shift, for a site that opens with its sorting area; more at a parcel hub.</summary>
        static void WithSorters(GameState s)
        {
            int n = HubSorters(s);
            foreach (var shift in s.staffing.roster.counts.Values) shift[FloorRole.sorter] = Math.Max(n, shift.TryGetValue(FloorRole.sorter, out var v) ? v : 0);
        }

        /// <summary>
        /// Sorters a shift a site opens with: one; at a hub two more than its size, with room under the most a shift can
        /// have for the player to add one.
        /// </summary>
        public static int HubSorters(GameState s) => s.building?.hub == true ? HubSorters(true, s.building.size) : 1;

        /// <summary>The sorters a building of this kind and size keeps on every shift (a hub's grow with it, up to one short of the most).</summary>
        public static int HubSorters(bool hub, int size) => hub ? Math.Min(STAFF.maxSorters - 1, 2 + size) : 1;
    }
}
