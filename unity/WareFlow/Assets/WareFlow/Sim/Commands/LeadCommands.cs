using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>Shift leads (round 7, Config.Leads): promote a Skilled or Expert member of the floor to lead their shift, or stand them down.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>Make someone lead of their shift (the shift's lead until now goes back to their post alone).</summary>
        public CommandResult MakeLead(string staffId)
        {
            var c = Ctx();
            var r = LeadSystem.Promote(c, staffId);
            if (r.ok) c.fx.Add(new SoundEffect { id = SoundId.success });
            return Of(r);
        }

        /// <summary>Stand a shift lead down: they keep their post and their own pay.</summary>
        public CommandResult StandDownLead(string staffId) => Of(LeadSystem.StandDown(Ctx(), staffId));
    }
}
