using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using WareFlow.Sim.Tests.Ported;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Fixes9
{
    /// <summary>
    /// The gate line is single file. Before 2.9 a delivery came to the gate whatever the yard held, and with every staging
    /// bay and inbound door taken it stood there "Staging is full: waiting at the gate" while the collections behind it,
    /// whose loading frees the holding rows the deliveries wait on, stood on the public road, across the way out of the
    /// trucks leaving. At the parcel hub, its holding rows full, nothing moved again (the Regional DC's flagship challenge
    /// locked up so). Now a delivery the yard has no place for waits at the truck stop off the map.
    /// </summary>
    public class TruckStopTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>
        /// The Regional DC as the flagship challenge opens it, with nothing booked but what the test books (the opening
        /// trucks put off), `parked` staging bays holding a delivery on hold and the four inbound doors shut.
        /// </summary>
        static (SimHarness h, List<Dock> inbound) Yard(int parked)
        {
            var s = ChallengeSystem.Create(Challenges.ALL.First(c => c.id == "flagship"), 99);
            var h = new SimHarness(new Simulation(s));
            Quiet(s);
            foreach (var t in s.trucks.Values.Where(t => !t.spawned)) t.spawnAt = s.time + 1e6;
            for (int i = 0; i < parked; i++) Park(h, i);
            var inbound = s.docks.Values.Where(d => d.mode == DockMode.inbound).ToList();
            Assert.Equal(4, inbound.Count);
            foreach (var d in inbound)
            {
                Assert.Null(d.truckId);
                d.status = DockStatus.offline;
            }
            return (h, inbound);
        }

        /// <summary>A delivery on hold in staging bay `stall` (parked there by hand: checked in, its load still on it).</summary>
        static Truck Park(SimHarness h, int stall)
        {
            var s = h.s;
            var sh = s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { sku = "BX-M", pallets = 4, etaMinutes = 600 })];
            var t = s.trucks[sh.truckId];
            t.spawned = true;
            t.pts = TruckRoutes.StallChain(Helpers.SpecOf(t), stall);
            t.prevPts = new List<Vec2>(t.pts);
            t.motion = null;
            t.speed = 0;
            t.stall = stall;
            s.stalls[stall] = t.id;
            t.goal = new TruckGoalStall(stall);
            t.checkedIn = true;
            t.gateInAt = s.time;
            t.hold = true;
            TruckSystem.SetTruckStatus(t, TruckStatus.queued, s.time);
            sh.status = ShipmentStatus.arriving;
            return t;
        }

        static Truck Delivery(SimHarness h) => h.s.trucks[h.s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { sku = "BX-M", pallets = 6, etaMinutes = 1 })].truckId];

        static bool PastTheGate(Truck t) =>
            t != null && (t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting);

        [Fact(DisplayName = "a delivery the yard has no place for waits at the truck stop off the map, and the collection due after it still gets to its door")]
        public void DeliveryWaitsAtTheTruckStop()
        {
            var (h, inbound) = Yard(6);
            var s = h.s;
            // a delivery due now, and a collection due a few minutes after it
            var delivery = Delivery(h);
            var collection = s.trucks[s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "BX-M", pallets = 2, etaMinutes = 6 })].truckId];
            Assert.True(delivery.spawnAt <= collection.spawnAt, "the delivery is due first");
            Assert.True(h.Run(40 * MIN, () => PastTheGate(s.trucks[collection.id])), $"the collection got past the gate to a door ({s.trucks[collection.id]?.status}: {s.trucks[collection.id]?.note})");
            // the delivery never came onto the map: it waits at the truck stop, its time booked as a dock shortage
            Assert.False(delivery.spawned, $"the delivery stayed off the map ({delivery.status}: {delivery.note})");
            Assert.True(TruckSystem.AtTruckStop(s, delivery));
            Assert.Equal(TruckSystem.TRUCK_STOP_NOTE, Describe.TruckActivity(s, delivery));
            Assert.Equal("Truck stop", Views.TruckRows(s).First(r => r.id == delivery.id).where);
            Assert.True((s.shipments[delivery.shipmentId].delays?.Get(DelayCause.dock) ?? 0) > 0, "its wait is booked as a dock shortage");
            Assert.NotEqual(delivery.id, s.gate.entryTruck);
            // a door opens: in it comes, and backs onto it
            inbound[0].status = DockStatus.available;
            Assert.True(h.Run(30 * MIN, () => s.trucks[delivery.id]?.assignedDock == inbound[0].id && PastTheGate(s.trucks[delivery.id])),
                $"the delivery came in to the door that opened ({s.trucks[delivery.id]?.status}: {s.trucks[delivery.id]?.note})");
            Assert.False(TruckSystem.AtTruckStop(s, delivery));
            Assert.Empty(Invariants.CheckInvariants(s));
        }

        [Fact(DisplayName = "the truck stop holds back only the deliveries the yard has no place for: with one staging bay left, one comes in")]
        public void OneBayOneDelivery()
        {
            var (h, _) = Yard(5);
            var s = h.s;
            var first = Delivery(h);
            var second = Delivery(h);
            Assert.True(h.Run(20 * MIN, () => first.status == TruckStatus.queued && first.stall == 5 && first.motion == null),
                $"the first went to the last staging bay ({first.status}: {first.note})");
            Assert.False(second.spawned, "the second waits at the truck stop");
            Assert.True(TruckSystem.AtTruckStop(s, second));
        }
    }
}
