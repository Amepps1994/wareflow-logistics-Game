using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay8
{
    /// <summary>
    /// Spot work (round 8, Config.SPOT, Systems/SpotWork): one-off jobs offered while it is on, hashed from the seed and the
    /// slot, taken or turned down, booked and paid as the work is done.
    /// </summary>
    public class SpotWorkTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>Run until an offer of this kind is open (spot work on), and return it.</summary>
        static SpotOffer WaitFor(Ported.SimHarness h, SpotKind kind, double hours = 30)
        {
            SpotOffer found = null;
            h.Run(hours * 60 / Format.GameMinutes(1), () =>
            {
                AutoResolve(h);
                found = h.s.spot.offers.FirstOrDefault(o => o.kind == kind);
                // turn the others down so the slots keep coming
                foreach (var o in h.s.spot.offers.Where(o => o.kind != kind).ToList()) h.cmd.DeclineSpot(o.id);
                return found != null;
            });
            Assert.NotNull(found);
            return found;
        }

        [Fact(DisplayName = "off (as built): no book, nothing offered, and switching off a career that never had it on makes none")]
        public void Off()
        {
            var h = Create();
            h.Run(3 * 60 / Format.GameMinutes(1));
            Assert.Null(h.s.spot);
            Assert.True(h.cmd.SetSpotWork(false).ok);
            Assert.Null(h.s.spot);
            Assert.DoesNotContain("\"spot\"", SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
        }

        [Fact(DisplayName = "offers alone change nothing in the yard: the same draws, trucks and shipments as with spot work off")]
        public void OffersAlone()
        {
            var a = Create();
            var b = Create();
            Assert.True(b.cmd.SetSpotWork(true).ok);
            for (int i = 0; i < 12; i++)
            {
                a.Run(60 * 60 / Format.GameMinutes(1) / 2);
                b.Run(60 * 60 / Format.GameMinutes(1) / 2);
                AutoResolve(a);
                AutoResolve(b);
            }
            Assert.True(b.s.spot.slot > 0);
            Assert.Equal(a.s.rng, b.s.rng);
            Assert.Equal(Fingerprint(a.s.trucks), Fingerprint(b.s.trucks));
            Assert.Equal(Fingerprint(a.s.shipments), Fingerprint(b.s.shipments));
        }

        [Fact(DisplayName = "the same seed brings the same offers, at most three open, each closing at its time")]
        public void Hashed()
        {
            var a = Create();
            var b = Create();
            a.cmd.SetSpotWork(true);
            b.cmd.SetSpotWork(true);
            var seen = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 40; i++)
            {
                a.Run(30 * 60 / Format.GameMinutes(1) / 30);
                b.Run(30 * 60 / Format.GameMinutes(1) / 30);
                Assert.Equal(Fingerprint(a.s.spot.offers), Fingerprint(b.s.spot.offers));
                Assert.True(a.s.spot.offers.Count <= SPOT.maxOpen);
                // (closed offers go at the next look, once a sim second)
                Assert.All(a.s.spot.offers, o => Assert.True(o.closesAt > a.s.time - 1.5));
                seen.AddRange(a.s.spot.offers.Select(o => o.id));
            }
            Assert.NotEmpty(seen.Distinct());
        }

        [Fact(DisplayName = "an urgent order: an express order of the client's for the offer's pallets and pay, its truck due at the offer's time, the draws untouched")]
        public void Urgent()
        {
            var h = Create();
            h.cmd.SetSpotWork(true);
            var o = WaitFor(h, SpotKind.urgent);
            int rng = h.s.rng;
            int orders = h.s.shipments.Count;
            Assert.True(h.cmd.AcceptSpot(o.id).ok);
            Assert.Equal(rng, h.s.rng);
            Assert.Equal(orders + 1, h.s.shipments.Count);
            var j = h.s.spot.jobs.Single();
            var sh = h.s.shipments[j.outId];
            Assert.Equal(Priority.express, sh.priority);
            Assert.Equal(o.pay, sh.revenue);
            Assert.Equal(o.contractId, sh.contractId);
            Assert.Equal(o.pallets, sh.totalPallets);
            Assert.Equal(j.id, sh.spot);
            Assert.Equal(o.inAt, h.s.trucks[sh.truckId].eta, 3);
            Assert.True(sh.released);
            Assert.DoesNotContain(h.s.spot.offers, x => x.id == o.id);
            Assert.Equal(1, h.s.spot.taken);
        }

        [Fact(DisplayName = "a through load: its delivery at its time, its order booked the lead before it is due, both paid, the job done")]
        public void Through()
        {
            var h = Create();
            h.cmd.SetSpotWork(true);
            var o = WaitFor(h, SpotKind.through);
            Assert.DoesNotContain(o.sku, h.s.activeSkus);
            Assert.True(h.cmd.AcceptSpot(o.id).ok);
            var j = h.s.spot.jobs.Single();
            var shIn = h.s.shipments[j.inId];
            Assert.Equal(ShipmentType.inbound, shIn.type);
            Assert.Equal(o.payIn, shIn.revenue);
            Assert.Equal(o.inAt, shIn.eta, 3);
            Assert.Equal(o.pallets, h.s.trucks[shIn.truckId].cargo.Count);
            Assert.Null(j.outId);
            h.Run(Format.SimSecondsFromGameMinutes(Format.GameMinutes(j.outAt - h.s.time) - SPOT.leadMinutes) + 3, () => { AutoResolve(h); return j.outId != null; });
            Assert.NotNull(j.outId);
            Assert.True(j.outAt - h.s.time <= SPOT.leadMinutes * MIN + 2);
            var shOut = h.s.shipments[j.outId];
            Assert.Equal(o.payOut, shOut.revenue);
            Assert.Equal(o.destination, shOut.destination);
            h.Run(12 * 60 / Format.GameMinutes(1), () => { AutoResolve(h); return j.doneAt != null; });
            Assert.NotNull(j.doneAt);
            Assert.True(j.earned > 0);
            Assert.Equal(1, h.s.spot.done);
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "stored stock stays: the leftover collections leave a running job's product alone")]
        public void StorageKept()
        {
            var h = Create();
            h.cmd.SetSpotWork(true);
            var o = WaitFor(h, SpotKind.storage);
            Assert.True(h.cmd.AcceptSpot(o.id).ok);
            var j = h.s.spot.jobs.Single();
            Assert.Contains(o.sku, SpotWork.HeldSkus(h.s));
            // unloaded and put away, then six hours on: no collection booked for it but its own (none yet)
            h.Run(6 * 60 / Format.GameMinutes(1), () => { AutoResolve(h); return false; });
            Assert.DoesNotContain(h.s.shipments.Values, sh => sh.collection && sh.lines.Any(l => l.sku == o.sku));
            Assert.Null(j.outId);
            Assert.True(h.s.pallets.Values.Count(p => p.sku == o.sku) >= 1);
        }

        [Fact(DisplayName = "more on an order: the order grows by the pallets and the pay, and is picked again")]
        public void AddOn()
        {
            var h = Create();
            // a client's order with nothing aboard yet and time to spare, then its client's ask (put on the board at once)
            SpotOffer o = null;
            h.Run(12 * 60 / Format.GameMinutes(1), () =>
            {
                AutoResolve(h);
                if (!h.s.shipments.Values.Any(x => SpotWork.AddOnRefusal(h.s, x) == null && Helpers.LeaveBy(x) - h.s.time > (SPOT.addOnLeaveMinutes + 10) * MIN)) return false;
                o = SpotWork.ForceOffer(h.Ctx(), SpotKind.addOn);
                return o != null;
            });
            Assert.NotNull(o);
            Assert.True(SpotWork.On(h.s));
            Assert.Contains(o, h.s.spot.offers);
            var sh = h.s.shipments[o.shipmentId];
            int before = sh.totalPallets;
            double revenue = sh.revenue;
            Assert.True(h.cmd.AcceptSpot(o.id).ok);
            Assert.Equal(before + o.pallets, sh.totalPallets);
            Assert.Equal(before + o.pallets, sh.lines.Sum(l => l.pallets));
            Assert.Equal(revenue + o.pay, sh.revenue, 6);
            Assert.Equal(ShipmentStatus.orderConfirmed, sh.status);
            Assert.Equal(sh.id, h.s.spot.jobs.Single().outId);
        }

        [Fact(DisplayName = "turned down, an offer goes; switched off, the offers go and the jobs carry on")]
        public void DeclineAndOff()
        {
            var h = Create();
            h.cmd.SetSpotWork(true);
            var o = WaitFor(h, SpotKind.urgent);
            Assert.True(h.cmd.DeclineSpot(o.id).ok);
            Assert.False(h.cmd.DeclineSpot(o.id).ok);
            Assert.False(h.cmd.AcceptSpot(o.id).ok);
            var o2 = WaitFor(h, SpotKind.urgent);
            Assert.True(h.cmd.AcceptSpot(o2.id).ok);
            Assert.True(h.cmd.SetSpotWork(false).ok);
            Assert.Empty(h.s.spot.offers);
            Assert.Single(h.s.spot.jobs);
            int slot = h.s.spot.slot;
            h.Run(4 * 60 / Format.GameMinutes(1));
            Assert.Empty(h.s.spot.offers);
            Assert.Equal(slot, h.s.spot.slot);
        }

        [Fact(DisplayName = "night work pays the more, and a save with spot work in it loads back the same")]
        public void NightAndSave()
        {
            Assert.True(SpotWork.Night(WarningSystem.TimeAt(2, 23)));
            Assert.True(SpotWork.Night(WarningSystem.TimeAt(2, 3)));
            Assert.False(SpotWork.Night(WarningSystem.TimeAt(2, 12)));
            var h = Create();
            h.cmd.SetSpotWork(true);
            var o = WaitFor(h, SpotKind.through);
            h.cmd.AcceptSpot(o.id);
            string json = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null));
            var back = SaveSystem.RestoreSave(json);
            Assert.Equal(Fingerprint(h.s.spot), Fingerprint(back.state.spot));
            Assert.Equal(h.s.shipments[h.s.spot.jobs[0].inId].spot, back.state.shipments[h.s.spot.jobs[0].inId].spot);
        }
    }
}
