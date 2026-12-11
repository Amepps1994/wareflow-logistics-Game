using WareFlow.Sim.Save;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// A yard freeze the audit's after-scan found (Spot market, the round 8 player, seed 2). An outbound truck pulled up 17 cm
    /// short of the end of its approach to Dock 1 with an inbound truck's nose in front of it, the inbound truck heading round
    /// to the north doors. A truck held that close to the end of its path was never counted as blocked, so the deadlock breaker
    /// never let it through: it never started to reverse, the inbound truck and a leaving truck waited on it and on each other,
    /// and the yard, the gate and the road stood all night while reputation fell from 85 to 36. The save
    /// (Fixtures/saves/v2.10.0-yard-freeze.json.gz) is that run at 19:10 on day 4, as the two trucks set off.
    /// </summary>
    public class YardFreezeTests
    {
        const string OUTBOUND = "TRK-3465";
        const string INBOUND = "TRK-3455";

        [Fact(DisplayName = "a truck held a hand's breadth short of its dock creeps the last bit and reverses on, and the yard round it moves again")]
        public void ATruckHeldJustShortOfItsDockStillReversesOn()
        {
            var res = SaveSystem.RestoreSave(Fixture.Load("saves/v2.10.0-yard-freeze.json"));
            Assert.NotNull(res.state);
            var sim = new Simulation(res.state);
            var s = sim.state;
            Assert.Equal(TruckStatus.movingToDock, s.trucks[OUTBOUND].status);
            Assert.Equal(TruckStatus.movingToDock, s.trucks[INBOUND].status);
            var inboundAt = s.trucks[INBOUND].pts[0];

            // 2.9.0: the outbound truck stood at 16.93 of its 17.1 m from 19:10 to the end of the challenge
            int ticks = (int)(60 / TICK);
            for (int i = 0; i < ticks && s.trucks[OUTBOUND].status == TruckStatus.movingToDock; i++) sim.Tick();
            Assert.NotEqual(TruckStatus.movingToDock, s.trucks[OUTBOUND].status);

            // and with it out of the way the inbound truck heads on round to its door
            for (int i = 0; i < ticks; i++) sim.Tick();
            var inbound = s.trucks[INBOUND];
            Assert.True(inbound.status != TruckStatus.movingToDock || MathUtil.Dist(inbound.pts[0], inboundAt) > 5,
                $"{INBOUND} has moved on ({inbound.status}, {inbound.note})");
        }
    }
}
