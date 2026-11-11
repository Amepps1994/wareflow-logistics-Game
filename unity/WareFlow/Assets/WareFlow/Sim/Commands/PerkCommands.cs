using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>The player's orders for the network level's rewards (round 7, levels and progression): taking a perk.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>Take a perk (Config/Perks) with a perk point: for good, for the whole company.</summary>
        public CommandResult TakePerk(string id)
        {
            var d = Perks.ById(id);
            if (d == null) return Fail("Unknown perk.");
            string why = PerkSystem.Take(Ctx(), id);
            if (why != null) return Fail(why);
            return Ok($"{d.title}: {d.effect}");
        }
    }
}
