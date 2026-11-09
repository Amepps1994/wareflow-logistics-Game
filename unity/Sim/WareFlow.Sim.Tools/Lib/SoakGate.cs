using System;
using System.Collections.Generic;
using System.Linq;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// The soak's gate (`soak --gate`, this port's: scripts/soak.ts has none): what the run fails on (the soak's own STUCK?
    /// reports, a stuck yard as the career check's ProgressWatch sees it, invariant violations, game over and, only with
    /// --max-growth-mb, the live managed heap growing past a limit) and how the reasons read. Plain C# with no game state
    /// in it, so the simulation's tests compile this file as well (WareFlow.Sim.Tests.csproj links it; SoakGateTests).
    /// </summary>
    public sealed class SoakGate
    {
        /// <summary>Examples kept of each kind of failure (six, as the multi-day suite keeps).</summary>
        public const int EXAMPLES = 6;

        /// <summary>STUCK? lines printed: a truck or forklift neither idle, charging, queued nor at the gate, unchanged for 300 sim s (one a report).</summary>
        public int stuckReports;
        /// <summary>The trucks and forklifts those lines named, each once, in the order first named.</summary>
        public readonly List<string> stuckIds = new List<string>();
        /// <summary>Stuck spells of the yard: two game hours with nothing finished while a truck waited through them (one a spell).</summary>
        public int yardStuck;
        public readonly List<string> yardExamples = new List<string>();
        /// <summary>Invariant violations summed over every check, and the first sighting of each different one.</summary>
        public int invariantCount;
        public readonly List<string> invariantExamples = new List<string>();
        readonly HashSet<string> violationKinds = new HashSet<string>();
        /// <summary>When and how the run ended in game over (null: it did not).</summary>
        public string gameOverAt;
        /// <summary>--max-growth-mb: the most the live managed heap may grow over the run, in MB (null: reported, not judged).</summary>
        public double? maxGrowthMb;

        public void Stuck(string id)
        {
            stuckReports++;
            if (!stuckIds.Contains(id)) stuckIds.Add(id);
        }

        public void YardStuck(string line)
        {
            yardStuck++;
            if (yardExamples.Count < EXAMPLES) yardExamples.Add(line);
        }

        /// <summary>One check's violations, found at `at` (the day and the clock).</summary>
        public void Violations(string at, IEnumerable<string> found)
        {
            foreach (var v in found)
            {
                invariantCount++;
                if (violationKinds.Add(v) && invariantExamples.Count < EXAMPLES) invariantExamples.Add($"{at}: {v}");
            }
        }

        /// <summary>Why the run fails, one reason an entry (its examples on lines of their own under it); empty: it passes.</summary>
        public List<string> Failures(MemoryReading memory)
        {
            var o = new List<string>();
            if (stuckReports > 0)
                o.Add($"stuck work: {Plural(stuckReports, "STUCK? report")} ({string.Join(", ", stuckIds.Take(EXAMPLES))}{(stuckIds.Count > EXAMPLES ? $" and {stuckIds.Count - EXAMPLES} more" : "")})");
            if (yardStuck > 0) o.Add($"stuck yard: {Plural(yardStuck, "spell")} of two game hours with nothing finished while a truck waited{Under(yardExamples)}");
            if (invariantCount > 0) o.Add($"invariants: {Plural(invariantCount, "violation")}, {violationKinds.Count} different{Under(invariantExamples)}");
            if (gameOverAt != null) o.Add($"game over at {gameOverAt}");
            if (maxGrowthMb != null && memory != null && memory.Growth / MemoryReading.MB > maxGrowthMb.Value)
                o.Add($"memory: the live managed heap grew {MemoryReading.Mb(memory.Growth)} MB (limit {Js.S(maxGrowthMb.Value)} MB)");
            return o;
        }

        /// <summary>
        /// The verdict the soak prints after its memory line: `soak gate passed: ...`, or `SOAK GATE FAILED:` with a line for
        /// each reason (the multi-day suite's GATES FAILED form). `failures` is what Failures gave.
        /// </summary>
        public string Verdict(List<string> failures) =>
            failures.Count > 0
                ? $"SOAK GATE FAILED:\n{string.Join("\n", failures.Select(f => $"  - {f}"))}"
                : $"soak gate passed: no stuck work, no stuck yard, no invariant violations, no game over{(maxGrowthMb != null ? $", the live heap grew no more than {Js.S(maxGrowthMb.Value)} MB" : "")}";

        static string Plural(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

        static string Under(List<string> lines) => string.Concat(lines.Select(l => "\n      " + l));
    }

    /// <summary>
    /// One run's managed memory: the live heap after a full collection at the start and at the end, the most in use
    /// between (sampled), what was allocated and how many collections ran meanwhile, and the process's peak working set.
    /// </summary>
    public sealed class MemoryReading
    {
        /// <summary>Bytes in a MB as the line prints it (1024 × 1024).</summary>
        public const double MB = 1024 * 1024;

        public long liveStart, liveEnd, peakInUse, allocated, peakWorkingSet;
        public int gen0, gen1, gen2;

        /// <summary>How much the live heap grew over the run, in bytes (below 0 when it shrank).</summary>
        public long Growth => liveEnd - liveStart;

        public static string Mb(long bytes) => Js.Fixed(bytes / MB, 1);

        public string Line() =>
            $"memory: managed heap {Mb(liveStart)} MB live at the start, {Mb(liveEnd)} MB at the end ({(Growth < 0 ? "-" : "+")}{Mb(Math.Abs(Growth))} MB), at most {Mb(peakInUse)} MB in use; {Mb(allocated)} MB allocated, {S(gen0)}/{S(gen1)}/{S(gen2)} collections (gen 0/1/2); peak working set {Mb(peakWorkingSet)} MB";

        static string S(int n) => Js.S(n);
    }
}
