using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using WareFlow.Sim.Tests.Ported;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// The parcel hub's chute stall (found in 2.9.0: both of the Regional DC's remaining game overs, The Big One seed 123 and
    /// the flagship seed 11 with the round 7 player). Goods only a special room takes (the hazard cage's four positions, the
    /// cold room's) came off their trucks onto the belt whatever that room held: a reorder level or an expedited reorder
    /// booked a set number of pallets past the room's cap (a client's routine delivery was kept within it). Once the room was
    /// full they stood scanned in the chutes, and a sorter whose train they led pushed nothing at all, so the chutes filled,
    /// the line backed up to every inbound door and the yard stood still. Now the booking keeps within the room, the dock
    /// crew keeps on the truck what the room has no position for (the truck says so), and a sorter leaves such a cage at the
    /// bank and pushes the others.
    /// </summary>
    public class SpecialRoomTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const string HAZ = "SLV-H";

        /// <summary>The Regional DC as The Big One opens it, with nothing booked but what the test books (the opening trucks put off).</summary>
        static SimHarness Hub()
        {
            var s = ChallengeSystem.Create(Challenges.ALL.First(c => c.id == "the-big-one"), 123);
            var h = new SimHarness(new Simulation(s));
            Quiet(s);
            foreach (var t in s.trucks.Values.Where(t => !t.spawned)) t.spawnAt = s.time + 1e6;
            Assert.True(h.L().hub);
            Assert.Contains(HAZ, s.activeSkus);
            return h;
        }

        static List<string> CagePositions(SimHarness h) => h.L().rackSlotIds.Where(id => h.L().slots[id].zone == SlotZone.hazard).ToList();

        /// <summary>Hazard goods off their trucks or on the way here, not yet in the hazard cage.</summary>
        static int HazardOnTheWay(GameState s, SiteLayout L) =>
            s.pallets.Values.Count(p => Products.Product(p.sku).storage == StorageType.hazard && !(p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack) &&
                !(p.shipmentId != null && s.shipments[p.shipmentId]?.type == ShipmentType.outbound));

        /// <summary>Fill the hazard cage with drums of solvent, leaving `free` positions.</summary>
        static void FillCage(SimHarness h, int free)
        {
            var s = h.s;
            foreach (var id in CagePositions(h).Where(id => Helpers.SlotFree(s, id)).Skip(free).ToList())
                s.slots[id].palletId = Factories.CreatePallet(s, HAZ, new PalletInSlot(id)).id;
        }

        static void ClearCage(SimHarness h)
        {
            var s = h.s;
            foreach (var id in CagePositions(h).Where(x => s.slots[x].palletId != null).ToList())
            {
                s.pallets.Remove(s.slots[id].palletId);
                s.slots[id].palletId = null;
            }
        }

        static void EmptyCagePosition(SimHarness h)
        {
            var s = h.s;
            var id = CagePositions(h).First(x => s.slots[x].palletId != null);
            s.pallets.Remove(s.slots[id].palletId);
            s.slots[id].palletId = null;
        }

        static int InChutes(SimHarness h, string sku) => h.L().sortSlotIds.Count(id => h.s.slots[id].palletId is string pid && h.s.pallets[pid]?.sku == sku);

        [Fact(DisplayName = "a reorder level brings no more hazard goods than the hazard cage has room for: one position free, one drum")]
        public void ReorderKeptWithinTheRoom()
        {
            var h = Hub();
            var s = h.s;
            var L = h.L();
            Assert.Equal(0, HazardOnTheWay(s, L));
            Assert.Null(Helpers.InboundFor(s, HAZ));
            Assert.Equal(4, CagePositions(h).Count);
            FillCage(h, 1);
            // a level of four: fewer than that free, so a delivery is booked (a whole load before, whatever the cage held)
            Assert.True(h.cmd.SetReorderLevel(HAZ, 4).ok);
            Assert.True(h.Run(30 * MIN, () => Helpers.InboundFor(s, HAZ) != null), "a delivery was booked");
            var sh = Helpers.InboundFor(s, HAZ);
            Assert.Equal(1, sh.totalPallets);
            Assert.Empty(Invariants.CheckInvariants(s));
        }

        [Fact(DisplayName = "with the hazard cage full a reorder level books nothing and says why, and the expedited reorder is refused unpaid")]
        public void FullCageReorderRefused()
        {
            var h = Hub();
            var s = h.s;
            FillCage(h, 0);
            Assert.Equal("the hazard cage is full", ReorderLevels.Refusal(s, HAZ));
            double cash = s.economy.cash;
            var r = h.cmd.ReorderSku(HAZ);
            Assert.False(r.ok, r.message);
            Assert.StartsWith("The hazard cage is full", r.message);
            Assert.Equal(cash, s.economy.cash);
            Assert.Null(Helpers.InboundFor(s, HAZ));
            // one position frees: the expedited reorder brings one drum
            EmptyCagePosition(h);
            Assert.Null(ReorderLevels.Refusal(s, HAZ));
            Assert.True(h.cmd.ReorderSku(HAZ).ok);
            Assert.Equal(1, Helpers.InboundFor(s, HAZ).totalPallets);
        }

        [Fact(DisplayName = "the dock crew keeps on the truck the drums the hazard cage has no position for: none stands in the chutes, and they come off as positions free")]
        public void CrewHoldsWhatTheRoomCannotTake()
        {
            var h = Hub();
            var s = h.s;
            var L = h.L();
            // a delivery of four drums booked into an empty cage...
            ClearCage(h);
            string shId = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.BookingForSku(s, HAZ), sku = HAZ, pallets = 4, etaMinutes = 1 });
            var t = s.trucks[s.shipments[shId].truckId];
            Assert.Equal(4, t.cargo.Count);
            // ...finds three of its positions taken when it comes (stock put back there meanwhile)
            FillCage(h, 1);
            Assert.True(h.Run(90 * MIN, () => t.assignedDock != null && s.docks[t.assignedDock]?.conveyor == DockConveyor.fitted && t.cargo.Count < 4 && t.status == TruckStatus.waiting && s.time - t.statusSince > 10 * MIN),
                $"the delivery docked at an inbound door, unloaded what the cage has room for and waits ({t.status}: {t.note}, {t.cargo.Count} aboard)");
            Assert.Equal(3, t.cargo.Count);
            Assert.Equal(DelayCause.storage, t.waitCause);
            Assert.StartsWith("The hazard cage is full", t.note);
            Assert.True(h.Run(20 * MIN, () => InChutes(h, HAZ) == 0 && !ConveyorSystem.OnConveyors(s).Any()), "the one that came off went on to the cage");
            Assert.Equal(3, t.cargo.Count);
            Assert.All(CagePositions(h), id => Assert.Equal(HAZ, s.pallets[s.slots[id].palletId].sku));
            // orders take two out of the cage: two more come off, and the third waits
            EmptyCagePosition(h);
            EmptyCagePosition(h);
            Assert.True(h.Run(60 * MIN, () => t.cargo.Count == 1 && InChutes(h, HAZ) == 0 && !ConveyorSystem.OnConveyors(s).Any()), $"two more came off and went into the cage ({t.cargo.Count} aboard)");
            Assert.False(h.Run(10 * MIN, () => t.cargo.Count < 1), "the last stays aboard");
            // the last position frees: the truck empties and leaves
            EmptyCagePosition(h);
            Assert.True(h.Run(60 * MIN, () => s.trucks[t.id] == null || t.cargo.Count == 0), "the last drum came off");
            Assert.Equal(0, InChutes(h, HAZ));
            Assert.Empty(Invariants.CheckInvariants(s));
        }

        [Fact(DisplayName = "a scanned cage whose hazard cage is full never holds up the sorters: the general cages at the bank go on to the holding rows")]
        public void SortersPushPastAFullRoom()
        {
            var h = Hub();
            var s = h.s;
            var L = h.L();
            var net = ConveyorSystem.SiteConveyor(s, L);
            Assert.True(net.HasLoop);
            FillCage(h, 0);
            // scanned drums stand in every chute but the last three along the line
            var chutes = L.sortSlotIds.OrderBy(id => net.chutes[id]).ToList();
            var drums = new List<string>();
            foreach (var id in chutes.Take(chutes.Count - 3))
            {
                var p = Factories.CreatePallet(s, HAZ, new PalletInSlot(id));
                p.sorted = true;
                s.slots[id].palletId = p.id;
                drums.Add(p.id);
            }
            // each door's crew puts a carton cage on its boom whenever the end is clear (forty on the line at most), for two hours
            int fed = 0;
            int Stored() => L.rackSlotIds.Count(id => L.slots[id].zone == SlotZone.general && s.slots[id].palletId is string pid && s.pallets[pid]?.sku == "BX-M");
            bool Feed()
            {
                foreach (var dockId in net.docks)
                {
                    string feeder = net.feeder[dockId];
                    if (ConveyorSystem.OnConveyors(s).Any(p => p.loc is PalletOnConveyor c && c.seg == feeder && c.s < Conveyors.CONVEYOR.gap)) continue;
                    if (ConveyorSystem.OnConveyors(s).Count >= 40) continue;
                    Factories.CreatePallet(s, "BX-M", new PalletOnConveyor { dockId = dockId, seg = feeder, s = 0, ps = 0, lane = null, held = 0 });
                    fed++;
                }
                return false;
            }
            h.Run(60 * MIN, Feed);
            int firstHour = Stored();
            h.Run(60 * MIN, Feed);
            int secondHour = Stored() - firstHour;
            // three chutes keep the carton cages moving, hour after hour (before, a sorter whose train a drum led pushed
            // nothing: eleven cages in two hours)
            Assert.True(firstHour >= 15 && secondHour >= 15, $"the sorters kept pushing carton cages to the holding rows ({firstHour} in the first hour, {secondHour} in the second, of {fed} fed)");
            // the drums are still there, scanned, in their chutes: none dropped, none in a general row
            Assert.All(drums, id => Assert.True(s.pallets[id]?.loc is PalletInSlot ps && L.slots[ps.slotId].kind == SlotKind.sort && s.pallets[id].sorted == true, $"{id} waits at the bank"));
            Assert.Empty(Invariants.CheckInvariants(s));
        }
    }
}
