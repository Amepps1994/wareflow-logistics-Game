using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay7
{
    /// <summary>
    /// An express door (round 7, Config.EXPRESS_DOOR, Systems/ExpressDoor): the yard autopilot gives it to express and rush
    /// orders and prioritised trucks first, to others last and not at all while one is due; their orders are staged at it.
    /// </summary>
    public class ExpressDoorTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static (Ported.SimHarness h, Contract c) Game()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            return (h, h.s.contracts.active.Values.First());
        }

        static Shipment Order(Ported.SimHarness h, Contract c, Priority p, double etaMinutes) =>
            h.s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = p, pallets = 2, etaMinutes = etaMinutes })];

        [Fact(DisplayName = "only a door that loads orders can be an express door")]
        public void Eligible()
        {
            var (h, _) = Game();
            var d = h.s.docks.Values.First(x => x.conveyor == null);
            Assert.True(h.cmd.SetDockMode(d.id, DockMode.inbound).ok);
            Assert.Contains("only receives", h.cmd.SetExpressDoor(d.id, true).message);
            Assert.True(h.cmd.SetDockMode(d.id, DockMode.outbound).ok);
            Assert.True(h.cmd.SetExpressDoor(d.id, true).ok);
            Assert.True(d.express);
            Assert.True(ExpressDoor.Kept(d));
            // a door turned to receiving is no longer kept, whatever its flag says
            h.cmd.SetDockMode(d.id, DockMode.inbound);
            Assert.False(ExpressDoor.Kept(d));
            Assert.Null(Gameplay7Views.Express(h.s, d));
            h.cmd.SetDockMode(d.id, DockMode.any);
            Assert.True(h.cmd.SetExpressDoor(d.id, false).ok);
            Assert.Null(d.express);
        }

        [Fact(DisplayName = "the doors offered: an urgent truck's express door first; another truck's last, and none while an urgent one is due")]
        public void Fits()
        {
            var (h, c) = Game();
            var docks = h.s.docks.Values.Where(x => ExpressDoor.Eligible(x)).ToList();
            Assert.True(docks.Count >= 2);
            var express = docks[0];
            var standard = Order(h, c, Priority.standard, 5);
            var t = h.s.trucks[standard.truckId];
            // no express door: the list as it came, the same list
            var list = new List<Dock>(docks);
            Assert.Same(list, ExpressDoor.Fits(h.s, list, t));
            h.cmd.SetExpressDoor(express.id, true);
            var fits = ExpressDoor.Fits(h.s, new List<Dock>(docks), t);
            Assert.Equal(express, fits.Last());
            Assert.False(ExpressDoor.UrgentDue(h.s));
            var rush = Order(h, c, Priority.express, 30);
            Assert.True(ExpressDoor.UrgentDue(h.s));
            Assert.DoesNotContain(express, ExpressDoor.Fits(h.s, new List<Dock>(docks), t));
            Assert.Equal(express, ExpressDoor.Fits(h.s, new List<Dock>(docks), h.s.trucks[rush.truckId])[0]);
            // a truck the player prioritised counts as one
            t.priority = true;
            Assert.Equal(express, ExpressDoor.Fits(h.s, new List<Dock>(docks), t)[0]);
            // a queue of EXPRESS_DOOR.openToQueue trucks waiting for a door opens it to any truck (still last)
            t.priority = false;
            var queued = Enumerable.Range(0, EXPRESS_DOOR.openToQueue).Select(i => h.s.trucks[Order(h, c, Priority.standard, 5).truckId]).ToList();
            foreach (var q in queued) { q.status = TruckStatus.queued; q.assignedDock = null; }
            Assert.Equal(express, ExpressDoor.Fits(h.s, new List<Dock>(docks), t).Last());
            foreach (var q in queued) q.status = TruckStatus.scheduled;
            // an express truck due beyond the look-ahead does not keep it yet
            h.s.trucks[rush.truckId].eta = h.s.time + (EXPRESS_DOOR.lookaheadMinutes + 20) * MIN;
            t.priority = false;
            Assert.False(ExpressDoor.UrgentDue(h.s));
        }

        [Fact(DisplayName = "an express order is staged at the express door, a standard one elsewhere")]
        public void Staged()
        {
            var (h, c) = Game();
            var express = h.s.docks.Values.Where(x => ExpressDoor.Eligible(x)).OrderByDescending(x => x.number).First();
            h.cmd.SetExpressDoor(express.id, true);
            var e = Order(h, c, Priority.express, 30);
            var st = Order(h, c, Priority.standard, 30);
            Assert.Equal(express.id, e.plannedDock);
            Assert.NotEqual(express.id, st.plannedDock);
        }

        [Fact(DisplayName = "played: standard trucks are kept off the express door while an express one is due, and it gets that door")]
        public void Played()
        {
            var (h, c) = Game();
            h.s.settings.autopilot = true;
            // a door with nothing at it or booked for it (the opening's trucks hold the others)
            var express = h.s.docks.Values.Where(x => ExpressDoor.Eligible(x) && x.truckId == null && x.queue.Count == 0).OrderBy(x => x.number).Last();
            h.cmd.SetExpressDoor(express.id, true);
            // (two standard trucks: fewer than EXPRESS_DOOR.openToQueue ever wait, so the door stays kept)
            var standards = Enumerable.Range(0, 2).Select(i => Order(h, c, Priority.standard, 2 + i)).ToList();
            var e = Order(h, c, Priority.express, 20);
            var et = h.s.trucks[e.truckId];
            // every truck the express door was given, with the yard's queue then; and the express door when the express truck got its door
            var given = new List<(string truck, int queue)>();
            string last = null;
            bool keptFree = false;
            h.Run(90 * MIN, () =>
            {
                var d = h.s.docks[express.id];
                if (d.truckId != null && d.truckId != last) given.Add((d.truckId, ExpressDoor.Queue(h.s)));
                last = d.truckId;
                if (et.assignedDock == null) keptFree = d.truckId == null;
                return et.assignedDock != null;
            });
            Assert.NotNull(et.assignedDock);
            // a truck other than an urgent one had the express door only with the yard backed up
            foreach (var (truck, queue) in given)
                if (truck != et.id && !ExpressDoor.Urgent(h.s, h.s.trucks[truck] ?? et)) Assert.True(queue >= EXPRESS_DOOR.openToQueue - 1, $"{truck} given the express door with {queue} waiting");
            // and the express truck took it whenever it stood free
            if (keptFree) Assert.Equal(express.id, et.assignedDock);
        }

        [Fact(DisplayName = "a site needs three doors that load orders to keep one for express")]
        public void ThreeDoors()
        {
            var (h, _) = Game();
            var docks = h.s.docks.Values.Where(ExpressDoor.Eligible).ToList();
            Assert.True(docks.Count >= EXPRESS_DOOR.minDoors);
            // all but two to receiving only
            foreach (var d in docks.Skip(2)) h.cmd.SetDockMode(d.id, DockMode.inbound);
            Assert.Equal(2, ExpressDoor.OrderDoors(h.s));
            var r = h.cmd.SetExpressDoor(docks[0].id, true);
            Assert.False(r.ok);
            Assert.Contains("takes 3 or more", r.message);
            var v = Gameplay7Views.Express(h.s, docks[0]);
            Assert.False(v.can);
            Assert.Contains("needs 3", v.text);
        }

        [Fact(DisplayName = "saved and loaded, an express door stays one; a game without one saves no such field")]
        public void Saved()
        {
            var (h, _) = Game();
            Assert.DoesNotContain("\"express\":", SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            var d = h.s.docks.Values.First(x => ExpressDoor.Eligible(x));
            h.cmd.SetExpressDoor(d.id, true);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.True(back.state.docks[d.id].express);
        }
    }
}
