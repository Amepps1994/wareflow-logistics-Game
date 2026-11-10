using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>
    /// The real business's own commands (Config/Business). Switching a career over and stopping work for a client who has
    /// not paid act on every site at once, so the network has them (Network.StartRealBusiness, Network.StopWork).
    /// </summary>
    public sealed partial class GameCommands
    {
        /// <summary>
        /// Agency cover for vacancies (Staff tab): on, a floor post being recruited for is covered by an agency temp at the
        /// agency's rate; off, the shift runs one short until the new hire starts. For the whole company.
        /// </summary>
        public CommandResult SetAgencyCover(bool on)
        {
            var s = S();
            var b = s.progress.business;
            if (b == null) return Fail("Only a career that keeps the real books recruits for its posts.");
            b.noAgencyCover = on ? (bool?)null : true;
            StaffSystem.SyncRoster(s);
            return Ok(on ? "Agency temps cover the posts being recruited for." : "Posts being recruited for stay empty until the new hire starts.");
        }
    }
}
