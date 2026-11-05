using System;
using System.Collections.Generic;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.UiModel
{
    public class HeatFigures
    {
        /// <summary>Game minutes the window covers (less after a fresh start or load of an older save).</summary>
        public double minutes;
        /// <summary>The heat band (the original's `HeatBand`): 0 quiet, 1 light, 2 busy, 3 congested, 4 jammed.</summary>
        public int band;
        /// <summary>Share of the time a forklift was in it (locked lanes) or on it (cross aisle stretches).</summary>
        public double heldPct;
        /// <summary>Forklift-minutes spent queueing for it, and job-minutes held back by it.</summary>
        public double queuedMin;
        public double jobsMin;
        /// <summary>Forklifts that went in.</summary>
        public double went;
    }

    public sealed class ZoneHeat : HeatFigures
    {
        public string id;
        public string label;
        public TrafficZoneKind kind;
        public Tone tone;
        /// <summary>The two hours before, to compare.</summary>
        public HeatFigures before;
        /// <summary>What it went through, in a sentence.</summary>
        public string why;
        public double x0;
        public double x1;
        public double z0;
        public double z1;
    }

    public sealed class TrafficView
    {
        public List<ZoneHeat> zones = new List<ZoneHeat>();
        /// <summary>The hottest zone with any waiting, if any.</summary>
        public ZoneHeat hottest;
        /// <summary>Game minutes measured in the window.</summary>
        public double minutes;
    }

    /// <summary>
    /// The traffic heat map's figures (the original `ui-model/traffic.ts`, over systems/trafficMeter): for each lane and
    /// stretch of the cross aisle, over the last two game hours and the two before, how much of the time a forklift was
    /// in it, how long forklifts queued for it, how long jobs waited because of it, and how many forklifts went in; and a
    /// band from quiet to jammed.
    ///
    /// The band goes by the waiting (forklifts queueing plus jobs held back, on average over the window), not by the share
    /// of time a lane is in use: a lane busy all the time with nobody waiting is busy, not jammed. A zone needs a few
    /// minutes of waiting in the window before it can show more than light, so one forklift waiting once does not glow
    /// red. Pure.
    /// </summary>
    public static class TrafficViews
    {
        public static readonly Dictionary<int, string> HEAT_LABEL = new Dictionary<int, string>
        {
            [0] = "Quiet", [1] = "Light", [2] = "Busy", [3] = "Congested", [4] = "Jammed",
        };

        public static readonly Dictionary<int, Tone> HEAT_TONE = new Dictionary<int, Tone>
        {
            [0] = Tone.neutral, [1] = Tone.good, [2] = Tone.info, [3] = Tone.warn, [4] = Tone.bad,
        };

        /// <summary>Band colours on the floor and in the legend: a sequential warm ramp that stays apart for the common colour-vision deficiencies (and congested and jammed are striped).</summary>
        public static readonly Dictionary<int, string> HEAT_COLOR = new Dictionary<int, string>
        {
            [0] = "#ffffff", [1] = "#f6d365", [2] = "#f4a03c", [3] = "#e2603a", [4] = "#b3245d",
        };

        /// <summary>Average waiting (forklifts queueing + jobs held back) from which each band starts.</summary>
        static readonly double[] BAND_FROM = { 0, 0.05, 0.15, 0.4, 0.8 };
        /// <summary>Game minutes of waiting in the window a zone needs before it can show busy or worse.</summary>
        const double MIN_WAIT = 3;
        /// <summary>Share of the time held from which a lane with little waiting still reads busy.</summary>
        const double BUSY_HELD = 0.85;

        /// <summary>Buckets in the window the heat map shows (two game hours) and the one before it, compared.</summary>
        public const int HEAT_SPAN = 12;

        /// <summary>Buckets the record keeps (the most a window can look back).</summary>
        public const int HEAT_KEEP = TrafficMeter.keep;

        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static HeatFigures Figures(TrafficSumInfo sum)
        {
            double secs = Math.Max(1, sum.secs);
            double waiting = (sum.queued + sum.jobs) / secs;
            int band = 0;
            for (int k = BAND_FROM.Length - 1; k >= 0; k--)
            {
                if (waiting >= BAND_FROM[k] && waiting > 0)
                {
                    band = k;
                    break;
                }
            }
            double waitMin = (sum.queued + sum.jobs) / MIN;
            if (band >= 2 && waitMin < MIN_WAIT) band = 1;
            double heldPct = Truthy(sum.secs) ? sum.held / sum.secs : 0;
            if (band < 2 && heldPct >= BUSY_HELD && sum.secs > 0) band = 2;
            return new HeatFigures { minutes = sum.secs / MIN, band = band, heldPct = heldPct, queuedMin = sum.queued / MIN, jobsMin = sum.jobs / MIN, went = sum.went };
        }

        /// <summary>A number as a JavaScript condition reads it (0 and NaN are false).</summary>
        static bool Truthy(double x) => x != 0 && !double.IsNaN(x);

        static string RoundText(double m) => m < 1 ? "<1" : Js.S(JsMath.Round(m));

        static string WhyOf(string label, TrafficZoneKind kind, HeatFigures f)
        {
            var parts = new List<string>();
            parts.Add($"{(kind == TrafficZoneKind.cross ? "forklifts on it" : "a forklift in it")} {Js.S(JsMath.Round(f.heldPct * 100))}% of the time");
            if (f.queuedMin >= 0.5) parts.Add($"forklifts held up {RoundText(f.queuedMin)} min{(kind == TrafficZoneKind.cross ? " by traffic and junctions" : " queueing for it")}");
            if (f.jobsMin >= 0.5) parts.Add($"jobs held back {RoundText(f.jobsMin)} min waiting for room in it");
            if (kind != TrafficZoneKind.cross) parts.Add($"{Js.S(f.went)} went in");
            double tens = JsMath.Round(f.minutes / 10) * 10;
            return $"{label}, last {Js.S(Truthy(tens) ? tens : JsMath.Round(f.minutes))} min: {string.Join("; ", parts)}.";
        }

        /// <summary>Every zone's heat over the last `span` buckets (and the span before, once the record reaches back that far), hottest first.</summary>
        public static TrafficView View(GameState s, int span = HEAT_SPAN)
        {
            var zones = TrafficMeter.TrafficZones(GetLayout(s));
            int have = s.traffic?.buckets?.Count ?? 0;
            var o = new List<ZoneHeat>();
            foreach (var z in zones)
            {
                var f = Figures(TrafficMeter.TrafficSum(s, z.id, 0, span));
                var before = have > span ? Figures(TrafficMeter.TrafficSum(s, z.id, span, span)) : null;
                o.Add(new ZoneHeat
                {
                    id = z.id, label = z.label, kind = z.kind, x0 = z.x0, x1 = z.x1, z0 = z.z0, z1 = z.z1,
                    minutes = f.minutes, band = f.band, heldPct = f.heldPct, queuedMin = f.queuedMin, jobsMin = f.jobsMin, went = f.went,
                    tone = HEAT_TONE[f.band], before = before, why = WhyOf(z.label, z.kind, f),
                });
            }
            o.StableSort((a, b) =>
            {
                double d = b.band - a.band;
                if (Truthy(d)) return d;
                d = b.queuedMin + b.jobsMin - (a.queuedMin + a.jobsMin);
                if (Truthy(d)) return d;
                return string.CompareOrdinal(a.id, b.id) < 0 ? -1 : 1;
            });
            var hottest = o.FindFirst(z => z.band >= 2 && z.queuedMin + z.jobsMin > 0);
            // the buckets' `slice(-span)`: the last span of them (all of them for a span of 0)
            double secs = 0;
            var bs = s.traffic?.buckets;
            if (bs != null)
            {
                int start = -span;
                start = start < 0 ? Math.Max(bs.Count + start, 0) : Math.Min(start, bs.Count);
                for (int k = start; k < bs.Count; k++) secs += bs[k].secs;
            }
            return new TrafficView { zones = o, hottest = hottest, minutes = secs / MIN };
        }

        /// <summary>One line for turning the heat map on: the busiest zone, or why the floor shows nothing yet.</summary>
        public static string HeatSummary(GameState s)
        {
            var v = View(s);
            if (v.minutes < 1) return "Traffic heat map on: the lanes are measured from now, the first figures come in ten game minutes.";
            var z = v.hottest;
            if (z == null) return "Traffic heat map on: no lane held a forklift or a job up in the last two hours.";
            return $"Traffic heat map on: busiest is {z.label} ({HEAT_LABEL[z.band].ToLowerInvariant()}, {Js.S(JsMath.Round(z.queuedMin + z.jobsMin))} min held up).";
        }
    }
}
