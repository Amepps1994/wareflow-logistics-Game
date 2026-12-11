using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;

namespace WareFlow.Sim.Tests.Progression7
{
    /// <summary>
    /// The national stage's two challenges (round 7): National account at level 5 and The flagship at the flagship level (9;
    /// 8 until audit 2.10), both at the
    /// Regional Distribution Center, after the other nine and opened by more stars. Each is offered the contracts its level
    /// brings, and plays as a challenge does: no perks, no goals, no league.
    /// </summary>
    public class ChallengeLevelsTests
    {
        [Fact(DisplayName = "two more challenges after the nine, at the national and flagship levels, opened by 14 and 17 stars")]
        public void TheTwo()
        {
            // after the nine of rounds 3 and 5, in unlock order with any other round's (the list is ordered by the stars it asks)
            var ids = Challenges.ALL.Select(c => c.id).ToList();
            Assert.True(ids.IndexOf("national-account") >= 9 && ids.IndexOf("flagship") > ids.IndexOf("national-account"), string.Join(", ", ids));
            var a = Challenges.ById("national-account");
            var b = Challenges.ById("flagship");
            Assert.Equal((Contracts.NATIONAL_LEVEL, Contracts.FLAGSHIP_LEVEL), (a.level, b.level));
            Assert.Equal((14, 17), (a.unlock, b.unlock));
            Assert.Equal("regional", a.site);
            Assert.Equal("regional", b.site);
            Assert.Equal(ChallengeMeasure.profit, a.measure);
            Assert.Equal(ChallengeMeasure.onTime, b.measure);
        }

        [Theory(DisplayName = "each is offered the top contracts its level brings, and has no perks")]
        [InlineData("national-account", 5)]
        [InlineData("flagship", 6)]
        public void Offers(string id, int top)
        {
            var s = ChallengeSystem.Create(Challenges.ById(id), 7);
            Assert.Equal(top, Warehouse.SiteTier(s, s.progress.level));
            var tiers = new List<int>();
            for (int i = 0; i < 30; i++)
            {
                var o = ContractSystem.MakeOffer(s);
                if (o != null) tiers.Add(o.tier);
            }
            Assert.Contains(top, tiers);
            Assert.Equal(0, PerkSystem.Points(s.progress));
        }
    }
}
