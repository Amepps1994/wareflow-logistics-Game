using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>Round 8, the office and the staff: start-of-shift briefings (Config.Briefings) and a rest day for a strained Expert before their notice.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>Turn start-of-shift briefings on or off for the site (each shift with a lead holds one).</summary>
        public CommandResult SetBriefings(bool on) => Of(BriefingSystem.Set(Ctx(), on));

        /// <summary>Give a strained Expert a rest day now (their next shift off), before they hand in their notice.</summary>
        public CommandResult GiveRestDay(string staffId)
        {
            var c = Ctx();
            var r = BriefingSystem.GiveRestDay(c, staffId);
            if (r.ok) c.fx.Add(new SoundEffect { id = SoundId.success });
            return Of(r);
        }
    }
}
