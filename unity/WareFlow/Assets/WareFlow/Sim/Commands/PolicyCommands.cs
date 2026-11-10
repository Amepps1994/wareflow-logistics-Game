using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>
    /// How the player runs a site (gameplay depth, round 3: PolicySystem): pay against the local market and the crews'
    /// pallet bonus.
    /// </summary>
    public sealed partial class GameCommands
    {
        static CommandResult Of(ServiceResult r) => r.ok ? Ok(r.message) : Fail(r.message);

        /// <summary>Set the site's pay: below the market, at it, or above it (a cut strains its Experts at once).</summary>
        public CommandResult SetPay(PayLevel level) => Of(PolicySystem.SetPay(Ctx(), level));

        /// <summary>Turn the pallet bonus on or off for one shift's crew.</summary>
        public CommandResult SetBonus(ShiftId shift, bool on) => Of(PolicySystem.SetBonus(Ctx(), shift, on));
    }
}
