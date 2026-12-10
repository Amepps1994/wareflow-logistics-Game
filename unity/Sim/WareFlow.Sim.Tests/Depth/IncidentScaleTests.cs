using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// Incident cards that scale with the site (the 2.3 plan, phase 2 item 4): every site as it opens plays the cards as
    /// before; a site whose clients book more work gets bigger rush orders and surges and dearer repairs, reroutes,
    /// recounts and repacks, so paying is no longer always right late in a career.
    /// </summary>
    public class IncidentScaleTests
    {
        /// <summary>Give the site's opening clients this many times their bookings.</summary>
        static void Grow(GameState s, double times)
        {
            foreach (var c in s.contracts.active.Values)
            {
                c.terms.inPerDay *= times;
                c.terms.outPerDay *= times;
            }
        }

        [Fact(DisplayName = "every site as it opens plays the cards at their old sizes and prices")]
        public void OpeningSitesPlayAsBefore()
        {
            foreach (var unit in new[] { false, true })
            {
                var s = InitialState.CreateInitialState(new NewGameOptions { seed = 20481, unit = unit });
                Assert.Equal(1, EventSystem.IncidentScale(s));
                Assert.Equal(DOCK_REPAIR.cost, EventSystem.DockRepairCost(s));
                Assert.Equal(FORKLIFT_REPAIR.cost, EventSystem.ForkliftRepairCost(s));
                Assert.Equal(INCIDENT.rerouteCost, EventSystem.RerouteCost(s));
                Assert.Equal(ECONOMY.recountCost, EventSystem.RecountCost(s));
                Assert.Equal(ECONOMY.repackCost, EventSystem.RepackCost(s));
            }
            var progress = InitialState.EmptyState(31).progress;
            progress.level = 4;
            foreach (var id in new[] { "riverside", "eastport", "regional" })
            {
                var site = InitialState.CreateSiteState(id, new SiteOpening { seed = 31, time = 0, tick = 0, day = 1, cash = 60000, reputation = 72, progress = progress });
                Assert.True(Daily.BookedShipments(new[] { site }) <= INCIDENT.reference, id);
                Assert.Equal(1, EventSystem.IncidentScale(site));
            }
        }

        [Fact(DisplayName = "a busier site's prices grow with its clients' bookings, to the nearest $50 ($10 under $250), up to 1.5 times while its rush orders and surges grow on")]
        public void PricesGrowWithTheBookings()
        {
            var h = Create();
            double booked = Daily.BookedShipments(new[] { h.s });
            Grow(h.s, 1.2 * INCIDENT.reference / booked);
            Assert.Equal(1.2, EventSystem.IncidentScale(h.s), 2);
            Assert.Equal(350, EventSystem.DockRepairCost(h.s));
            Assert.Equal(300, EventSystem.ForkliftRepairCost(h.s));
            Assert.Equal(180, EventSystem.RerouteCost(h.s));
            Assert.Equal(70, EventSystem.RecountCost(h.s));
            Assert.Equal(180, EventSystem.RepackCost(h.s));
            // twice the reference work: the cards' counts grow on, their prices stop at INCIDENT.maxPriceScale (audit 2.10)
            Grow(h.s, 2 / 1.2);
            Assert.Equal(2, EventSystem.IncidentScale(h.s), 2);
            Assert.Equal(450, EventSystem.DockRepairCost(h.s));
            Assert.Equal(400, EventSystem.ForkliftRepairCost(h.s));
            Assert.Equal(230, EventSystem.RerouteCost(h.s));
            Assert.Equal(90, EventSystem.RecountCost(h.s));
            Assert.Equal(230, EventSystem.RepackCost(h.s));
            Grow(h.s, 10);
            Assert.Equal(INCIDENT.maxScale, EventSystem.IncidentScale(h.s));
            Assert.Equal(450, EventSystem.DockRepairCost(h.s));
        }

        [Fact(DisplayName = "a busier site's dock fault card states the bigger price, and repairing pays what the card stated")]
        public void TheCardStatesThePriceAndPaysIt()
        {
            var h = Create();
            Quiet(h.s);
            double booked = Daily.BookedShipments(new[] { h.s });
            Grow(h.s, 1.5 * INCIDENT.reference / booked);
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.dockFault);
            Assert.NotNull(ev);
            var repair = ev.options.First(o => o.id == "repair");
            Assert.Equal(450, repair.cost);
            Assert.Equal("Repair now · $450", repair.label);
            // the site grows again before the player answers: the card's price stands
            Grow(h.s, 1.2);
            double cash = h.s.economy.cash;
            Assert.True(EventSystem.ResolveEvent(h.Ctx(), ev.id, "repair"));
            Assert.Equal(cash - 450, h.s.economy.cash);
        }

        [Fact(DisplayName = "a busier site's rush orders and surges are bigger, as far as the stock goes")]
        public void RushOrdersAndSurgesGrow()
        {
            // the same random draw on a site as it opens and on one at twice the reference work
            GameEvent Rush(double times)
            {
                var h = Create();
                Quiet(h.s);
                FillRacks(h, "BX-M");
                // one product with plenty in stock, so the stock never caps the order
                h.s.activeSkus = new List<string> { "BX-M" };
                if (times > 1) Grow(h.s, times * INCIDENT.reference / Daily.BookedShipments(new[] { h.s }));
                return EventSystem.TriggerEvent(h.Ctx(), EventKind.rushOrder);
            }
            var small = Rush(1);
            var big = Rush(2);
            Assert.NotNull(small);
            Assert.NotNull(big);
            Assert.InRange((int)small.data.units.Value, 2, 4);
            Assert.Equal(small.data.units.Value * 2, big.data.units.Value);
            Assert.Contains($"{big.data.units} pallets", big.message);

            GameEvent Surge(double times)
            {
                var h = Create();
                Quiet(h.s);
                if (times > 1) Grow(h.s, times * INCIDENT.reference / Daily.BookedShipments(new[] { h.s }));
                return EventSystem.TriggerEvent(h.Ctx(), EventKind.peakSurge);
            }
            var a = Surge(1);
            var b = Surge(2);
            Assert.InRange((int)a.data.units.Value, 2, 3);
            Assert.Equal(a.data.units.Value * 2, b.data.units.Value);
        }

        [Fact(DisplayName = "a repack or recount ordered from a pallet's panel at a busier site costs the site's price")]
        public void PanelOrdersPayTheSitesPrice()
        {
            var h = Create();
            Quiet(h.s);
            var pallets = FillRacks(h, "BX-M");
            Grow(h.s, 2 * INCIDENT.reference / Daily.BookedShipments(new[] { h.s }));
            var p = pallets[0];
            p.damaged = true;
            double cash = h.s.economy.cash;
            Assert.True(h.cmd.RepackPallet(p.id).ok);
            Assert.Equal(cash - EventSystem.RepackCost(h.s), h.s.economy.cash);
            Assert.Equal(230, cash - h.s.economy.cash);
        }
    }
}
