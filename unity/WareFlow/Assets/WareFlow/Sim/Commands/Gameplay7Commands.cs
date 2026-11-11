using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Commands
{
    /// <summary>Round 7's player commands (Config/Gameplay7): the gameplay feature enhancements.</summary>
    public sealed partial class GameCommands
    {
        /// <summary>Ring an order's customer and agree a later time: `minutes` more (one of PROMISE.minutes) for a discount (Systems/Promises).</summary>
        public CommandResult AgreeLaterTime(string shipmentId, int minutes)
        {
            var s = S();
            string why = Promises.Agree(Ctx(), shipmentId, minutes);
            if (why != null) return Fail(why);
            var sh = s.shipments[shipmentId];
            return Ok($"{sh.customer} agreed: {sh.id} is due by {Format.ClockString(sh.deadline)}, {Format.FmtMoney(sh.agreed.discount)} off.");
        }
    }
}
