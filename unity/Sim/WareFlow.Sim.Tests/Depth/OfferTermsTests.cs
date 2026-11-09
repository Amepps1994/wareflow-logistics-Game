using System;
using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// Offers that differ in strictness, with one counter-offer (the proposal's deeper-management item 10): an offer can
    /// be signed as it stands, strict (more pay for a higher on-time share) or relaxed (less for a lower one), and its
    /// client can be asked for more once.
    /// </summary>
    public class OfferTermsTests
    {
        static (SimHarness h, ContractOffer o) WithOffer(string client = null)
        {
            var h = Create();
            Quiet(h.s);
            h.s.contracts.offers.Clear();
            var o = ContractSystem.MakeOffer(h.s);
            if (client != null)
            {
                o.client = client;
                o.category = Clients.ClientDef(client).category;
            }
            h.s.contracts.offers.Add(o);
            return (h, o);
        }

        [Fact(DisplayName = "strict terms ask 90% on time for more pay, relaxed 70% for less; an express client pays most for strict, a bulk one least")]
        public void TheThreeWaysToSign()
        {
            var (h, o) = WithOffer("Northgate Retail");
            var std = ContractSystem.TermsFor(o, TermsChoice.standard);
            Assert.Same(o.terms, std);
            var strict = ContractSystem.TermsFor(o, TermsChoice.strict);
            var relaxed = ContractSystem.TermsFor(o, TermsChoice.relaxed);
            Assert.Equal(OFFER_TERMS.strictSla, strict.sla);
            Assert.Equal(OFFER_TERMS.relaxedSla, relaxed.sla);
            Assert.Equal(JsMath.Round(o.terms.rateOut * OFFER_TERMS.strictPay), strict.rateOut);
            Assert.Equal(JsMath.Round(o.terms.rateIn * OFFER_TERMS.relaxedPay), relaxed.rateIn);
            Assert.True(ContractSystem.DailyValue(strict) > ContractSystem.DailyValue(o.terms));
            Assert.True(ContractSystem.DailyValue(relaxed) < ContractSystem.DailyValue(o.terms));
            // the offer itself is untouched
            Assert.Equal(Tiers1Sla, o.terms.sla);
            o.client = "Sunvale Grocers";
            Assert.Equal(JsMath.Round(o.terms.rateOut * OFFER_TERMS.strictPayExpress), ContractSystem.TermsFor(o, TermsChoice.strict).rateOut);
            o.client = "Kingsport Packaging";
            Assert.Equal(JsMath.Round(o.terms.rateOut * OFFER_TERMS.strictPayBulk), ContractSystem.TermsFor(o, TermsChoice.strict).rateOut);
        }

        static double Tiers1Sla => TierDef(1).sla;

        [Fact(DisplayName = "a contract signed strict is judged on the stricter share and paid at the higher rate")]
        public void SigningStrict()
        {
            var (h, o) = WithOffer();
            var want = ContractSystem.TermsFor(o, TermsChoice.strict);
            Assert.True(h.cmd.AcceptOffer(o.id, TermsChoice.strict).ok);
            var c = h.s.contracts.active.Values.Last();
            Assert.Equal(o.client, c.client);
            Assert.Equal(OFFER_TERMS.strictSla, c.terms.sla);
            Assert.Equal(want.rateOut, c.terms.rateOut);
            // judged on it: 2 late of 10 is below a 90% service level
            c.record = new List<bool> { true, true, true, true, true, true, true, true, false, false };
            Assert.True(ContractSystem.BelowService(c));
            c.terms.sla = TierDef(1).sla;
            Assert.False(ContractSystem.BelowService(c));
        }

        [Fact(DisplayName = "a renewal is signed on its running terms, whatever is picked, and offers no choice or counter")]
        public void RenewalsKeepTheirTerms()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values.First();
            h.s.time = c.endsAt - Format.SimSecondsFromGameMinutes(RENEWAL.lead) + 1;
            h.s.tick = 7;
            ContractSystem.Run(h.Ctx());
            var r = h.s.contracts.offers.First(x => x.renewalOf == c.id);
            Assert.Same(r.terms, ContractSystem.TermsFor(r, TermsChoice.strict));
            Assert.False(h.cmd.CounterOffer(r.id).ok);
            var card = ContractViews.OfferTerms(h.s, r);
            Assert.Null(card.choices);
            Assert.False(card.canCounter);
            Assert.True(h.cmd.AcceptOffer(r.id, TermsChoice.relaxed).ok);
            Assert.Equal(r.terms.sla, h.s.contracts.active[c.id].terms.sla);
        }

        [Fact(DisplayName = "a counter-offer is asked once, its answer drawn from the offer itself, never the game's random stream")]
        public void CounterOfferOnce()
        {
            var (h, o) = WithOffer();
            int rng = h.s.rng;
            double rateOut = o.terms.rateOut;
            double expires = o.expiresAt;
            var r = h.cmd.CounterOffer(o.id);
            Assert.True(r.ok, r.message);
            Assert.Equal(rng, h.s.rng);
            Assert.Contains(o.counter, new[] { "yes", "half", "no" });
            if (o.counter == "yes") Assert.Equal(JsMath.Round(rateOut * COUNTER.ask), o.terms.rateOut);
            else if (o.counter == "half") Assert.Equal(JsMath.Round(rateOut * COUNTER.half), o.terms.rateOut);
            else
            {
                Assert.Equal(rateOut, o.terms.rateOut);
                Assert.True(o.expiresAt <= h.s.time + Format.SimSecondsFromGameMinutes(COUNTER.noAnswerMinutes) && o.expiresAt <= expires);
            }
            Assert.False(h.cmd.CounterOffer(o.id).ok);
            // the same game and offer give the same answer
            var (h2, o2) = WithOffer();
            h2.cmd.CounterOffer(o2.id);
            Assert.Equal(o.counter, o2.counter);
            var card = ContractViews.OfferTerms(h.s, o);
            Assert.False(card.canCounter);
            Assert.NotNull(card.counter);
        }

        [Fact(DisplayName = "every answer comes up over many offers, more often yes the better the reputation and the client's record")]
        public void AnswersAndChances()
        {
            var answers = new Dictionary<string, int> { ["yes"] = 0, ["half"] = 0, ["no"] = 0 };
            for (int i = 0; i < 60; i++)
            {
                var (h, o) = WithOffer();
                o.id = $"OF-{100 + i}";
                h.cmd.CounterOffer(o.id);
                answers[o.counter]++;
            }
            Assert.All(answers, kv => Assert.True(kv.Value > 0, $"{kv.Key} never came up"));
            var s = Create().s;
            s.reputation = 50;
            double low = ContractSystem.CounterChance(s, "Metro Builders");
            s.reputation = 90;
            double high = ContractSystem.CounterChance(s, "Metro Builders");
            Assert.True(high > low);
            s.progress.clients = new Dictionary<string, ClientStanding> { ["Metro Builders"] = new ClientStanding { goodTerms = 3 } };
            Assert.True(ContractSystem.CounterChance(s, "Metro Builders") > high);
            s.reputation = 50;
            s.progress.clients["Metro Builders"] = new ClientStanding { walkedOut = 2 };
            Assert.Equal(COUNTER.minChance, ContractSystem.CounterChance(s, "Metro Builders"), 9);
        }

        [Fact(DisplayName = "a new offer lists the three ways to sign it, as offered first, apart from the card the view tests compare")]
        public void TheCardListsTheChoices()
        {
            var (h, o) = WithOffer();
            var card = ContractViews.OfferTerms(h.s, o);
            Assert.Equal(new[] { TermsChoice.standard, TermsChoice.strict, TermsChoice.relaxed }, card.choices.Select(c => c.choice));
            Assert.Equal("90% on time", card.choices[1].sla);
            Assert.Equal("70% on time", card.choices[2].sla);
            Assert.True(card.canCounter);
            Assert.InRange(card.counterChance, COUNTER.minChance, COUNTER.maxChance);
            // the card the view tests compare with the original game has none of it
            var json = Newtonsoft.Json.Linq.JToken.FromObject(ContractViews.Offer(h.s, o), Newtonsoft.Json.JsonSerializer.Create(Json.Settings)).ToString();
            Assert.DoesNotContain("choices", json);
            Assert.DoesNotContain("counter", json);
        }
    }
}
