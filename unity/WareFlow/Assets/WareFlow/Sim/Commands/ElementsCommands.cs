using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>The player's orders for the company's long-term game (round 3, new game elements): the research programme.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>Start a research project (Config/Research): paid now from the company's cash, finished after its hours.</summary>
        public CommandResult StartResearch(string id)
        {
            var d = Research.ById(id);
            if (d == null) return Fail("Unknown project.");
            string why = ResearchSystem.Start(Ctx(), id);
            if (why != null) return Fail(why);
            return Ok($"{d.title}: research started, ready in {Js.S(d.hours)} game hours. {d.effect}");
        }
    }
}
