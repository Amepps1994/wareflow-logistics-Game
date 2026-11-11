using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;

namespace WareFlow.Sim.Tests.Gameplay7
{
    /// <summary>
    /// The round 7 challenges (Config/Challenges, Systems/ChallengeFeatures7): The express lane (a busy express share) and
    /// Empty shelves (storage part empty), after round 5's in unlock order.
    /// </summary>
    public class Challenge7Tests
    {
        static int FreeRack(GameState s)
        {
            var L = Layout.Site.GetLayout(s);
            return s.pallets.Values.Count(p => p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(p.shipmentId) && string.IsNullOrEmpty(p.taskId));
        }

        [Fact(DisplayName = "the two round 7 challenges come after the first nine, in unlock order")]
        public void TheList()
        {
            var ids = Challenges.ALL.Select(c => c.id).ToList();
            Assert.True(ids.IndexOf("express-lane") > ids.IndexOf("dangerous-goods"));
            Assert.True(ids.IndexOf("empty-shelves") > ids.IndexOf("express-lane"));
            Assert.True(Challenges.ById("express-lane").unlock >= Challenges.ById("dangerous-goods").unlock);
            Assert.True(Challenges.ById("empty-shelves").unlock >= Challenges.ById("express-lane").unlock);
            Assert.Equal(ChallengeMeasure.onTime, Challenges.ById("express-lane").measure);
            Assert.Equal(ChallengeMeasure.reputation, Challenges.ById("empty-shelves").measure);
        }

        [Fact(DisplayName = "The express lane: every running client starts with nearly half its orders express")]
        public void ExpressLane()
        {
            var d = Challenges.ById("express-lane");
            var s = ChallengeSystem.Create(d, 7);
            Assert.NotEmpty(s.contracts.active.Values);
            foreach (var c in s.contracts.active.Values) Assert.Equal(d.express.Value, c.terms.expressShare);
            Assert.Equal("riverside", s.siteId);
        }

        [Fact(DisplayName = "Empty shelves: about a third of the free stock left, the same pallets for the same seed, nothing booked to an order lost")]
        public void EmptyShelves()
        {
            var d = Challenges.ById("empty-shelves");
            var full = new ChallengeDef { id = d.id, title = d.title, site = d.site, day = d.day, cash = d.cash, reputation = d.reputation, level = d.level, days = d.days, measure = d.measure, stars = d.stars };
            int before = FreeRack(ChallengeSystem.Create(full, 7));
            var s = ChallengeSystem.Create(d, 7);
            int after = FreeRack(s);
            Assert.True(before > 10);
            Assert.InRange(after, (int)(before * 0.15), (int)(before * 0.5));
            Assert.Equal(after, FreeRack(ChallengeSystem.Create(d, 7)));
            // no slot points at a pallet that is gone, and every order's pallets are still there
            foreach (var kv in s.slots.Keys.Select(k => s.slots[k])) if (kv.palletId != null) Assert.NotNull(s.pallets[kv.palletId]);
            foreach (var sh in s.shipments.Values) foreach (var pid in sh.palletIds) Assert.True(s.pallets[pid] != null || sh.type == ShipmentType.inbound);
        }
    }
}
