using System;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/simulation.test.ts: the loop's determinism, its fixed ticks at any speed, pause, clamping and game over.</summary>
    public class SimulationTests
    {
        [Fact(DisplayName = "the same seed produces the same game")]
        public void TheSameSeedProducesTheSameGame()
        {
            var a = Create(seed: 77);
            var b = Create(seed: 77);
            a.Run(400);
            b.Run(400);
            Assert.Equal(Fingerprint(a.s), Fingerprint(b.s));
        }

        [Fact(DisplayName = "different seeds diverge")]
        public void DifferentSeedsDiverge()
        {
            var a = Create(seed: 77);
            var b = Create(seed: 78);
            a.Run(400);
            b.Run(400);
            Assert.NotEqual(Fingerprint(a.s), Fingerprint(b.s));
        }

        [Fact(DisplayName = "1×, 2× and 4× run the same fixed ticks, only faster")]
        public void OneTwoAndFourTimesRunTheSameFixedTicksOnlyFaster()
        {
            SimHarness RunAt(int speed, int frames)
            {
                var h = Create(seed: 5);
                h.sim.speed = speed;
                for (int i = 0; i < frames; i++) h.sim.Advance(1.0 / 60);
                return h;
            }
            var slow = RunAt(1, 2400); // 40 s of real time at 1×
            var fast = RunAt(4, 600); // 10 s of real time at 4×
            // floating-point accumulation may leave them one tick apart; line them up
            while (slow.s.tick < fast.s.tick) slow.sim.Tick();
            while (fast.s.tick < slow.s.tick) fast.sim.Tick();
            Assert.True(slow.s.tick > 1100, $"ran {slow.s.tick} ticks");
            Assert.Equal(Fingerprint(slow.s), Fingerprint(fast.s));
        }

        [Fact(DisplayName = "pause freezes the simulation")]
        public void PauseFreezesTheSimulation()
        {
            var h = Create();
            h.sim.speed = 0;
            string before = Fingerprint(h.s);
            for (int i = 0; i < 120; i++) h.sim.Advance(1.0 / 60);
            Assert.Equal(before, Fingerprint(h.s));
        }

        [Fact(DisplayName = "a long frame is clamped instead of exploding the simulation")]
        public void ALongFrameIsClampedInsteadOfExplodingTheSimulation()
        {
            var h = Create();
            h.sim.speed = 4;
            int ticks = h.sim.Advance(30);
            Assert.True(ticks <= MAX_TICKS_PER_FRAME, $"{ticks} ticks in one frame");
            Assert.True(h.s.time < 2, $"sim advanced {Js.Fixed(h.s.time, 2)} s");
        }

        [Fact(DisplayName = "the game stops advancing after bankruptcy")]
        public void TheGameStopsAdvancingAfterBankruptcy()
        {
            var h = Create();
            h.s.economy.cash = -1e6;
            h.sim.Tick();
            Assert.True(h.s.gameOver);
            double t = h.s.time;
            h.sim.Advance(0.2);
            Assert.Equal(t, h.s.time);
        }
    }
}
