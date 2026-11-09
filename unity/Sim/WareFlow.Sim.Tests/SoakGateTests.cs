using WareFlow.Sim.Tools;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The soak's gate (wareflow-sim soak --gate; Tools/Lib/SoakGate.cs, linked into the tests): what fails a run, how the
    /// reasons and the verdict read, and the memory line it prints. The soak command itself runs only in the tools.
    /// </summary>
    public class SoakGateTests
    {
        const long MiB = 1024 * 1024;

        static MemoryReading Reading(long startMb, long endMb) => new MemoryReading
        {
            liveStart = startMb * MiB,
            liveEnd = endMb * MiB,
            peakInUse = 40 * MiB,
            allocated = 1500 * MiB,
            gen0 = 210,
            gen1 = 14,
            gen2 = 2,
            peakWorkingSet = 96 * MiB,
        };

        [Fact(DisplayName = "a run with nothing stuck, no violations and no game over passes, whatever its memory when no limit is given")]
        public void ACleanRunPasses()
        {
            var g = new SoakGate();
            g.Violations("d1 09:00", new string[0]);
            Assert.Equal(0, g.invariantCount);
            Assert.Empty(g.Failures(Reading(8, 9)));
            Assert.Empty(new SoakGate().Failures(Reading(8, 500)));
            Assert.Empty(new SoakGate().Failures(null));
        }

        [Fact(DisplayName = "STUCK? reports fail it, counted each time and naming each truck or forklift once")]
        public void StuckReportsFail()
        {
            var g = new SoakGate();
            g.Stuck("FL-02");
            g.Stuck("TRK-2490");
            g.Stuck("FL-02");
            Assert.Equal(new[] { "stuck work: 3 STUCK? reports (FL-02, TRK-2490)" }, g.Failures(null));
            var one = new SoakGate();
            one.Stuck("FL-01");
            Assert.Equal(new[] { "stuck work: 1 STUCK? report (FL-01)" }, one.Failures(null));
        }

        [Fact(DisplayName = "past six names the stuck-work reason says how many more")]
        public void StuckNamesAreCapped()
        {
            var g = new SoakGate();
            for (int k = 1; k <= 8; k++) g.Stuck($"FL-0{k}");
            Assert.Equal("stuck work: 8 STUCK? reports (FL-01, FL-02, FL-03, FL-04, FL-05, FL-06 and 2 more)", Assert.Single(g.Failures(null)));
        }

        [Fact(DisplayName = "a stuck yard fails it, with the spell under the reason")]
        public void AStuckYardFails()
        {
            var g = new SoakGate();
            g.YardStuck("d1 12:40: nothing finished since 10:30; waiting: TRK-2490 queued");
            Assert.Equal("stuck yard: 1 spell of two game hours with nothing finished while a truck waited\n      d1 12:40: nothing finished since 10:30; waiting: TRK-2490 queued", Assert.Single(g.Failures(null)));
        }

        [Fact(DisplayName = "invariant violations fail it: every one counted, the first sighting of each different one shown, six at most")]
        public void ViolationsFail()
        {
            var g = new SoakGate();
            g.Violations("d1 09:10", new[] { "Z1 is held by FL-09, which does not exist" });
            g.Violations("d1 09:20", new[] { "Z1 is held by FL-09, which does not exist", "P-4 is in S-1-0, which holds nothing" });
            Assert.Equal("invariants: 3 violations, 2 different\n      d1 09:10: Z1 is held by FL-09, which does not exist\n      d1 09:20: P-4 is in S-1-0, which holds nothing", Assert.Single(g.Failures(null)));
            for (int k = 0; k < 10; k++) g.Violations("d1 10:00", new[] { $"broken {k}" });
            Assert.Equal(13, g.invariantCount);
            Assert.Equal(SoakGate.EXAMPLES, g.invariantExamples.Count);
        }

        [Fact(DisplayName = "game over fails it")]
        public void GameOverFails()
        {
            var g = new SoakGate { gameOverAt = "d2 03:40 (cash $-15210)" };
            Assert.Equal(new[] { "game over at d2 03:40 (cash $-15210)" }, g.Failures(null));
        }

        [Fact(DisplayName = "memory fails it only with a limit, and only past it")]
        public void MemoryGrowthNeedsALimit()
        {
            var r = Reading(8, 18);
            Assert.Empty(new SoakGate().Failures(r));
            Assert.Empty(new SoakGate { maxGrowthMb = 10 }.Failures(r));
            Assert.Empty(new SoakGate { maxGrowthMb = 12.5 }.Failures(r));
            Assert.Equal(new[] { "memory: the live managed heap grew 10.0 MB (limit 8 MB)" }, new SoakGate { maxGrowthMb = 8 }.Failures(r));
            Assert.Empty(new SoakGate { maxGrowthMb = 0 }.Failures(Reading(9, 8)));
            Assert.Empty(new SoakGate { maxGrowthMb = 8 }.Failures(null));
        }

        [Fact(DisplayName = "every reason is listed, in order: stuck work, stuck yard, invariants, game over, memory")]
        public void EveryReasonInOrder()
        {
            var g = new SoakGate { gameOverAt = "d1 17:00 (cash $-15001)", maxGrowthMb = 1 };
            g.Violations("d1 09:00", new[] { "x" });
            g.YardStuck("y");
            g.Stuck("FL-01");
            var f = g.Failures(Reading(8, 18));
            Assert.Equal(5, f.Count);
            Assert.StartsWith("stuck work:", f[0]);
            Assert.StartsWith("stuck yard:", f[1]);
            Assert.StartsWith("invariants:", f[2]);
            Assert.StartsWith("game over at", f[3]);
            Assert.StartsWith("memory:", f[4]);
        }

        [Fact(DisplayName = "the verdict: passed with the checks named (and the limit when given), or SOAK GATE FAILED with a line a reason")]
        public void TheVerdict()
        {
            var clean = new SoakGate();
            Assert.Equal("soak gate passed: no stuck work, no stuck yard, no invariant violations, no game over", clean.Verdict(clean.Failures(null)));
            var limited = new SoakGate { maxGrowthMb = 12.5 };
            Assert.Equal("soak gate passed: no stuck work, no stuck yard, no invariant violations, no game over, the live heap grew no more than 12.5 MB", limited.Verdict(limited.Failures(Reading(8, 18))));
            var g = new SoakGate { gameOverAt = "d1 17:00 (cash $-15001)" };
            g.YardStuck("d1 12:40: nothing finished since 10:30; waiting: TRK-2490 queued");
            Assert.Equal("SOAK GATE FAILED:\n  - stuck yard: 1 spell of two game hours with nothing finished while a truck waited\n      d1 12:40: nothing finished since 10:30; waiting: TRK-2490 queued\n  - game over at d1 17:00 (cash $-15001)", g.Verdict(g.Failures(null)));
        }

        [Fact(DisplayName = "the memory line: the live heap at the start and the end and its growth, the most in use, allocated, collections and the peak working set")]
        public void TheMemoryLine()
        {
            Assert.Equal("memory: managed heap 8.0 MB live at the start, 9.0 MB at the end (+1.0 MB), at most 40.0 MB in use; 1500.0 MB allocated, 210/14/2 collections (gen 0/1/2); peak working set 96.0 MB", Reading(8, 9).Line());
            var shrank = new MemoryReading { liveStart = 9 * MiB, liveEnd = 8 * MiB + MiB / 2 };
            Assert.Equal(-MiB / 2, shrank.Growth);
            Assert.Contains("(-0.5 MB)", shrank.Line());
            // 1.25 MB: a tie rounds up, as toFixed does
            Assert.Equal("1.3", MemoryReading.Mb(1310720));
        }
    }
}
