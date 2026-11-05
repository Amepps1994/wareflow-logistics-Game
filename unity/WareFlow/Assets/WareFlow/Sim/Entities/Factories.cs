using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;

namespace WareFlow.Sim
{
    public sealed class ShipmentInit
    {
        public string id;
        public ShipmentType type;
        public string carrierId;
        public string customer;
        public string origin;
        public string destination;
        public List<ShipmentLine> lines;
        public double eta;
        public double deadline;
        public Priority priority;
        public double revenue;
        public double penalty;
        public double transitTime;
    }

    public sealed class TruckInit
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
        public double eta;
        public double spawnAt;
        public double deadline;
        public int fromSide;
        public int exitSide;
        public List<Vec2> pts;
    }

    /// <summary>The optional fields of a new task.</summary>
    public sealed class TaskOpts
    {
        public string palletId;
        public string shipmentId;
        public string truckId;
        public string dockId;
        public double? priority;
        public bool? manual;
        public string destSlot;
    }

    /// <summary>Typed constructors and id helpers for simulation entities (the original `entities/factories.ts`).</summary>
    public static class Factories
    {
        public static string NextTruckId(GameState s)
        {
            s.counters.truck += 1 + (int)Math.Floor(Rng.NextRandom(s) * 3);
            return $"TRK-{s.counters.truck}";
        }

        public static string NextShipmentId(GameState s)
        {
            s.counters.shipment += 1 + (int)Math.Floor(Rng.NextRandom(s) * 4);
            return $"SHP-{s.counters.shipment}";
        }

        public static string NextPalletId(GameState s)
        {
            s.counters.pallet += 1;
            return $"PAL-{s.counters.pallet}";
        }

        public static string NextTaskId(GameState s)
        {
            s.counters.task += 1;
            return $"T-{s.counters.task}";
        }

        public static string NextEventId(GameState s)
        {
            s.counters.@event += 1;
            return $"EV-{s.counters.@event}";
        }

        public static string NextNotificationId(GameState s)
        {
            s.counters.notification += 1;
            return $"N-{s.counters.notification}";
        }

        public static string NextLot(GameState s)
        {
            s.counters.lot += 1 + (int)Math.Floor(Rng.NextRandom(s) * 7);
            return $"L{2600 + s.counters.lot / 1000}-{Js.Pad(s.counters.lot % 1000, 3)}";
        }

        public static Pallet CreatePallet(GameState s, string sku, PalletLocation loc, double? units = null)
        {
            string id = NextPalletId(s);
            double u = units ?? Products.Product(sku).unitsPerPallet;
            var p = new Pallet
            {
                id = id,
                sku = sku,
                units = u,
                recordedUnits = u,
                lot = NextLot(s),
                receivedAt = s.time,
                loc = loc,
                shipmentId = null,
                taskId = null,
                damaged = false,
                variant = Rng.NextRandom(s),
            };
            s.pallets[id] = p;
            return p;
        }

        public static Shipment CreateShipment(GameState s, ShipmentInit init)
        {
            string id = init.id ?? NextShipmentId(s);
            int total = 0;
            foreach (var l in init.lines) total += l.pallets;
            var sh = new Shipment
            {
                id = id,
                type = init.type,
                carrierId = init.carrierId,
                customer = init.customer,
                origin = init.origin,
                destination = init.destination,
                lines = init.lines,
                totalPallets = total,
                picked = 0,
                loaded = 0,
                @short = 0,
                eta = init.eta,
                deadline = init.deadline,
                status = init.type == ShipmentType.inbound ? ShipmentStatus.inTransit : ShipmentStatus.orderConfirmed,
                priority = init.priority,
                truckId = null,
                dockId = null,
                plannedDock = null,
                revenue = init.revenue,
                penalty = init.penalty,
                createdAt = s.time,
                steps = new ShipmentSteps { confirmed = s.time, picked = null, loaded = null, transit = null, delivered = null },
                transitTime = init.transitTime,
                deliverAt = 0,
                late = false,
                revenueEarned = 0,
                penaltyCharged = 0,
                palletIds = new List<string>(),
                released = false,
                damagedShipped = 0,
                delays = new Dictionary<DelayCause, double>(),
                contractId = null,
                collection = false,
            };
            s.shipments[id] = sh;
            return sh;
        }

        public static Truck CreateTruck(GameState s, TruckInit init)
        {
            string id = init.id ?? NextTruckId(s);
            var spec = Vehicles.TRUCK_SPECS[init.kind];
            var t = new Truck
            {
                id = id,
                carrierId = init.carrierId,
                driver = init.driver,
                plate = init.plate,
                kind = init.kind,
                direction = init.direction,
                shipmentId = init.shipmentId,
                origin = init.origin,
                destination = init.destination,
                cargo = new List<string>(),
                capacity = spec.capacity[1],
                eta = init.eta,
                spawnAt = init.spawnAt,
                deadline = init.deadline,
                assignedDock = null,
                clearingDock = null,
                stall = null,
                status = TruckStatus.scheduled,
                statusSince = s.time,
                delayMinutes = 0,
                condition = 70 + Math.Floor(Rng.NextRandom(s) * 30),
                priority = false,
                hold = false,
                manual = false,
                spawned = false,
                checkedIn = false,
                fromSide = init.fromSide,
                exitSide = init.exitSide,
                goal = new TruckGoalGate(),
                pts = new List<Vec2>(init.pts),
                prevPts = new List<Vec2>(init.pts),
                motion = null,
                speed = 0,
                blockedFor = 0,
                ghostUntil = 0,
                timer = 0,
                gateInAt = Format.NOT_SET,
                dockedAt = Format.NOT_SET,
                waitStartAt = Format.NOT_SET,
                waitTotal = 0,
                lastProgressAt = s.time,
                detentionCharged = 0,
                doors = 0,
                livery = Rng.NextRandom(s),
                note = "",
                waitCause = null,
                tutorial = false,
            };
            s.trucks[id] = t;
            return t;
        }

        public static Task CreateTask(GameState s, TaskType type, TaskEndpoint from, TaskEndpoint to, TaskOpts opts = null)
        {
            opts ??= new TaskOpts();
            string id = NextTaskId(s);
            var task = new Task
            {
                id = id,
                type = type,
                status = TaskStatus.pending,
                priority = opts.priority ?? 50,
                palletId = opts.palletId,
                shipmentId = opts.shipmentId,
                truckId = opts.truckId,
                dockId = opts.dockId,
                from = from,
                to = to,
                forkliftId = null,
                createdAt = s.time,
                startedAt = -1,
                destSlot = opts.destSlot,
                manual = opts.manual ?? false,
                blockedReason = "",
            };
            s.tasks[id] = task;
            if (task.palletId != null)
            {
                var p = s.pallets[task.palletId];
                if (p != null) p.taskId = id;
            }
            return task;
        }

        public static Forklift CreateForklift(GameState s, int index, double x, double z, double heading)
        {
            string id = $"FL-{Js.Pad(index, 2)}";
            var f = new Forklift
            {
                id = id,
                @operator = Carriers.OPERATORS[(index - 1) % Carriers.OPERATORS.Length],
                model = Carriers.FORKLIFT_MODELS[(index - 1) % Carriers.FORKLIFT_MODELS.Length],
                x = x,
                z = z,
                heading = heading,
                prevX = x,
                prevZ = z,
                prevHeading = heading,
                fork = 0.18,
                prevFork = 0.18,
                status = ForkliftStatus.idle,
                taskId = null,
                battery = 100,
                capacity = 1,
                carried = null,
                efficiency = 0.6,
                homeZone = "Dock area",
                steps = new List<ForkliftStep>(),
                stepIndex = 0,
                stepProgress = 0,
                locks = new List<string>(),
                waitingFor = null,
                blockedFor = 0,
                ghostUntil = 0,
                speed = 0,
                brokenUntil = 0,
                chargerId = null,
                chargeTarget = 0,
                movesToday = 0,
                busyTime = 0,
                totalTime = 0,
                distanceToday = 0,
                manual = false,
                parkedAt = null,
                chargeAfterJob = false,
                holdX = null,
                parked = 0,
                driverId = null,
                idleSince = 0,
            };
            s.forklifts[id] = f;
            return f;
        }

        public static string RandomPlate(GameState s)
        {
            const string L = "ABCDEFGHJKLMNPRSTUVWXYZ";
            char C() => L[(int)Math.Floor(Rng.NextRandom(s) * L.Length)];
            char a = C(), b = C(), c = C();
            return $"{a}{b}{c}-{1000 + (int)Math.Floor(Rng.NextRandom(s) * 9000)}";
        }
    }
}
