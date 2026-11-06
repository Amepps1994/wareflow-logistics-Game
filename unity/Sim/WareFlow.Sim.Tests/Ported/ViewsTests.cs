using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Format;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/views.test.ts: the HUD's view models (ui-model/views.ts, ui-model/describe.ts): the inventory list, the
    /// shipment list and tracker, the tracking card, the warehouse summary and Needs attention, a shipment's clock and a
    /// finished trip. The tests of the HUD's own actions (components/hud/actions.ts) and stores (stores/uiStore.ts,
    /// stores/gameStore.ts) are skipped: those live in the Unity game assembly, which this project cannot reference.
    /// </summary>
    public class ViewsTests
    {
        const string GAME = "the subject lives in the Unity game assembly: components/hud/actions.ts is Game/HudSelectionFloor.cs, HudSelectionTrucks.cs and HudContextMenu.cs";
        const string STORE = "needs the React stores (stores/uiStore.ts, stores/gameStore.ts), whose C# side is the HUD in the Unity game assembly";

        /// <summary>A step of a shipment's timeline by its key.</summary>
        static TimelineStep StepOf(TrackingView v, string key) => v.steps.Find(x => x.key == key);

        [Fact(DisplayName = "the inventory list says \"Arriving\" when a delivery already covers the shortfall, and offers no reorder for a product nobody orders")]
        public void TheInventoryListSaysArrivingWhenADeliveryAlreadyCoversTheShortfallAndOffersNoReorderForAProductNobodyOrders()
        {
            var h = Create();
            Quiet(h.s);
            // Safety Helmet: nothing in the racks yet, three pallets on the truck at the gate
            var helmets = Views.InventoryRows(h.s).Find(r => r.sku == "HLM-Y");
            Assert.Equal(0, helmets.qty);
            Assert.True(helmets.incoming >= Products.Product("HLM-Y").reorderThreshold, $"{Js.S(helmets.incoming)} incoming covers the reorder point");
            Assert.Equal("Arriving", helmets.status);
            Assert.Equal(Tone.info, helmets.tone);
            Assert.True(helmets.active);
            // Packing Tape: nothing anywhere, so a reorder is the right call
            var tape = Views.InventoryRows(h.s).Find(r => r.sku == "TPE-48");
            Assert.Equal("Out of stock", tape.status);
            Assert.Equal(Tone.bad, tape.tone);
            Assert.True(tape.active);
            // a client's product after the client has gone: the stock stays listed, the chip goes neutral
            h.s.activeSkus = h.s.activeSkus.Filter(sku => sku != "BX-M");
            var boxes = Views.InventoryRows(h.s).Find(r => r.sku == "BX-M");
            Assert.True(boxes.qty > 0);
            Assert.False(boxes.active);
            Assert.Equal("No client", boxes.status);
            Assert.Equal(Tone.neutral, boxes.tone);
            Assert.True(boxes.note == "Awaiting collection", "the client who left takes it away");
            Assert.Equal("", tape.note);
        }

        [Fact(DisplayName = "the inventory list says \"Arriving\" as soon as any truck brings a product, because a reorder is refused while one is on the way")]
        public void TheInventoryListSaysArrivingAsSoonAsAnyTruckBringsAProductBecauseAReorderIsRefusedWhileOneIsOnTheWay()
        {
            var h = Create();
            Quiet(h.s);
            var tape = Products.Product("TPE-48");
            Assert.Equal("Out of stock", Views.InventoryRows(h.s).Find(r => r.sku == tape.sku).status);
            // one routine pallet: well short of the reorder point, yet the command would refuse a second truck
            var id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { sku = tape.sku, pallets = 1 });
            Assert.True(id != null, "the delivery is booked");
            var row = Views.InventoryRows(h.s).Find(r => r.sku == tape.sku);
            Assert.True(row.incoming < tape.reorderThreshold, $"{Js.S(row.incoming)} incoming does not cover the reorder point of {Js.S(tape.reorderThreshold)}");
            Assert.Equal("Arriving", row.status);
            Assert.True(row.tone == Tone.info, "an info chip: the panel offers the reorder button only on a bad or warn row");
            Assert.True(row.active, "the client is still under contract");
            var r = h.cmd.ReorderSku(tape.sku);
            Assert.False(r.ok);
            Assert.True(r.message.StartsWith($"{id} already brings {tape.name}", StringComparison.Ordinal), r.message);
        }

        [Fact(DisplayName = "the shipment list keeps the tracked shipment once it is older than the six most recent, and a turned-away shipment sorts by its ETA")]
        public void TheShipmentListKeepsTheTrackedShipmentOnceItIsOlderThanTheSixMostRecentAndATurnedAwayShipmentSortsByItsEta()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            var ids = s.shipments.Keys;
            Assert.True(ids.Count >= 5);
            // every shipment finished, the first one longest ago
            for (int i = 0; i < ids.Count; i++)
            {
                var sh = s.shipments[ids[i]];
                sh.status = ShipmentStatus.delivered;
                sh.steps.delivered = 100 + i * 10;
            }
            // pad with more finished shipments so the oldest falls off the recent six
            for (int i = 0; i < 6; i++)
            {
                var src = s.shipments[ids[1]];
                string id = $"SHP-9{i}";
                // { ...src, id, steps: { ...src.steps, delivered: 1000 + i * 10 } }
                var copy = Json.Parse<Shipment>(Json.Stringify(src));
                copy.id = id;
                copy.steps.delivered = 1000 + i * 10;
                s.shipments[id] = copy;
            }
            var oldest = ids[0];
            Assert.True(Views.ShipmentList(s).Count == 6, "six recent finished shipments");
            Assert.True(!Views.ShipmentList(s).Any(x => x.id == oldest), "the oldest is off the plain list");
            var kept = Views.ShipmentList(s, oldest);
            Assert.Equal(7, kept.Count);
            Assert.True(kept.Any(x => x.id == oldest), "the tracked shipment stays listed");
            // a cancelled shipment has no delivered time: its ETA places it among the recent ones instead of last
            var cancelled = s.shipments[ids[2]];
            cancelled.status = ShipmentStatus.cancelled;
            cancelled.steps.delivered = null;
            cancelled.eta = 2000;
            Assert.True(Views.ShipmentList(s)[0].id == cancelled.id, "the shipment turned away just now comes first");
        }

        [Fact(DisplayName = "the tracker moves on from a finished shipment a few minutes after it is done, unless the player picked it", Skip = STORE + " (useUiStore.trackShipment, selectAndFocus)")]
        public void TheTrackerMovesOnFromAFinishedShipmentAFewMinutesAfterItIsDoneUnlessThePlayerPickedIt() { }

        [Fact(DisplayName = "the tracking card’s times hold still and agree with the truck panel")]
        public void TheTrackingCardsTimesHoldStillAndAgreeWithTheTruckPanel()
        {
            double min = SIM_SECONDS_PER_GAME_MINUTE;
            var g = Create(tutorial: true);
            g.Run(40);
            // an inbound truck at the gate says since when, not an ETA that is always the time now
            var t = g.s.trucks["TRK-2481"];
            Assert.Equal(TruckStatus.waitingAtGate, t.status);
            Assert.True(t.checkedIn);
            var atGate = StepOf(Views.Tracking(g.s, g.s.shipments["SHP-78466"]), "arrived");
            // the time its panel says it arrived
            Assert.Equal(("At the gate", ClockString(t.gateInAt), StepState.done), (atGate.label, atGate.time, atGate.state));
            // its order, invoice and receipt were on record before it set off
            Assert.Equal(StepState.done, StepOf(Views.Tracking(g.s, g.s.shipments["SHP-78466"]), "recorded").state);
            // an outbound load at the site: loaded by its leave-by time and due at the customer, as its truck panel says
            var express = g.s.shipments["SHP-78450"];
            var clock = Describe.Clock(g.s, express);
            var v0 = Views.Tracking(g.s, express);
            Assert.Equal($"by {ClockString(Helpers.LeaveBy(express))}", StepOf(v0, "loaded").time);
            Assert.StartsWith(ClockString(Helpers.LeaveBy(express)), clock.text);
            Assert.Equal($"due {ClockString(express.deadline)}", StepOf(v0, "delivered").time);
            Assert.StartsWith(ClockString(express.deadline), clock.due);
            // picked already: processing and replenishment are behind it, done
            Assert.Equal(new[] { StepState.done, StepState.done, StepState.done }, new[] { "processed", "replenished", "picked" }.Map(k => StepOf(v0, k).state));
            g.Run(5 * min);
            Assert.True(StepOf(Views.Tracking(g.s, g.s.shipments["SHP-78466"]), "arrived").time == atGate.time, "five minutes on, the same");
            // turned away: no time to come, where the ETA was the time now
            Assert.True(g.cmd.DepartTruck("TRK-2481").ok);
            Assert.Equal(ShipmentStatus.cancelled, g.s.shipments["SHP-78466"].status);
            Assert.Equal("", StepOf(Views.Tracking(g.s, g.s.shipments["SHP-78466"]), "received").time);
            express.status = ShipmentStatus.cancelled;
            v0 = Views.Tracking(g.s, express);
            Assert.Equal(new[] { "", "" }, new[] { "loaded", "delivered" }.Map(k => StepOf(v0, k).time));
            // on its way, late: the ETA less the due time is the lateness the card gives, in clock minutes
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments.Find(x => x.type == ShipmentType.outbound && x.truckId != null && h.s.trucks[x.truckId] != null);
            var truck = h.s.trucks[sh.truckId];
            double MinuteOf(string x) => double.Parse(x.Substring(x.Length - 5, 2), CultureInfo.InvariantCulture) * 60 + double.Parse(x.Substring(x.Length - 2), CultureInfo.InvariantCulture);
            double LateBy(string detail) => double.Parse(Regex.Match(detail, @"(\d+) min late$").Groups[1].Value, CultureInfo.InvariantCulture);
            truck.status = TruckStatus.leaving;
            truck.statusSince = h.s.time;
            double b = Math.Floor(h.s.time / min) * min;
            sh.deadline = b + sh.transitTime + 2 * min + 1;
            var v = Views.Tracking(h.s, sh);
            Assert.Equal("Delayed", v.status);
            Assert.True(MinuteOf(StepOf(v, "delivered").time) - MinuteOf(ClockString(sh.deadline)) == LateBy(v.detail), $"{StepOf(v, "delivered").time}, {v.detail}");
            sh.status = ShipmentStatus.inTransit;
            sh.steps.transit = h.s.time;
            // due at hh:mm:10, there at hh:mm:50 eight clock minutes on (8 min 40 s): eight minutes late, not nine
            sh.deadline = b + 70 * min + 1;
            sh.deliverAt = b + 78 * min + 5;
            v = Views.Tracking(h.s, sh);
            Assert.Equal($"ETA {ClockString(sh.deliverAt)}", StepOf(v, "delivered").time);
            Assert.True(LateBy(v.detail) == 8, v.detail);
        }

        [Fact(DisplayName = "a pallet with no forklift free to pick it up says why instead of offering only the right-click", Skip = GAME + " (palletPickBlocked, palletPickActions)")]
        public void APalletWithNoForkliftFreeToPickItUpSaysWhyInsteadOfOfferingOnlyTheRightClick() { }

        [Fact(DisplayName = "a full cold room shows in the Overview status and under Needs attention, bad once frozen pallets are stuck")]
        public void AFullColdRoomShowsInTheOverviewStatusAndUnderNeedsAttentionBadOnceFrozenPalletsAreStuck()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            s.progress.level = 3;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.coldRoom).ok);
            var L = h.L();
            var cold = L.rackSlotIds.Filter(id => L.slots[id].zone == SlotZone.cold);
            Assert.Equal(16, cold.Count);
            foreach (var id in cold)
            {
                var pal = Factories.CreatePallet(s, "PEA-F", new PalletInSlot(id));
                s.slots[id].palletId = pal.id;
            }
            var w = Views.Summary(s);
            Assert.Equal(16, w.coldUsed);
            Assert.Equal(16, w.coldCapacity);
            Assert.True(w.utilization < 0.5, "the general racks are far from full");
            Assert.Equal("Cold room full", w.status);
            Assert.Equal(Tone.warn, w.statusTone);
            var item = Views.Bottlenecks(s).Find(b => b.id == "zone:cold");
            Assert.Equal(Tone.warn, item.tone);
            Assert.Equal("Cold room full", item.title);
            Assert.Matches(new Regex("16/16 positions taken"), item.detail);
            Assert.True(item.upgrade == null, "the cold room cannot be enlarged");
            // a frozen pallet stuck in a staging lane because its put-away has nowhere to go
            var stage = L.docks[0].stageSlots[0];
            var p = Factories.CreatePallet(s, "PEA-F", new PalletInSlot(stage));
            s.slots[stage].palletId = p.id;
            var task = Factories.CreateTask(s, TaskType.putaway, new EndpointSlot(stage), new EndpointStorage(), new TaskOpts { palletId = p.id });
            task.blockedReason = "Storage full";
            w = Views.Summary(s);
            Assert.Equal("Cold room full", w.status);
            Assert.Equal(Tone.bad, w.statusTone);
            item = Views.Bottlenecks(s).Find(b => b.id == "zone:cold");
            Assert.Equal(Tone.bad, item.tone);
            Assert.Matches(new Regex("1 frozen pallet waiting with nowhere to go"), item.detail);
            // the hazard cage is empty, so nothing is said about it
            Assert.Equal(0, w.hazardUsed);
            Assert.True(!Views.Bottlenecks(s).Any(b => b.id == "zone:hazard"));
        }

        [Fact(DisplayName = "the dock's Repair now button shows its price and waits while a repair would not bring the dock back sooner", Skip = GAME + " (dockActions)")]
        public void TheDocksRepairNowButtonShowsItsPriceAndWaitsWhileARepairWouldNotBringTheDockBackSooner() { }

        [Fact(DisplayName = "a forklift with nobody aboard is listed last for a pick-up, disabled, and cannot be sent to charge", Skip = GAME + " (forkliftsForPallet, palletPickActions, forkliftActions)")]
        public void AForkliftWithNobodyAboardIsListedLastForAPickUpDisabledAndCannotBeSentToCharge() { }

        [Fact(DisplayName = "a right-click on a slot or a truck whose pallet record is gone (a damaged save) opens a menu instead of throwing", Skip = STORE + "; buildContextMenu is in the Unity game assembly (Game/HudContextMenu.cs)")]
        public void ARightClickOnASlotOrATruckWhosePalletRecordIsGoneOpensAMenuInsteadOfThrowing() { }

        [Fact(DisplayName = "right-clicking the closed roof with a forklift selected says how to open it", Skip = STORE + "; buildContextMenu is in the Unity game assembly (Game/HudContextMenu.cs)")]
        public void RightClickingTheClosedRoofWithAForkliftSelectedSaysHowToOpenIt() { }

        [Fact(DisplayName = "an inbound truck at its door is turned away until a pallet is off, then sent away unfinished", Skip = GAME + " (truckActions)")]
        public void AnInboundTruckAtItsDoorIsTurnedAwayUntilAPalletIsOffThenSentAwayUnfinished() { }

        [Fact(DisplayName = "a damaged or miscounted pallet offers Repack and Recount at their prices, in its panel and its right-click menu", Skip = STORE + "; palletFixActions and buildContextMenu are in the Unity game assembly")]
        public void ADamagedOrMiscountedPalletOffersRepackAndRecountAtTheirPricesInItsPanelAndItsRightClickMenu() { }

        [Fact(DisplayName = "Repack and Recount stay on offer while the pallet is on the move, but not once its truck has left", Skip = GAME + " (palletFixActions, palletPickActions)")]
        public void RepackAndRecountStayOnOfferWhileThePalletIsOnTheMoveButNotOnceItsTruckHasLeft() { }

        [Fact(DisplayName = "picking a truck from a list or a link opens a collapsed operations panel at its details", Skip = STORE + " (useUiStore, selectAndFocus)")]
        public void PickingATruckFromAListOrALinkOpensACollapsedOperationsPanelAtItsDetails() { }

        [Fact(DisplayName = "the screen starts clean and each tab opens its own page, one at a time, until it is closed", Skip = STORE + " (useUiStore pages, shownPage)")]
        public void TheScreenStartsCleanAndEachTabOpensItsOwnPageOneAtATimeUntilItIsClosed() { }

        [Fact(DisplayName = "an outbound order counts down to when its truck must leave, and shows Delayed once that has passed, a road trip before the customer's deadline")]
        public void AnOutboundOrderCountsDownToWhenItsTruckMustLeaveAndShowsDelayedOnceThatHasPassedARoadTripBeforeTheCustomersDeadline()
        {
            var h = Create();
            Quiet(h.s);
            var id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "BX-M", pallets = 2, etaMinutes = 1 });
            var sh = h.s.shipments[id];
            double min = SIM_SECONDS_PER_GAME_MINUTE;
            bool Flagged() => Views.Bottlenecks(h.s).Any(b => b.id == "late");
            Assert.Equal(0, Views.KpisOf(h.s).late);
            // a minute before it must leave: the customer's deadline is the drive out of the yard and the road trip later
            sh.deadline = h.s.time + min + EXIT_ALLOWANCE + sh.transitTime;
            string due = $"{ClockString(sh.deadline)} · {FmtDuration(GameMinutes(sh.transitTime))} drive";
            var clock = Describe.Clock(h.s, sh);
            Assert.Equal(("Leave by", $"{ClockString(Helpers.LeaveBy(sh))} · 1 min left", due, false), (clock.label, clock.text, clock.due, clock.late));
            var view = Views.Tracking(h.s, sh);
            Assert.Equal("Order confirmed", view.status);
            Assert.NotEqual(Tone.bad, view.tone);
            Assert.True(view.detail.EndsWith($"leave by {ClockString(Helpers.LeaveBy(sh))} · 1 min left", StringComparison.Ordinal), view.detail);
            Assert.Equal(0, Views.KpisOf(h.s).late);
            Assert.False(Flagged());
            // two minutes on it is late leaving, though the customer's deadline is still more than the road trip away
            sh.deadline -= 2 * min;
            Assert.True(sh.deadline - h.s.time > sh.transitTime);
            clock = Describe.Clock(h.s, sh);
            Assert.Equal(("Leave by", $"{ClockString(Helpers.LeaveBy(sh))} · 1 min late", true), (clock.label, clock.text, clock.late));
            view = Views.Tracking(h.s, sh);
            Assert.Equal("Delayed", view.status);
            Assert.Equal(Tone.bad, view.tone);
            Assert.True(view.late);
            Assert.Equal(1, Views.KpisOf(h.s).late);
            Assert.True(Flagged(), "under Needs attention");
            // its truck pulling out now, after its leave-by, is allowed no more time to reach the road than that gave it: still Delayed
            var truck = h.s.trucks[sh.truckId];
            truck.status = TruckStatus.leaving;
            truck.statusSince = h.s.time;
            clock = Describe.Clock(h.s, sh);
            Assert.Equal(("Due at customer", $"{ClockString(sh.deadline)} · 1 min late", "", true), (clock.label, clock.text, clock.due, clock.late));
            view = Views.Tracking(h.s, sh);
            Assert.Equal("Delayed", view.status);
            // the tracking card says what it now counts down to, and no longer names the dock it left
            Assert.Equal($"due {ClockString(sh.deadline)} · 1 min late", view.detail);
            // one that pulled out a minute before its leave-by counts down to the delivery instead
            sh.deadline += 2 * min;
            clock = Describe.Clock(h.s, sh);
            Assert.Equal(("Due at customer", "", false), (clock.label, clock.due, clock.late));
            Assert.NotEqual("Delayed", Views.Tracking(h.s, sh).status);
            // and only turns Delayed once its drive out runs past the allowance
            h.s.time += EXIT_ALLOWANCE + 2 * min;
            Assert.True(Describe.Clock(h.s, sh).late);
            h.s.time -= EXIT_ALLOWANCE + 2 * min;
            // on the road to a delivery after the deadline: late at once, by as much as it will miss it
            sh.status = ShipmentStatus.inTransit;
            sh.deliverAt = sh.deadline + 4 * min;
            clock = Describe.Clock(h.s, sh);
            Assert.Equal(("Due at customer", $"{ClockString(sh.deadline)} · 4 min late", true), (clock.label, clock.text, clock.late));
            Assert.Equal("Delayed", Views.Tracking(h.s, sh).status);
        }

        [Fact(DisplayName = "a collection has no deadline: its clock row is never amber or red, open or done, and its tracking card says so")]
        public void ACollectionHasNoDeadlineItsClockRowIsNeverAmberOrRedOpenOrDoneAndItsTrackingCardSaysSo()
        {
            var h = Create();
            Quiet(h.s);
            var id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "BX-M", pallets = 2, etaMinutes = 1, collection = true, allowanceMinutes = COLLECTION.windowMinutes });
            var sh = h.s.shipments[id];
            // { label: 'Deadline', countdown: '', text: 'None: a collection', left: Infinity, late: false, due: '', eta: null }
            void None(ShipmentClock c, string message = null)
            {
                Assert.True(("Deadline", "", "None: a collection", double.PositiveInfinity, false, "", (double?)null) == (c.label, c.countdown, c.text, c.left, c.late, c.due, c.eta),
                    message ?? $"{c.label}, {c.countdown}, {c.text}, {Js.S(c.left)}, {c.late}, {c.due}, {c.eta}");
            }
            None(Describe.Clock(h.s, sh));
            Assert.True(Views.Tracking(h.s, sh).detail.EndsWith("no deadline", StringComparison.Ordinal), Views.Tracking(h.s, sh).detail);
            // long past its window, still no deadline to show
            h.s.time = sh.deadline + 60;
            None(Describe.Clock(h.s, sh));
            sh.status = ShipmentStatus.delivered;
            None(Describe.Clock(h.s, sh), "a delivered collection shows no time it was due");
        }

        [Fact(DisplayName = "a truck that has left the site still says how its trip ended, from its shipment")]
        public void ATruckThatHasLeftTheSiteStillSaysHowItsTripEndedFromItsShipment()
        {
            var h = Create();
            Quiet(h.s);
            // an order on the road to its customer, its truck gone from the yard
            var order = h.s.shipments["SHP-78431"];
            order.truckId = "TRK-9001";
            Assert.Equal(ShipmentStatus.inTransit, order.status);
            var road = Views.Trip(h.s, order.truckId);
            Assert.False(road.inbound);
            Assert.Equal(order.destination, road.to);
            Assert.Matches(new Regex("^On its way · due at "), road.outcome);
            order.status = ShipmentStatus.delivered;
            order.late = false;
            order.revenueEarned = 323;
            var done = Views.Trip(h.s, order.truckId);
            Assert.Equal("Delivered on time", done.outcome);
            Assert.Equal(Tone.good, done.tone);
            Assert.Equal(323, done.earned);
            order.late = true;
            order.steps.delivered = order.deadline + 12 * SIM_SECONDS_PER_GAME_MINUTE;
            Assert.Equal("Delivered 12 min late", Views.Trip(h.s, order.truckId).outcome);
            // a delivery refused at the gate, and a truck nothing is known about any more
            var t = h.s.trucks["TRK-2481"];
            var sh = h.s.shipments[t.shipmentId];
            sh.status = ShipmentStatus.cancelled;
            h.s.trucks.Remove(t.id);
            var refused = Views.Trip(h.s, t.id);
            Assert.True(refused.inbound);
            Assert.Equal(sh.origin, refused.from);
            Assert.Equal("Turned away at the gate", refused.outcome);
            Assert.Equal(Tone.bad, refused.tone);
            Assert.Null(Views.Trip(h.s, "TRK-0000"));
        }
    }
}
