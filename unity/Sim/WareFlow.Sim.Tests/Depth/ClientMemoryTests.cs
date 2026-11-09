using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// Clients remember how they were treated (the proposal's deeper-management item 9): terms seen out on target earn
    /// better and, once loyal, longer offers; a client lost stays away for a while and pays less when it comes back.
    /// </summary>
    public class ClientMemoryTests
    {
        [Fact(DisplayName = "a client with no record pays as it always has, and its offers say nothing about it")]
        public void NoRecordNoChange()
        {
            var h = Create();
            Assert.Null(h.s.progress.clients);
            Assert.Equal(1, ContractSystem.StandingPay(h.s.progress, "Northgate Retail"));
            Assert.Null(ContractSystem.StandingText(h.s.progress, "Northgate Retail"));
            Assert.False(ContractSystem.Away(h.s, "Northgate Retail"));
        }

        [Fact(DisplayName = "a renewal taken and a term run to its end on target are remembered, at every site")]
        public void TermsOnTargetAreRemembered()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values.First(x => x.status == ContractStatus.active);
            // the renewal comes before the end of the term, for a client on target
            h.s.time = c.endsAt - Format.SimSecondsFromGameMinutes(RENEWAL.lead) + 1;
            h.s.tick = 7;
            ContractSystem.Run(h.Ctx());
            var renewal = h.s.contracts.offers.First(o => o.renewalOf == c.id);
            Assert.True(ContractSystem.AcceptOffer(h.Ctx(), renewal.id).ok);
            Assert.Equal(1, ContractSystem.Standing(h.s.progress, c.client).goodTerms);
            // the renewed term runs to its end on target, with no renewal taken this time
            h.s.time = c.endsAt + 1;
            ContractSystem.Run(h.Ctx());
            Assert.Equal(ContractStatus.ended, h.s.contracts.past[0].status);
            Assert.Equal(2, ContractSystem.Standing(h.s.progress, c.client).goodTerms);
            Assert.Equal(1 + 2 * STANDING.loyalPay, ContractSystem.StandingPay(h.s.progress, c.client), 9);
            Assert.Equal("Loyal: 2 terms on target; pays 4% more, renews a day longer.", ContractSystem.StandingText(h.s.progress, c.client));
        }

        [Fact(DisplayName = "a loyal client's renewal asks for a day longer, up to the longest term")]
        public void LoyalRenewalsRunLonger()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values.First(x => x.status == ContractStatus.active);
            h.s.progress.clients = new Dictionary<string, ClientStanding> { [c.client] = new ClientStanding { goodTerms = STANDING.loyalFrom } };
            int days = c.terms.termDays;
            h.s.time = c.endsAt - Format.SimSecondsFromGameMinutes(RENEWAL.lead) + 1;
            h.s.tick = 7;
            ContractSystem.Run(h.Ctx());
            var renewal = h.s.contracts.offers.First(o => o.renewalOf == c.id);
            Assert.Equal(Math.Min(STANDING.longestTerm, days + 1), renewal.terms.termDays);
            c.terms.termDays = STANDING.longestTerm;
            c.renewalOffered = false;
            h.s.contracts.offers.Clear();
            ContractSystem.Run(h.Ctx());
            Assert.Equal(STANDING.longestTerm, h.s.contracts.offers.First(o => o.renewalOf == c.id).terms.termDays);
        }

        [Fact(DisplayName = "a cancelled client stays away for a while, then its offers pay less")]
        public void ACancelledClientStaysAway()
        {
            var h = Create();
            Quiet(h.s);
            h.s.economy.cash = 50000;
            var c = h.s.contracts.active.Values.First(x => x.status == ContractStatus.active);
            Assert.True(ContractSystem.CancelContract(h.Ctx(), c.id).ok);
            var cs = ContractSystem.Standing(h.s.progress, c.client);
            Assert.Equal(1, cs.cancelled);
            Assert.Equal(h.s.time + STANDING.awayDaysCancelled * DAY_SIM_SECONDS, cs.awayUntil);
            Assert.True(ContractSystem.Away(h.s, c.client));
            Assert.Equal(1 - STANDING.lostPay, ContractSystem.StandingPay(h.s.progress, c.client), 9);
            Assert.Equal("You cancelled them once; pays 5% less.", ContractSystem.StandingText(h.s.progress, c.client));
            // no offer from it while it stays away
            for (int i = 0; i < 60; i++)
            {
                var o = ContractSystem.MakeOffer(h.s);
                Assert.True(o == null || o.client != c.client, $"draw {i}: {o?.client}");
            }
            h.s.time = cs.awayUntil.Value;
            Assert.False(ContractSystem.Away(h.s, c.client));
        }

        [Fact(DisplayName = "a new offer from a client with a record pays by it, and its card says so")]
        public void OffersPayByTheRecord()
        {
            // the same draw with and without a record: the rates move by the record's share
            ContractOffer Draw(ClientStanding cs)
            {
                var h = Create();
                Quiet(h.s);
                h.s.contracts.active.Clear();
                h.s.contracts.offers.Clear();
                // one client to draw
                h.s.progress.clients = cs == null ? null : Clients.CLIENTS.ToDictionary(x => x.name, x => cs);
                return ContractSystem.MakeOffer(h.s);
            }
            var plain = Draw(null);
            var loyal = Draw(new ClientStanding { goodTerms = 10 });
            Assert.Equal(plain.client, loyal.client);
            Assert.True(loyal.terms.rateOut > plain.terms.rateOut);
            // (each rate is rounded to the dollar, so within a dollar and a half of the share)
            double want = plain.terms.rateOut * (1 + STANDING.loyalPay * STANDING.loyalTerms);
            Assert.InRange(loyal.terms.rateOut, want - 1.5, want + 1.5);
            var h2 = Create();
            h2.s.progress.clients = new Dictionary<string, ClientStanding> { [loyal.client] = new ClientStanding { goodTerms = 3 } };
            var card = ContractViews.Offer(h2.s, loyal);
            Assert.Equal("Loyal: 3 terms on target; pays 6% more, renews a day longer.", card.standing);
            Assert.True(card.standingGood);
        }

        [Fact(DisplayName = "what clients remember is the company's, kept in the career's save")]
        public void KeptInTheSave()
        {
            var h = Create();
            h.s.progress.clients = new Dictionary<string, ClientStanding> { ["Metro Builders"] = new ClientStanding { goodTerms = 3, walkedOut = 1, awayUntil = 9000 } };
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null))).state;
            var cs = ContractSystem.Standing(back.progress, "Metro Builders");
            Assert.Equal(3, cs.goodTerms);
            Assert.Equal(1, cs.walkedOut);
            Assert.Equal(9000, cs.awayUntil);
            Assert.Equal("3 terms on target, walked out once; pays 1% more.", ContractSystem.StandingText(back.progress, "Metro Builders"));
        }
    }
}
