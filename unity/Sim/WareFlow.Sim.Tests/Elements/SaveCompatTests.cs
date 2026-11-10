using System.Collections.Generic;
using WareFlow.Sim.Save;
using Xunit;

namespace WareFlow.Sim.Tests.Elements
{
    /// <summary>Careers saved before the new elements load and play on with none of them in their record (round 3).</summary>
    public class SaveCompatTests
    {
        [Theory]
        [InlineData("v1.4.0-two-sites")]
        [InlineData("v1.9.0-two-sites")]
        [InlineData("v1.10.0-two-sites")]
        [InlineData("v1.11.0-grow-day4")]
        public void OldCareersLoadWithoutThem(string name)
        {
            var res = SaveSystem.RestoreSave(Fixture.Load($"saves/{name}.json"));
            Assert.NotNull(res);
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var net = new Network(states, res.selectedSite);
            Assert.Null(net.progress.research);
            Assert.Null(net.progress.league);
            Assert.Null(net.progress.challenge);
            for (int i = 0; i < 600; i++) net.Tick();
            Assert.Null(net.progress.research);
            Assert.Null(net.progress.challenge);
            var json = Json.Stringify(net.progress);
            Assert.DoesNotContain("\"research\"", json);
            Assert.DoesNotContain("\"challenge\"", json);
            // the Company tab's views read them as they are
            Assert.Null(UiModel.ElementsViews.Research(net.Active.state).current);
            Assert.NotNull(UiModel.ElementsViews.League(net.States, net.progress, net.Active.state).division);
        }
    }
}
