using System;
using System.Collections.Generic;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.Systems
{
    public enum QueueDirection { inbound, outbound }

    public enum QueueRisk { low, medium, high }

    public enum QueueCause { none, doors, bunching }

    /// <summary>The doors a site has, by what they take.</summary>
    public struct DoorSet
    {
        /// <summary>Doors kept to deliveries (a conveyor door is one), kept to orders, and open to both.</summary>
        public double inOnly;
        public double outOnly;
        public double both;
    }

    /// <summary>One direction's trucks at the rush.</summary>
    public struct DoorStream
    {
        public double trucksPerHour;
        /// <summary>Mean game minutes a truck holds its door (manoeuvres and the pallets).</summary>
        public double minutesPerTruck;
    }

    public sealed class DoorQueueParams
    {
        /// <summary>(arrival irregularity² + door-time irregularity²) / 2: 1 for random arrivals and door times as varied as random.</summary>
        public double variability;
        /// <summary>A truck's time at its door against the workload estimate's, by direction.</summary>
        public double inScale;
        public double outScale;
        /// <summary>Game minutes every truck waits after checking in before the yard sends it to a free door.</summary>
        public double assignMinutes;
        /// <summary>Game minutes the rush lasts: a queue cannot build for longer.</summary>
        public double horizon;
        /// <summary>Utilisation from which the steady-state wait gives way to the build-up over the rush.</summary>
        public double steadyUpTo;
        /// <summary>Mean wait (game minutes a truck) from which the risk is medium, and high.</summary>
        public double medium;
        public double high;

        public DoorQueueParams Copy() => (DoorQueueParams)MemberwiseClone();
    }

    public sealed class DirectionQueue
    {
        public QueueDirection direction;
        /// <summary>Doors this direction can use (its own and the shared ones).</summary>
        public double doors;
        public double trucksPerHour;
        public double minutesPerTruck;
        /// <summary>Share of those doors' time its trucks (and the other direction's overflow) need.</summary>
        public double utilisation;
        /// <summary>Chance a truck finds every door it may use taken.</summary>
        public double waitChance;
        /// <summary>Mean game minutes a truck waits for a door at the rush (an estimate).</summary>
        public double waitMinutes;
        public QueueRisk risk;
        /// <summary>What drives it: too few doors for the trucks, or bunching at a door or two well below full use.</summary>
        public QueueCause cause;
        /// <summary>It shares its doors with the other direction (one pool).</summary>
        public bool shared;
    }

    /// <summary>What a contract's terms bring to the doors (the forecast's own reading of them).</summary>
    public sealed class DoorTerms
    {
        public double inPerDay;
        public double outPerDay;
        public int[] pallets;
    }

    /// <summary>The doors as the forecast counts them: a conveyor door takes deliveries only.</summary>
    public struct DoorCounts
    {
        public double conveyor;
        public double inOnly;
        public double outOnly;
        public double both;
    }

    /// <summary>
    /// Door queues at the rush (the original `systems/dockQueue.ts`): how long a truck is likely to wait for a door, by
    /// direction, from the contracts' terms and the doors each direction may use. Modelled as a queue with a few servers
    /// (the doors): the Erlang C chance that a truck finds every door it may use taken, times the mean wait of those that
    /// do, scaled by how irregular arrivals and door times are (Allen–Cunneen, M/G/c), and capped by what the rush can
    /// build up. Pure: numbers in, numbers out; no state, no random draw.
    /// </summary>
    public static class DockQueue
    {
        /// <summary>The calibrated figures (scripts/door-queue.ts; docs/workload-forecast-calibration.md §7).</summary>
        public static readonly DoorQueueParams DOOR_QUEUE = new DoorQueueParams
        {
            variability = 0.3,
            inScale = 0.8,
            outScale = 0.9,
            assignMinutes = 1.75,
            horizon = 150,
            steadyUpTo = 0.9,
            medium = 3,
            high = 10,
        };

        /// <summary>Pallets a delivery brings in steady state: no more than its orders take.</summary>
        static double SteadyIn(DoorTerms t) => Math.Min(InboundPallets(t.pallets), (t.outPerDay * OutboundPallets(t.pallets)) / Math.Max(0.1, t.inPerDay));

        /// <summary>Each direction's trucks an hour at the rush and their mean time at a door, from the terms.</summary>
        public static (DoorSet doors, DoorStream inbound, DoorStream outbound) DoorStreams(IEnumerable<DoorTerms> terms, DoorCounts d, DoorQueueParams p = null)
        {
            p ??= DOOR_QUEUE;
            // the 1.12 estimate's rule for the share of deliveries a conveyor takes (conveyor doors against doors open to both)
            double conveyed = d.conveyor != 0 ? d.conveyor / (d.conveyor + d.both) : 0;
            double inPer = conveyed * WORKLOAD.conveyorPerPallet + (1 - conveyed) * WORKLOAD.dockPerPallet;
            double inTrucks = 0, outTrucks = 0, inMinutes = 0, outMinutes = 0;
            foreach (var t in terms)
            {
                inTrucks += t.inPerDay;
                outTrucks += t.outPerDay;
                inMinutes += t.inPerDay * (WORKLOAD.dockBase + SteadyIn(t) * inPer);
                outMinutes += t.outPerDay * (WORKLOAD.dockBase + OutboundPallets(t.pallets) * WORKLOAD.dockPerPallet);
            }
            double PerHour(double perDay) => (perDay * PEAK_LOAD) / 24;
            return (
                new DoorSet { inOnly = d.conveyor + d.inOnly, outOnly = d.outOnly, both = d.both },
                new DoorStream { trucksPerHour = PerHour(inTrucks), minutesPerTruck = inTrucks != 0 ? (inMinutes / inTrucks) * p.inScale : 0 },
                new DoorStream { trucksPerHour = PerHour(outTrucks), minutesPerTruck = outTrucks != 0 ? (outMinutes / outTrucks) * p.outScale : 0 });
        }

        /// <summary>Erlang C: the chance an arrival waits, with `c` servers and `a` Erlangs offered (1 when a >= c).</summary>
        public static double ErlangC(double c, double a)
        {
            if (c <= 0) return 1;
            if (a <= 0) return 0;
            if (a >= c) return 1;
            // Erlang B by the stable recursion, then C from B
            double b = 1;
            for (int k = 1; k <= c; k++) b = (a * b) / (k + a * b);
            double rho = a / c;
            return b / (1 - rho + rho * b);
        }

        /// <summary>
        /// Mean wait (game minutes) at `c` doors for trucks arriving `lambda` an hour that hold a door `s` minutes: M/G/c by
        /// Allen–Cunneen below `steadyUpTo`, and from there the queue the rush builds, joined so that more load never waits less.
        /// </summary>
        public static (double wait, double chance, double rho) QueueWait(double c, double lambda, double s, DoorQueueParams p)
        {
            if (lambda <= 0 || s <= 0) return (0, 0, 0);
            if (c <= 0) return (p.horizon, 1, double.PositiveInfinity);
            double a = (lambda * s) / 60;
            double rho = a / c;
            (double wait, double chance) Steady(double r)
            {
                double ar = r * c;
                double pc = ErlangC(c, ar);
                return (((pc * s) / (c - ar)) * p.variability, pc);
            }
            if (rho <= p.steadyUpTo)
            {
                var w = Steady(rho);
                return (Math.Min(w.wait, p.horizon), w.chance, rho);
            }
            var edge = Steady(p.steadyUpTo);
            // the pile-up: from the edge on, each Erlang past it adds its share of the rush to the mean wait
            double over = ((rho - p.steadyUpTo) / rho) * (p.horizon / 2);
            return (Math.Min(edge.wait + over, p.horizon), Math.Max(edge.chance, Math.Min(1, rho)), rho);
        }

        static QueueRisk RiskOf(double wait, DoorQueueParams p) => wait >= p.high ? QueueRisk.high : wait >= p.medium ? QueueRisk.medium : QueueRisk.low;

        /// <summary>The door queue of each direction at the rush.</summary>
        public static List<DirectionQueue> DoorQueues(DoorSet doors, DoorStream inbound, DoorStream outbound, DoorQueueParams p)
        {
            double aIn = (inbound.trucksPerHour * inbound.minutesPerTruck) / 60;
            double aOut = (outbound.trucksPerHour * outbound.minutesPerTruck) / 60;
            bool pooled = doors.both > 0 && doors.inOnly == 0 && doors.outOnly == 0;
            var o = new List<DirectionQueue>();
            void One(QueueDirection dir, DoorStream st, double own, double otherA, double otherOwn, DoorStream otherSt)
            {
                if (st.trucksPerHour <= 0) return;
                double c, lambda, s;
                if (pooled)
                {
                    // one pool: every truck at any door, the door time their mix's
                    c = doors.both;
                    lambda = st.trucksPerHour + otherSt.trucksPerHour;
                    s = (st.trucksPerHour * st.minutesPerTruck + otherSt.trucksPerHour * otherSt.minutesPerTruck) / Math.Max(1e-9, lambda);
                }
                else
                {
                    c = own + doors.both;
                    // the other direction's trucks beyond its own doors spill onto the shared ones (as Erlangs of this door time)
                    double spill = doors.both > 0 ? Math.Max(0, otherA - otherOwn * 0.8) : 0;
                    lambda = st.trucksPerHour + (spill * 60) / Math.Max(1e-9, st.minutesPerTruck);
                    s = st.minutesPerTruck;
                }
                var q = QueueWait(c, lambda, s, p);
                double wait = q.wait + p.assignMinutes;
                var risk = RiskOf(wait, p);
                o.Add(new DirectionQueue
                {
                    direction = dir,
                    doors = c,
                    trucksPerHour = st.trucksPerHour,
                    minutesPerTruck = st.minutesPerTruck,
                    utilisation = Js.Finite(q.rho) ? q.rho : 9.99,
                    waitChance = q.chance,
                    waitMinutes = wait,
                    risk = risk,
                    cause = risk == QueueRisk.low ? QueueCause.none : q.rho >= 0.85 ? QueueCause.doors : QueueCause.bunching,
                    shared = pooled,
                });
            }
            One(QueueDirection.inbound, inbound, doors.inOnly, aOut, doors.outOnly, outbound);
            One(QueueDirection.outbound, outbound, doors.outOnly, aIn, doors.inOnly, inbound);
            return o;
        }
    }
}
