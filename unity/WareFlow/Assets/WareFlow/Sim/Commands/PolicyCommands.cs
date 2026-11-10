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

        /// <summary>Ask a running client to take its slow stock of a product back (Config.SlowStock).</summary>
        public CommandResult ReturnSlowStock(string sku) => Of(SlowStockSystem.Return(Ctx(), sku));

        /// <summary>Change the site's energy contract: the flat rate or time-of-use (once a game day).</summary>
        public CommandResult SetTariff(EnergyTariff tariff) => Of(PolicySystem.SetTariff(Ctx(), tariff));

        /// <summary>Change when forklifts go to charge: as needed, topped up overnight, or that and kept off the chargers at the evening peak.</summary>
        public CommandResult SetChargeRule(ChargeRule rule) => Of(PolicySystem.SetCharging(Ctx(), rule));

        /// <summary>Send someone on a course to learn a second strength (Config.Courses): not past the credit line.</summary>
        public CommandResult SendOnCourse(string staffId, StaffTraitId teaches)
        {
            var s = S();
            var m = s.staff?[staffId ?? ""];
            var c = CourseSystem.Find(teaches);
            string why = CourseSystem.Block(s, m, c) ?? UiModel.Blockers.CreditBlocker(Helpers.CreditLeft(s), CourseSystem.Cost(s, c));
            if (why != null) return Fail(why);
            return Of(CourseSystem.Send(Ctx(), staffId, teaches));
        }
    }
}
