using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay8
{
    /// <summary>Round 8's challenges (Config/Challenges spot, fill; Systems/ChallengeFeatures8), the Handbook page and the advisor's tips.</summary>
    public class Challenge8Tests
    {
        [Fact(DisplayName = "Spot market and Full house come after the flagship, in unlock order")]
        public void Order()
        {
            var ids = Challenges.ALL.Select(c => c.id).ToList();
            int flagship = ids.IndexOf("flagship");
            int spot = ids.IndexOf("spot-market");
            int full = ids.IndexOf("full-house");
            Assert.True(flagship >= 0 && spot > flagship && full > spot);
            Assert.True(Challenges.ById("spot-market").unlock > Challenges.ById("flagship").unlock);
            Assert.True(Challenges.ById("full-house").unlock > Challenges.ById("spot-market").unlock);
        }

        [Fact(DisplayName = "Spot market starts with spot work on; Full house with the general racks all but full, the same for a seed")]
        public void SetUp()
        {
            var a = ChallengeSystem.Create(Challenges.ById("spot-market"), 20481);
            Assert.True(SpotWork.On(a));
            var d = Challenges.ById("full-house");
            var b = ChallengeSystem.Create(d, 20481);
            var c = ChallengeSystem.Create(d, 20481);
            Assert.False(SpotWork.On(b));
            double full = Gameplay8Views.RacksFull(b, Layout.Site.GetLayout(b));
            Assert.True(full >= d.fill.Value - 0.01, $"{full}");
            Assert.Equal(Fingerprint(b.pallets), Fingerprint(c.pallets));
            Assert.Equal(b.rng, c.rng);
            Assert.Empty(Invariants.CheckInvariants(b));
        }

        [Fact(DisplayName = "the Handbook's page on spot work and the overflow store, with its figures, and the advisor's two tips")]
        public void HandbookAndTips()
        {
            var page = Handbook.ById("spot");
            Assert.Equal("spot", page.id);
            string all = string.Join(" ", page.body);
            Assert.Contains(OVERFLOW.store, all);
            Assert.Contains(Format.FmtMoney(OVERFLOW.tripFee), all);
            Assert.Contains("4, 8 or 16", all);
            Assert.Contains("spot", Advisor.IDS);
            Assert.Contains("overflow", Advisor.IDS);
            var n = new Network(new System.Collections.Generic.List<GameState> { Create().s });
            foreach (var id in new[] { "spot", "overflow" })
            {
                var t = Advisor.Make(id, n.States, n.progress, n.Active.state, true);
                Assert.NotNull(t);
                Assert.EndsWith(".", t.text);
                Assert.Equal("spot", t.topic);
            }
            // a full house's racks bring the overflow tip
            var s = ChallengeSystem.Create(Challenges.ById("full-house"), 7);
            var n2 = new Network(new System.Collections.Generic.List<GameState> { s });
            Assert.NotNull(Advisor.Make("overflow", n2.States, n2.progress, s));
        }
    }
}
