using System;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.UiModel
{
    /// <summary>What sending a truck off now does: it simply leaves, or it goes short, unfinished or refused.</summary>
    public enum DepartKind { depart, partLoaded, sendAway, turnAway }

    /// <summary>
    /// A truck's departure order as the truck panel and the orders menu offer it (the original actions.ts truckActions'
    /// depart action): its words, what it costs and its look, and for one that cannot be taken back (dispatching an order
    /// short, sending a delivery away unfinished, turning a truck away) the words it says while it waits for a second press.
    /// </summary>
    public sealed class DepartOrder
    {
        public DepartKind kind;
        /// <summary>The button's or the row's words ("Turn away") and what it costs ("Cancels the shipment and costs reputation").</summary>
        public string label, hint;
        /// <summary>Red: it costs money or reputation, and it asks first.</summary>
        public bool danger;
        /// <summary>The words while it waits for its second press ("Confirm turn away"); null for a plain departure.</summary>
        public string confirmLabel, confirmHint;
        /// <summary>What its first press arms in a ConfirmGate: the site, the truck and the kind (Key); null for a plain departure.</summary>
        public string confirmKey;
    }

    /// <summary>The departure order for a truck, from the live state; read only, so it never moves the game.</summary>
    public static class DepartOrders
    {
        /// <summary>The truck's departure order, or null while it cannot be sent off (it is not at the gate, in staging, at a door or waiting at a hub's door).</summary>
        public static DepartOrder For(GameState s, Truck t)
        {
            if (t == null || TruckSystem.TruckAtRest(t) == null) return null;
            bool docked = Helpers.IsDockedStatus(t);
            var sh = s.shipments[t.shipmentId];
            var o = new DepartOrder { kind = DepartKind.depart, label = "Depart site", hint = "Leave through the exit gate" };
            // an outbound truck with pallets aboard is dispatched with them wherever it stands; only an empty one is turned away
            if (t.direction == TruckDirection.outbound && sh != null && sh.status != ShipmentStatus.delivered && (docked || sh.loaded > 0) && sh.loaded < sh.totalPallets)
            {
                o.kind = DepartKind.partLoaded;
                o.label = $"Dispatch part-loaded ({sh.loaded}/{sh.totalPallets})";
                o.hint = "Revenue is pro-rated";
                o.confirmLabel = $"Confirm dispatch ({sh.loaded}/{sh.totalPallets})";
                o.confirmHint = $"Press again: paid for {sh.loaded} of {sh.totalPallets} pallets";
            }
            else if (t.direction == TruckDirection.inbound && t.cargo.Count > 0 && sh != null && sh.status != ShipmentStatus.delivered && sh.picked > 0)
            {
                // part-unloaded, at its door or moved to staging since: what came off is received, the rest goes back
                string back = $"{Format.Plural(t.cargo.Count, "pallet")} {(t.cargo.Count == 1 ? "goes" : "go")} back to the supplier";
                o.kind = DepartKind.sendAway;
                o.label = "Send away unfinished";
                o.hint = back;
                o.confirmLabel = "Confirm send away";
                o.confirmHint = $"Press again: {back}";
            }
            else if ((!docked || t.direction == TruckDirection.inbound) && sh != null && sh.status != ShipmentStatus.delivered)
            {
                // nothing off it yet (at its door too): the delivery is refused
                o.kind = DepartKind.turnAway;
                o.label = "Turn away";
                o.hint = "Cancels the shipment and costs reputation";
                o.confirmLabel = "Confirm turn away";
                o.confirmHint = "Press again: cancels it and costs reputation";
            }
            o.danger = o.kind != DepartKind.depart;
            if (o.danger) o.confirmKey = Key(s.siteId, t.id, o.kind);
            return o;
        }

        /// <summary>"classic/TRK-2481/turnAway": the site (truck ids repeat across sites), the truck and what the press would do.</summary>
        public static string Key(string siteId, string truckId, DepartKind kind) => $"{siteId}/{truckId}/{kind}";

        /// <summary>The key is this truck's, at this site (whatever the kind).</summary>
        public static bool Belongs(string key, string siteId, string truckId) => key != null && key.StartsWith($"{siteId}/{truckId}/", StringComparison.Ordinal);
    }
}
