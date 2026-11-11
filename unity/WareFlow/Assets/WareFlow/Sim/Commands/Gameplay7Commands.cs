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

        /// <summary>Have a client's short orders followed by back orders for the rest, or not (Systems/BackOrders).</summary>
        public CommandResult SetBackOrders(string contractId, bool on)
        {
            var s = S();
            string why = BackOrders.Set(s, contractId, on);
            if (why != null) return Fail(why);
            var c = s.contracts.active[contractId];
            return Ok(on
                ? $"{c.client}: an order that leaves short is followed by a back order for the rest ({Format.FmtMoney(Config.BACK_ORDER.fee)} a second truck)."
                : $"{c.client}: an order that leaves short ships what is ready, and the rest is dropped.");
        }

        /// <summary>Keep a door for express and rush orders, or not (Systems/ExpressDoor).</summary>
        public CommandResult SetExpressDoor(string dockId, bool on)
        {
            var s = S();
            string why = ExpressDoor.Set(s, dockId, on);
            if (why != null) return Fail(why);
            string name = Layout.Site.DockName(s.docks[dockId]);
            return Ok(on
                ? $"{name} is kept for express and rush orders: other trucks use it only while none is due within {Js.S(Config.EXPRESS_DOOR.lookaheadMinutes)} min."
                : $"{name} takes any truck again.");
        }

        /// <summary>Set a product's reorder level in free pallets (one of REORDER_LEVEL.levels; 0 takes it off): Systems/ReorderLevels.</summary>
        public CommandResult SetReorderLevel(string sku, int pallets)
        {
            var s = S();
            string why = ReorderLevels.Set(s, sku, pallets);
            if (why != null) return Fail(why);
            string name = Data.Products.Product(sku).name;
            return Ok(pallets > 0
                ? $"{name}: a delivery is booked whenever fewer than {Format.Plural(pallets, "pallet")} are free and none is coming ({Format.FmtMoney(Config.REORDER_LEVEL.fee)} each)."
                : $"{name}: no reorder level.");
        }

        /// <summary>Give a forklift its side of the work: any work, goods in or goods out (Systems/ForkliftRoles).</summary>
        public CommandResult SetForkliftRole(string forkliftId, ForkliftRole role)
        {
            string why = ForkliftRoles.Set(S(), forkliftId, role);
            if (why != null) return Fail(why);
            return Ok(role == ForkliftRole.any ? $"{forkliftId} takes any work." : role == ForkliftRole.goodsIn
                ? $"{forkliftId} works goods in: unloading, put-away, stock moves and counts."
                : $"{forkliftId} works goods out: picking and loading orders.");
        }
    }
}
