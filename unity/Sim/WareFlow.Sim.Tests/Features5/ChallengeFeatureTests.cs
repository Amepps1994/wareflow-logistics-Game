using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Features5
{
    /// <summary>
    /// The round 5 challenges: Audit day (its BRCGS audit booked for the next morning, scored on the grade it earns), The
    /// pharma contract (GDP held, Meridian Pharma signed) and Dangerous goods (ADR held, Voltcell Energy signed).
    /// </summary>
    public class ChallengeFeatureTests
    {
        static Network Start(string id, int seed = 7) => new Network(new List<GameState> { ChallengeSystem.Create(Challenges.ById(id), seed) });

        [Fact(DisplayName = "nine challenges, the new three in unlock order, 27 stars in all (round 7 adds two after them)")]
        public void TheList()
        {
            // round 7's two for the national stage come after these nine (Progression7/ChallengeLevelsTests)
            Assert.Equal(11, Challenges.ALL.Count);
            Assert.Equal(new[] { "turnaround", "make-it-pay", "peak-rush", "audit-day", "cold-start", "shoestring", "pharma", "the-big-one", "dangerous-goods" }, Challenges.ALL.Take(9).Select(c => c.id).ToArray());
            Assert.Equal("grade D, B and AA", Challenges.StarsText(Challenges.ById("audit-day")));
            Assert.Equal("grade A", Challenges.Target(Challenges.ById("audit-day"), 4));
            Assert.Equal("no grade yet", Challenges.Value(Challenges.ById("audit-day"), 0));
            Assert.Equal(5, Challenges.GradeValue("AA"));
            Assert.Equal(0, Challenges.GradeValue(null));
        }

        [Fact(DisplayName = "Audit day: ISO 9001 held, the BRCGS auditor booked for 08:00 tomorrow, the fee paid before it began")]
        public void AuditDay()
        {
            var n = Start("audit-day");
            var s = n.Active.state;
            var d = Challenges.ById("audit-day");
            Assert.True(AccreditationSystem.Holds(s, "iso9001"));
            var a = AccreditationSystem.AuditAt(n.progress, s.siteId);
            Assert.NotNull(a);
            Assert.Equal("brcgs", a.scheme);
            Assert.Equal(d.day + 1, Format.DayOf(a.at));
            Assert.Equal(8, Format.HourOf(a.at), 6);
            Assert.Equal(d.cash, s.economy.cash);
            Assert.Equal(0, s.economy.feesToday);
            Assert.DoesNotContain(s.economy.ledger, e => e.label.StartsWith("Audit: "));
            // the grade it earns is the measure: none until the auditor leaves
            Assert.Equal(0, ChallengeSystem.Measure(d, n.progress.challenge, n.States));
            s.time = a.at;
            s.day = Format.DayOf(s.time);
            n.CheckAccreditation();
            s.metrics.completedToday += 20;
            s.metrics.perfectToday = (s.metrics.perfectToday ?? 0) + 20;
            s.safety.nearMisses += 6;
            s.time = a.until;
            n.CheckAccreditation();
            Assert.Equal("A", n.progress.accreditation.history.Last().grade);
            Assert.Equal(4, ChallengeSystem.Measure(d, n.progress.challenge, n.States));
            n.CheckChallenge();
            Assert.Equal(2, n.progress.challenge.stars);
        }

        [Theory(DisplayName = "the specialist challenges start with their certificates and their client signed")]
        [InlineData("pharma", "Meridian Pharma", "VAC-F")]
        [InlineData("dangerous-goods", "Voltcell Energy", "BAT-L")]
        public void Specialists(string id, string client, string sku)
        {
            var n = Start(id);
            var s = n.Active.state;
            var d = Challenges.ById(id);
            foreach (var c in d.certs) Assert.True(AccreditationSystem.Holds(s, c), c);
            var k = s.contracts.active.Values.FirstOrDefault(c => c.client == client);
            Assert.NotNull(k);
            Assert.Contains(sku, k.skus);
            Assert.Contains(sku, s.activeSkus);
            Assert.Equal(d.cash, s.economy.cash);
            Assert.Null(AccreditationSystem.AuditAt(n.progress, s.siteId));
            // its client's goods come in: a few hours on, its product on a booked delivery or on site, nothing broken
            for (int i = 0; i < 360 * 30 * 6; i++)
            {
                n.Tick();
                if (i % 60 == 0) n.DrainEffects();
            }
            Assert.Empty(Invariants.CheckInvariants(n.Active.state));
            Assert.True(s.pallets.Values.Any(p => p.sku == sku) || s.shipments.Values.Any(sh => sh.type == ShipmentType.inbound && sh.lines.Any(l => l.sku == sku)), $"no {sku} booked or on site");
        }
    }
}
