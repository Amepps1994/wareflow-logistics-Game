using System.Collections.Generic;

namespace WareFlow.Sim.Tools
{
    public enum WatchKind { stuck, quiet }

    public sealed class WatchResult
    {
        public WatchKind kind;
        public double since;
        /// <summary>Stuck: the trucks that waited through the spell. Quiet: the trucks that came since.</summary>
        public List<Truck> trucks;
    }

    /// <summary>
    /// The career check's stuck detector, told apart from a quiet spell (the original scripts/lib/progressWatch.ts). A
    /// yard is stuck when nothing finishes although a truck has been waiting through the whole spell (one that came on
    /// site before the last completion is still there); two hours with no such truck are a quiet spell, reported as one.
    /// Completions: an order delivered or a truck finished at a door (the day's truck counts, which go back to 0 at
    /// midnight: that drop is not a completion). Read only.
    /// </summary>
    public sealed class ProgressWatch
    {
        static readonly HashSet<TruckStatus> GONE = new HashSet<TruckStatus> { TruckStatus.leaving, TruckStatus.inTransit, TruckStatus.completed };

        /// <summary>Completions since the watch began (never goes back).</summary>
        public int total;
        /// <summary>Sim time of the last completion.</summary>
        public double lastAt;
        int shipped;
        int inToday;
        int outToday;
        /// <summary>The spell already reported (one report a spell).</summary>
        double reported = -1;
        /// <summary>Sim seconds without a completion before the spell is judged.</summary>
        public readonly double after;

        public ProgressWatch(GameState s, double after)
        {
            this.after = after;
            lastAt = s.time;
            shipped = s.progress.shipmentsCompleted;
            inToday = s.metrics.inboundTrucksToday;
            outToday = s.metrics.outboundTrucksToday;
        }

        static int Step(int now, int was) => now >= was ? now - was : now;

        /// <summary>Look at the site now: a stuck yard or a quiet spell, once each spell, or null.</summary>
        public WatchResult Observe(GameState s)
        {
            int n = Step(s.progress.shipmentsCompleted, shipped) + Step(s.metrics.inboundTrucksToday, inToday) + Step(s.metrics.outboundTrucksToday, outToday);
            shipped = s.progress.shipmentsCompleted;
            inToday = s.metrics.inboundTrucksToday;
            outToday = s.metrics.outboundTrucksToday;
            if (n > 0)
            {
                total += n;
                lastAt = s.time;
                return null;
            }
            if (s.time - lastAt <= after || reported == lastAt) return null;
            reported = lastAt;
            var onSite = s.trucks.Values.Filter(t => t.spawned && !GONE.Contains(t.status));
            // on site since before the last completion, and still not on its way out: it has waited through the whole spell
            var waiting = onSite.Filter(t => t.spawnAt <= lastAt);
            return waiting.Count > 0 ? new WatchResult { kind = WatchKind.stuck, since = lastAt, trucks = waiting } : new WatchResult { kind = WatchKind.quiet, since = lastAt, trucks = onSite };
        }
    }
}
