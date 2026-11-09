using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// Sending a truck off early from the truck panel or the orders menu (Sim/UiModel/DepartOrders, ConfirmGate): the
    /// order's words as the HUD has always shown them, the Confirm words its first press turns them into, what that press
    /// arms, and the two-step press itself (a double-click's second click does not confirm, and it lapses).
    /// </summary>
    public class DepartConfirmTests
    {
        const string DELIVERY = "TRK-2481";

        [Fact(DisplayName = "a two-step order runs on its second press only, never on a double-click's second click, and lapses after a few seconds")]
        public void ATwoStepOrderRunsOnItsSecondPressOnly()
        {
            var g = new ConfirmGate();
            Assert.Null(g.Key);
            Assert.True(g.Press(null, 0), "an order with nothing to confirm runs at once");
            Assert.Null(g.Key);
            Assert.False(g.Press("a", 10), "the first press asks");
            Assert.True(g.Armed("a", 10.1));
            Assert.False(g.Armed("b", 10.1));
            Assert.False(g.Press("a", 10 + ConfirmGate.MIN_SECONDS / 2), "a double-click's second click does not confirm");
            Assert.True(g.Armed("a", 10 + ConfirmGate.MIN_SECONDS / 2), "and does not let it go");
            Assert.True(g.Press("a", 11), "the second press runs it");
            Assert.Null(g.Key);
            Assert.False(g.Armed("a", 11));
            // not pressed again in time, it lapses and the next press asks again
            Assert.False(g.Press("a", 20));
            Assert.False(g.Lapsed(20 + ConfirmGate.LAPSE_SECONDS - 0.01));
            Assert.True(g.Lapsed(20 + ConfirmGate.LAPSE_SECONDS));
            Assert.False(g.Armed("a", 20 + ConfirmGate.LAPSE_SECONDS));
            Assert.False(g.Press("a", 20 + ConfirmGate.LAPSE_SECONDS + 1), "after the lapse a press asks again");
            Assert.True(g.Armed("a", 20 + ConfirmGate.LAPSE_SECONDS + 1.5));
            // another order pressed asks for itself; the first is no longer armed
            Assert.False(g.Press("b", 40));
            Assert.False(g.Armed("a", 40.5));
            Assert.True(g.Press("b", 41));
            // cleared (another selection, Escape, the menu closed): nothing waits
            Assert.False(g.Press("c", 50));
            g.Clear();
            Assert.Null(g.Key);
            Assert.False(g.Armed("c", 50.5));
            Assert.False(g.Press("c", 51), "a press after a clear asks again");
        }

        [Fact(DisplayName = "a delivery at the gate with nothing off it is offered as Turn away, which asks first; once its shipment is done it simply departs")]
        public void ADeliveryAtTheGateIsTurnAwayWhichAsksFirst()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            Assert.Null(DepartOrders.For(h.s, h.s.trucks[DELIVERY])); // still on its way in: nothing to send off
            Assert.True(h.Run(60, () => h.s.trucks[DELIVERY]?.checkedIn == true), "at the gate");
            var t = h.s.trucks[DELIVERY];
            string before = Fingerprint(h.s);
            var d = DepartOrders.For(h.s, t);
            Assert.Equal(before, Fingerprint(h.s)); // a view: the game is not touched
            Assert.NotNull(d);
            Assert.Equal(DepartKind.turnAway, d.kind);
            Assert.Equal("Turn away", d.label);
            Assert.Equal("Cancels the shipment and costs reputation", d.hint);
            Assert.True(d.danger);
            Assert.Equal("Confirm turn away", d.confirmLabel);
            Assert.Equal("Press again: cancels it and costs reputation", d.confirmHint);
            Assert.Equal(DepartOrders.Key(h.s.siteId, t.id, DepartKind.turnAway), d.confirmKey);
            Assert.True(DepartOrders.Belongs(d.confirmKey, h.s.siteId, t.id));
            Assert.False(DepartOrders.Belongs(d.confirmKey, h.s.siteId, "TRK-248"), "a truck whose id starts the same is another truck");
            Assert.False(DepartOrders.Belongs(d.confirmKey, h.s.siteId + "x", t.id), "the same id at another site is another truck");
            Assert.False(DepartOrders.Belongs(null, h.s.siteId, t.id));
            // its shipment done (as the test sets it), it simply leaves: nothing to confirm
            h.s.shipments[t.shipmentId].status = ShipmentStatus.delivered;
            var plain = DepartOrders.For(h.s, t);
            Assert.Equal(DepartKind.depart, plain.kind);
            Assert.Equal("Depart site", plain.label);
            Assert.Equal("Leave through the exit gate", plain.hint);
            Assert.False(plain.danger);
            Assert.Null(plain.confirmKey);
            Assert.Null(plain.confirmLabel);
            Assert.Null(plain.confirmHint);
        }

        [Fact(DisplayName = "a delivery at its door is Turn away until a pallet comes off, then Send away unfinished, which says what goes back")]
        public void ADeliveryAtItsDoorIsSendAwayUnfinishedOnceAPalletIsOff()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            Assert.True(h.Run(60, () => h.s.trucks[DELIVERY]?.checkedIn == true), "at the gate");
            Assert.True(h.cmd.AssignDock(DELIVERY, "D2").ok);
            var t = h.s.trucks[DELIVERY];
            var sh = h.s.shipments[t.shipmentId];
            Assert.True(h.Run(200, () => t.status == TruckStatus.unloading), "docked");
            var first = DepartOrders.For(h.s, t);
            Assert.Equal(DepartKind.turnAway, first.kind);
            Assert.True(h.Run(600, () => sh.picked >= 1 && t.cargo.Count > 0), $"a pallet off (picked {sh.picked})");
            var d = DepartOrders.For(h.s, t);
            string back = $"{Format.Plural(t.cargo.Count, "pallet")} {(t.cargo.Count == 1 ? "goes" : "go")} back to the supplier";
            Assert.Equal(DepartKind.sendAway, d.kind);
            Assert.Equal("Send away unfinished", d.label);
            Assert.Equal(back, d.hint);
            Assert.True(d.danger);
            Assert.Equal("Confirm send away", d.confirmLabel);
            Assert.Equal($"Press again: {back}", d.confirmHint);
            // a first press armed as Turn away does not confirm the send-away: the key names the kind
            Assert.NotEqual(first.confirmKey, d.confirmKey);
        }

        [Fact(DisplayName = "an order docked and loaded short is offered as Dispatch part-loaded, its confirm words saying what it is paid for")]
        public void AnOrderLoadedShortIsDispatchPartLoaded()
        {
            var h = Create();
            Quiet(h.s);
            h.cmd.HoldTruck(DELIVERY, true); // the inbound delivery stays out of the way
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "PLC-40", pallets = 8, etaMinutes = 1 });
            var sh = h.s.shipments[id];
            Assert.Equal(2, sh.@short); // six in stock, so the order is two short
            sh.deadline += 3000; // nothing gives up on it during the test
            Truck T() => h.s.trucks[sh.truckId];
            bool Busy() => h.s.tasks.Some(k => k.truckId == T().id && k.status == TaskStatus.active);
            Assert.True(h.Run(900, () => TruckSystem.TruckAtRest(T()) == TruckSystem.AtDock && sh.loaded == 6 && !Busy()), $"loaded what there is ({sh.loaded}/{sh.totalPallets})");
            var d = DepartOrders.For(h.s, T());
            Assert.Equal(DepartKind.partLoaded, d.kind);
            Assert.Equal("Dispatch part-loaded (6/8)", d.label);
            Assert.Equal("Revenue is pro-rated", d.hint);
            Assert.True(d.danger);
            Assert.Equal("Confirm dispatch (6/8)", d.confirmLabel);
            Assert.Equal("Press again: paid for 6 of 8 pallets", d.confirmHint);
            Assert.Equal(DepartOrders.Key(h.s.siteId, T().id, DepartKind.partLoaded), d.confirmKey);
        }
    }
}
