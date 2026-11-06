using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/openings.test.ts: a newly opened site keeps the clients it opens with. Eastport and Regional, opened through
    /// the network like the site menu does, give their opening clients twelve hours to settle in, and those clients see out
    /// their first term even when service is poor after that.
    /// </summary>
    public class OpeningsTests
    {
        /// <summary>A finished shipment of contract `id` (only what the service judgement reads).</summary>
        static Shipment Outcome(string id) => new Shipment { contractId = id, revenueEarned = 100, penaltyCharged = 0 };

        [Fact(DisplayName = "Eastport and Regional, opened mid-career, keep their opening clients through a bad first day")]
        public void EastportAndRegionalOpenedMidCareerKeepTheirOpeningClientsThroughABadFirstDay()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 13 });
            // Southfield without traffic keeps the run short
            Quiet(st);
            var n = new Network(new[] { st });
            n.progress.level = 4;
            n.progress.xp = Levels.LEVELS[3].xp;
            n.Active.state.economy.cash = 400000;
            n.Active.state.reputation = 90;
            n.Spread(n.Active.state);
            // they open two hours in, into the morning rush
            for (int i = 0; i < JsMath.Round((120 * SIM_SECONDS_PER_GAME_MINUTE) / TICK); i++) n.Tick();
            foreach (var id in new[] { "eastport", "regional" })
            {
                double opened = n.Active.state.time;
                Ok(opened > 0);
                Ok(n.OpenSite(id).ok, id);
                var sim = n.sites[id];
                var s = sim.state;
                var ctx = SimContext.Make(s, sim.effects, TICK);
                var opening = s.contracts.active.Values.Filter(c => c.starter);
                Ok(opening.Count >= 2, id);
                foreach (var c in opening)
                {
                    Ok(ContractSystem.InStarterGrace(s, c), $"{id}: {c.client} is settling in");
                    Num(ContractSystem.JudgedFrom(c), opened + SLA.starterGrace * SIM_SECONDS_PER_GAME_MINUTE, $"{id}: {c.client} judges from twelve hours after the opening");
                    // every shipment of the first hours late: enough to warn a client and see it walk away, were they judged
                    for (int i = 0; i < SLA.minShipments + SLA.grace; i++) ContractSystem.RecordContractOutcome(ctx, Outcome(c.id), false);
                    Eq(c.status, ContractStatus.active, $"{id}: {c.client}");
                    Num(c.warnedAt, -1, $"{id}: {c.client} is not warned in its first hours");
                    Assert.Empty(c.record);
                }
                // judged from then on: poor service brings a warning, but the opening clients stay to the end of their first term
                s.time = ContractSystem.JudgedFrom(opening[0]);
                foreach (var c in opening)
                {
                    for (int i = 0; i < SLA.minShipments + SLA.grace; i++) ContractSystem.RecordContractOutcome(ctx, Outcome(c.id), false);
                    Ok(c.warnedAt >= 0, $"{id}: {c.client} is warned");
                    Eq(c.status, ContractStatus.active, $"{id}: {c.client} stays");
                }
            }
        }
    }
}
