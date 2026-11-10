using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Xunit;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// tests/contracts.test.ts: client contracts: the opening clients, offers to accept or decline, bookings from each
    /// contract, the service level (warning, then termination), renewals, the end of a term, cancelling, storage
    /// requirements, the workload estimate, saves, and the stock a client who has gone collects.
    /// </summary>
    public class ContractsTests
    {
        static double Min(double m) => m * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A finished shipment of contract `id` (only what the service judgement reads).</summary>
        static Shipment Outcome(string id) => new Shipment { contractId = id, revenueEarned = 100, penaltyCharged = 0 };

        /// <summary>An opening client past its first hours, so every outcome counts towards its service level.</summary>
        static Contract Judging(Contract c)
        {
            c.signedAt -= Min(SLA.starterGrace);
            return c;
        }

        /// <summary>A client the player signs now: judged from its first shipment, and free to walk away.</summary>
        static Contract SignClient(SimHarness h)
        {
            Ok(h.cmd.Debug.ContractOffer().ok);
            var offer = h.s.contracts.offers.Last();
            Ok(h.cmd.AcceptOffer(offer.id).ok);
            return h.s.contracts.active.Values.FindFirst(k => k.client == offer.client);
        }

        static void Record(SimHarness h, Contract c, bool onTime) => ContractSystem.RecordContractOutcome(h.Ctx(), Outcome(c.id), onTime);

        static ContractCard CardOf(GameState s, Contract c) => ContractViews.View(s).active.FindFirst(k => k.id == c.id);

        static string ReplaceFirst(string s, string what, string with)
        {
            int i = s.IndexOf(what, StringComparison.Ordinal);
            return i < 0 ? s : s.Substring(0, i) + with + s.Substring(i + what.Length);
        }

        static bool IsInteger(double x) => Js.Finite(x) && Math.Floor(x) == x;

        [Fact(DisplayName = "a new game starts with Southfield’s two clients, their products and the opening trucks billed to them")]
        public void ANewGameStartsWithSouthfieldsTwoClients()
        {
            var h = Create();
            var active = h.s.contracts.active.Values;
            var clients = active.Map(c => c.client);
            clients.SortOrdinal();
            DeepEqual(clients, new[] { "Metro Builders", "Northgate Retail" });
            Ok(active.All(c => c.starter && c.status == ContractStatus.active));
            foreach (var c in active) foreach (var k in c.skus) Ok(h.s.activeSkus.Contains(k), k);
            var opening = h.s.shipments.Values.Filter(sh => sh.status != ShipmentStatus.delivered);
            Ok(opening.Count >= 3);
            Ok(opening.All(sh => !string.IsNullOrEmpty(sh.contractId) && h.s.contracts.active[sh.contractId] != null), "every open shipment belongs to a client");
            Assert.True(h.s.contracts.offers.Count == 0, "no offers on the first minute");
        }

        [Fact(DisplayName = "each client books its own deliveries and orders")]
        public void EachClientBooksItsOwnDeliveriesAndOrders()
        {
            var h = Create();
            var before = new HashSet<string>(h.s.shipments.Keys);
            h.Run(Min(150), () => false);
            var fresh = h.s.shipments.Values.Filter(sh => !before.Contains(sh.id));
            foreach (var c in h.s.contracts.active.Values)
            {
                var mine = fresh.Filter(sh => sh.contractId == c.id);
                Ok(mine.Any(sh => sh.type == ShipmentType.inbound), $"{c.client} sent a delivery");
                Ok(mine.Any(sh => sh.type == ShipmentType.outbound), $"{c.client} placed an order");
                foreach (var sh in mine) Ok(sh.lines.All(l => c.skus.Contains(l.sku)), $"{c.client} only ships its own products");
            }
        }

        [Fact(DisplayName = "an offer arrives after a while; accepting it signs the client, declining drops it")]
        public void AnOfferArrivesAfterAWhile()
        {
            var h = Create();
            Ok(h.Run(Min(400), () => h.s.contracts.offers.Count > 0), "an offer came in");
            var offer = h.s.contracts.offers[0];
            var notice = h.s.notifications.FindFirst(n => n.title == $"Contract offer: {offer.client}");
            // the notice gives the whole numbers a day the card does, not the terms' fractions (5.8 deliveries)
            var card = ContractViews.View(h.s).offers.FindFirst(o => o.id == offer.id);
            string flows = ReplaceFirst(card.flows, " + ", " and ");
            Ok(!IsInteger(offer.terms.inPerDay) || !IsInteger(offer.terms.outPerDay), "the terms have fractions to round");
            Ok(notice.body.StartsWith($"{flows}, about ", StringComparison.Ordinal), $"{notice.body} / {card.flows}");
            Assert.Equal($"term {offer.terms.termDays} days", card.term);
            // and what it is worth towards the next level: every pallet in and out on time (deliveries follow the orders)
            var t = offer.terms;
            double @out = t.outPerDay * OutboundPallets(t.pallets);
            Assert.Equal(JsMath.Round((Math.Min(t.inPerDay * InboundPallets(t.pallets), @out) + @out) * Levels.XP_PER_PALLET.onTime), ContractSystem.DailyXp(t));
            Assert.Equal($"≈{Format.FmtInt(JsMath.Round(ContractSystem.DailyXp(t) / 10) * 10)} XP a day on time", card.xp);
            var w0 = ContractSystem.WorkloadOf(h.s);
            var r = h.cmd.AcceptOffer(offer.id);
            Ok(r.ok, r.message);
            Assert.Equal($"Signed {offer.client}: {flows}.", r.message);
            var c = h.s.contracts.active.Values.FindFirst(k => k.client == offer.client);
            Ok(c != null && !c.starter);
            DeepEqual(c.terms, offer.terms);
            Assert.DoesNotContain(offer, h.s.contracts.offers);
            foreach (var k in c.skus) Ok(h.s.activeSkus.Contains(k));
            Ok(ContractSystem.WorkloadOf(h.s).forklifts > w0.forklifts, "the new client adds work");
            Ok(c.nextInAt - h.s.time < Min(30), "its first delivery comes soon");
            Ok(c.nextOutAt > c.nextInAt, "orders start after the stock arrives");
            // a second offer, declined
            Ok(h.cmd.Debug.ContractOffer().ok);
            var second = h.s.contracts.offers[h.s.contracts.offers.Count - 1];
            Ok(h.cmd.DeclineOffer(second.id).ok);
            Assert.False(h.s.contracts.offers.Any(o => o.id == second.id));
            Assert.False(h.cmd.AcceptOffer(second.id).ok, "a declined offer is gone");
        }

        [Fact(DisplayName = "an offer nobody takes expires")]
        public void AnOfferNobodyTakesExpires()
        {
            var h = Create();
            Quiet(h.s);
            var offer = ContractSystem.MakeOffer(h.s);
            offer.expiresAt = h.s.time + 5;
            h.s.contracts.offers.Add(offer);
            h.Run(8);
            Assert.Empty(h.s.contracts.offers);
        }

        [Fact(DisplayName = "poor service brings a warning, then the client walks away")]
        public void PoorServiceBringsAWarningThenTheClientWalksAway()
        {
            var h = Create();
            Quiet(h.s);
            var c = SignClient(h);
            double rep = h.s.reputation;
            for (int i = 0; i < SLA.minShipments; i++) Record(h, c, false);
            Ok(c.warnedAt >= 0, "warned");
            Ok(h.s.notifications.Any(n => n.title == $"{c.client} is unhappy with the service"));
            for (int i = 0; i < SLA.grace; i++) Record(h, c, false);
            Assert.Equal(ContractStatus.terminated, c.status);
            Assert.Null(h.s.contracts.active[c.id]);
            Assert.Same(c, h.s.contracts.past[0]);
            Assert.Equal(Math.Max(0, rep + SLA.terminatedRep), h.s.reputation);
            Ok(h.s.notifications.Any(n => n.title == $"{c.client} ended the contract"));
        }

        [Fact(DisplayName = "good service after a warning clears it")]
        public void GoodServiceAfterAWarningClearsIt()
        {
            var h = Create();
            Quiet(h.s);
            var c = Judging(h.s.contracts.active.Values[0]);
            // five on time, then three late: below the target once judged
            foreach (var ok in new[] { true, true, true, true, true, false, false, false }) Record(h, c, ok);
            Ok(c.warnedAt >= 0, "warned");
            // back on track within the grace period
            for (int i = 0; i < SLA.grace; i++) Record(h, c, true);
            Assert.Equal(-1, c.warnedAt);
            Assert.Equal(ContractStatus.active, c.status);
            Ok(ContractSystem.OnTimeShare(c) >= c.terms.sla);
        }

        [Fact(DisplayName = "an opening client judges nothing in its first twelve hours; a client you sign judges from the first shipment")]
        public void AnOpeningClientJudgesNothingInItsFirstTwelveHours()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values[0];
            Ok(c.starter);
            Ok(h.cmd.Debug.ContractOffer().ok);
            var offer = h.s.contracts.offers.Last();
            Ok(h.cmd.AcceptOffer(offer.id).ok);
            var signed = h.s.contracts.active.Values.FindFirst(k => k.client == offer.client);
            // a bad first half-day: every shipment late
            for (int i = 0; i < SLA.minShipments + SLA.grace; i++) Record(h, c, false);
            Assert.Equal(ContractStatus.active, c.status);
            Assert.True(c.warnedAt == -1, "the opening client is not warned in its first hours");
            Assert.True(c.record.Count == 0, "nothing judged yet");
            Assert.True(c.shipments == SLA.minShipments + SLA.grace, "the shipments still count in its totals");
            for (int i = 0; i < SLA.minShipments; i++) Record(h, signed, false);
            Ok(signed.warnedAt >= 0, "the client signed at the same moment is");
            var card = CardOf(h.s, c);
            Assert.Equal("Settling in", card.status);
            Assert.True(card.tone == Tone.neutral, "nothing judged: not on target either");
            Assert.True(card.judgedFrom == "20:00", "judged from twelve hours after the 08:00 start");
            // from then on every outcome counts
            h.s.time = c.signedAt + Min(SLA.starterGrace);
            card = CardOf(h.s, c);
            Assert.True(card.status == "Not judged yet" && card.tone == Tone.neutral, "running since the morning, it is not new while its first judged shipment is to come");
            Assert.Null(card.judgedFrom);
            Record(h, c, true);
            card = CardOf(h.s, c);
            Assert.True(card.status == "On target" && card.tone == Tone.good, "on target from its first judged shipment");
            for (int i = 0; i < SLA.minShipments; i++) Record(h, c, false);
            Ok(c.warnedAt >= 0, "warned once its opening hours are over");
            card = CardOf(h.s, c);
            Assert.Null(card.judgedFrom);
            Assert.Equal("Unhappy", card.status);
        }

        [Fact(DisplayName = "a newly opened site’s clients get the same opening hours")]
        public void ANewlyOpenedSitesClientsGetTheSameOpeningHours()
        {
            var h = Create();
            Quiet(h.s);
            h.s.time += DAY_SIM_SECONDS;
            foreach (var c in ContractSystem.SignStarters(h.s, "regional"))
            {
                for (int i = 0; i < SLA.minShipments; i++) Record(h, c, false);
                Assert.True(c.warnedAt == -1, c.client);
            }
        }

        [Fact(DisplayName = "an opening client warns in its first term but stays to its end: poor service costs the renewal")]
        public void AnOpeningClientWarnsInItsFirstTermButStays()
        {
            var h = Create();
            Quiet(h.s);
            var c = Judging(h.s.contracts.active.Values[0]);
            double rep = h.s.reputation;
            for (int i = 0; i < SLA.minShipments + 2 * SLA.grace; i++) Record(h, c, false);
            Assert.True(c.status == ContractStatus.active, "it does not walk away in its first term");
            Ok(c.warnedAt >= 0, "but it does warn");
            Assert.Equal(rep, h.s.reputation);
            var notice = h.s.notifications.FindFirst(n => n.title == $"{c.client} is unhappy with the service");
            Match(notice.body, "They stay to the end of this term, but will not renew unless service improves\\.$");
            var card = CardOf(h.s, c);
            Assert.True(card.staysTerm);
            // near the end of the term no renewal comes, and the contract simply ends
            c.endsAt = h.s.time + Min(RENEWAL.lead) - 3;
            h.Run(5);
            Ok(!h.s.contracts.offers.Any(o => o.renewalOf == c.id), "no renewal for an unhappy client");
            c.endsAt = h.s.time + 1;
            h.Run(2);
            Assert.Equal(ContractStatus.ended, c.status);
        }

        [Fact(DisplayName = "an opening client renewed after its first term is judged like any other client")]
        public void AnOpeningClientRenewedAfterItsFirstTermIsJudgedLikeAnyOther()
        {
            var h = Create();
            Quiet(h.s);
            var c = Judging(h.s.contracts.active.Values[0]);
            // late all through its first term: warned, and the shipments it allows have not started counting
            for (int i = 0; i < SLA.minShipments + 2 * SLA.grace; i++) Record(h, c, false);
            Assert.Equal(0, c.sinceWarning);
            // renewed, and the first term is over: the usual grace, then it walks away
            c.endsAt += c.terms.termDays * DAY_SIM_SECONDS;
            h.s.time = c.signedAt + c.terms.termDays * DAY_SIM_SECONDS;
            for (int i = 0; i < SLA.grace - 1; i++) Record(h, c, false);
            Assert.True(c.status == ContractStatus.active, $"{SLA.grace} more shipments to put it right");
            Record(h, c, false);
            Assert.Equal(ContractStatus.terminated, c.status);
        }

        [Fact(DisplayName = "every tier asks for a whole number of its last shipments, and an offer says how many")]
        public void EveryTierAsksForAWholeNumberOfItsLastShipments()
        {
            foreach (var t in TIERS)
            {
                double count = t.sla * SLA.window;
                Ok(Math.Abs(count - JsMath.Round(count)) < 1e-9, $"tier {t.tier}: {Js.S(t.sla)} of {SLA.window} is not a whole number of shipments");
            }
            var h = Create();
            Quiet(h.s);
            h.s.progress.level = 4;
            var offer = ContractSystem.MakeOffer(h.s);
            h.s.contracts.offers.Add(offer);
            var card = ContractViews.View(h.s).offers.FindFirst(o => o.id == offer.id);
            double want = JsMath.Round(offer.terms.sla * SLA.window);
            Assert.Equal($"{Js.S(JsMath.Round(offer.terms.sla * 100))}% on time ({Js.S(want)} of the last {SLA.window})", card.sla);
            // what the share says is what is judged: at the top tier, 8 of 10 on time keeps the client, 7 of 10 does not
            var c = Judging(h.s.contracts.active.Values[0]);
            var terms = c.terms.Copy();
            terms.sla = Contracts.TierDef(4).sla;
            c.terms = terms;
            Assert.Equal(8, JsMath.Round(c.terms.sla * SLA.window));
            // two misses are allowed however few shipments have been judged so far, not only once there are ten
            foreach (var ok in new[] { true, true, false, true, true, true, false, true, true, true })
            {
                Record(h, c, ok);
                Assert.True(c.warnedAt == -1, $"8 of the last 10 on time is what a tier-4 client agreed ({c.record.Count(x => !x)} late of {c.record.Count})");
            }
            Record(h, c, false);
            Ok(c.warnedAt >= 0, "7 of the last 10 is not");
        }

        [Fact(DisplayName = "a happy client offers to renew near the end of the term; renewing extends it on better terms")]
        public void AHappyClientOffersToRenew()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values[0];
            double ends = h.s.time + Min(RENEWAL.lead) - 3;
            c.endsAt = ends;
            h.Run(5);
            var renewal = h.s.contracts.offers.FindFirst(o => o.renewalOf == c.id);
            Ok(renewal != null, "a renewal is on the table");
            Ok(renewal.terms.inPerDay > c.terms.inPerDay && renewal.terms.rateOut > c.terms.rateOut);
            Ok(h.cmd.AcceptOffer(renewal.id).ok);
            Assert.Equal(ends + renewal.terms.termDays * DAY_SIM_SECONDS, c.endsAt);
            DeepEqual(c.terms, renewal.terms);
        }

        [Fact(DisplayName = "a contract ends with its term unless it is renewed, and its products leave the list")]
        public void AContractEndsWithItsTermUnlessItIsRenewed()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values.FindFirst(k => k.client == "Metro Builders");
            c.renewalOffered = true;
            c.endsAt = h.s.time + 2;
            h.Run(4);
            Assert.Equal(ContractStatus.ended, c.status);
            Assert.Null(h.s.contracts.active[c.id]);
            Ok(!h.s.activeSkus.Contains("HLM-Y"), "helmets were only Metro Builders’");
        }

        [Fact(DisplayName = "cancelling a contract costs a fee and some reputation")]
        public void CancellingAContractCostsAFeeAndSomeReputation()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values[0];
            double cash = h.s.economy.cash;
            double rep = h.s.reputation;
            double fee = ContractSystem.CancelFee(c);
            Ok(fee >= SLA.cancelFeeMin);
            var r = h.cmd.CancelContract(c.id);
            Ok(r.ok, r.message);
            Assert.Equal(ContractStatus.cancelled, c.status);
            Assert.Equal(cash - fee, h.s.economy.cash);
            Assert.Equal(rep + SLA.cancelledRep, h.s.reputation);
            Assert.False(h.cmd.CancelContract(c.id).ok);
        }

        [Fact(DisplayName = "cancelling is refused when its fee would pass the credit line")]
        public void CancellingIsRefusedWhenItsFeeWouldPassTheCreditLine()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values[0];
            double cash = CREDIT_LIMIT + ContractSystem.CancelFee(c) - 1;
            h.s.economy.cash = cash;
            var r = h.cmd.CancelContract(c.id);
            Assert.False(r.ok);
            Match(r.message, "^That would pass the \\$15,000 credit line; \\$[\\d,]+ of credit is left\\.$");
            Assert.True(c.status == ContractStatus.active, "the contract runs on");
            Assert.True(h.s.economy.cash == cash, "no fee was taken");
            h.s.economy.cash = cash + 1;
            Ok(h.cmd.CancelContract(c.id).ok, "with exactly the fee left it goes through");
        }

        [Fact(DisplayName = "frozen-food clients need a cold room before they can be signed")]
        public void FrozenFoodClientsNeedAColdRoom()
        {
            var h = Create();
            Quiet(h.s);
            h.s.progress.level = 3;
            ContractOffer found = null;
            for (int i = 0; i < 60 && !(found?.skus.Contains("PEA-F") ?? false); i++) found = ContractSystem.MakeOffer(h.s);
            Ok(found?.skus.Contains("PEA-F") ?? false, "a frozen-food client made an offer");
            var offer = found;
            h.s.contracts.offers.Add(offer);
            var refused = h.cmd.AcceptOffer(offer.id);
            Assert.False(refused.ok);
            Match(refused.message, "cold room");
            h.s.economy.cash += 50000;
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.coldRoom).ok);
            Ok(h.cmd.AcceptOffer(offer.id).ok);
            Ok(h.s.activeSkus.Contains("PEA-F"));
        }

        [Fact(DisplayName = "the workload estimate grows with the contracts and eases with another forklift")]
        public void TheWorkloadEstimateGrowsWithTheContracts()
        {
            var h = Create();
            Quiet(h.s);
            var @base = ContractSystem.WorkloadOf(h.s);
            Ok(@base.forklifts > 0.3 && @base.forklifts < 1, $"opening forklift workload {Js.Fixed(@base.forklifts, 2)}");
            Ok(@base.docks > 0 && @base.docks < 1);
            var extra = ContractSystem.MakeOffer(h.s).terms;
            Ok(ContractSystem.WorkloadOf(h.s, extra).forklifts > @base.forklifts);
            h.s.economy.cash += 50000;
            h.cmd.PurchaseUpgrade(UpgradeId.buyForklift);
            Ok(ContractSystem.WorkloadOf(h.s).forklifts < @base.forklifts);
        }

        [Fact(DisplayName = "the workload estimate counts the second trip every delivery takes once the site has a sorting area")]
        public void TheWorkloadEstimateCountsTheSecondTrip()
        {
            var h = Create();
            Quiet(h.s);
            var before = ContractSystem.WorkloadOf(h.s);
            h.s.economy.cash += 100000;
            h.s.progress.level = 2;
            Ok(h.cmd.PurchaseUpgrade(UpgradeId.sortingArea).ok);
            var after = ContractSystem.WorkloadOf(h.s);
            // it used to read the same, so a site near its limit signed clients it could not clear the sort lanes for
            Ok(after.forklifts > before.forklifts * 1.2, $"forklift load {Js.Fixed(before.forklifts, 2)} → {Js.Fixed(after.forklifts, 2)}");
            Assert.True(after.docks == before.docks, "the docks see the same trucks");
            Ok(after.movesPerHour > before.movesPerHour);
        }

        [Fact(DisplayName = "a supplier sends no more hazardous or frozen pallets than the cage or cold room has room for")]
        public void ASupplierSendsNoMoreHazardousOrFrozenPalletsThanThereIsRoomFor()
        {
            var h = Create(seed: 3);
            Quiet(h.s);
            var s = h.s;
            var L = h.L();
            var cage = L.rackSlotIds.Filter(id => L.slots[id].zone == SlotZone.hazard);
            Assert.True(cage.Count == 4, "the set-up: a four-position hazard cage");
            var booking = ScheduleSystem.SpotBooking(s).Copy();
            booking.skus = new List<string> { "SLV-H" };
            booking.pallets = new[] { 6, 8 };
            var first = s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = booking })];
            Assert.True(first.totalPallets == 4, "a load the cage can take (it used to send 6–8, and the rest stood in the lanes)");
            // the pallets on the way count: nothing more until they are in and some are ordered out
            Assert.Null(ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = booking }));
            // a load of two products still brings the other one
            var two = booking.Copy();
            two.skus = new List<string> { "SLV-H", "BX-M" };
            var mixed = s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = two, pallets = null })];
            if (mixed != null) Ok(mixed.lines.All(l => l.sku == "BX-M"), "only the boxes come");
            // a load asked for outright (a reorder, a rush order) is sent as asked
            Ok(!string.IsNullOrEmpty(ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = booking, pallets = 2 })));
        }

        [Fact(DisplayName = "with crews set by hand, the rush-hour workload follows the day and evening rosters, not who is aboard now")]
        public void WithCrewsSetByHandTheRushHourWorkloadFollowsTheRosters()
        {
            var h = Create();
            Quiet(h.s);
            double auto = ContractSystem.WorkloadOf(h.s).forklifts;
            Ok(h.cmd.SetAutoCrew(false).ok);
            Assert.True(ContractSystem.WorkloadOf(h.s).forklifts == auto, "the same crews, the same estimate");
            // a driver off the forklift right now (a handover, a thin night) changes nothing
            foreach (var f in h.s.forklifts.Values) if (!string.IsNullOrEmpty(f.driverId)) h.s.staff[f.driverId].status = StaffStatus.offsite;
            Assert.Equal(auto, ContractSystem.WorkloadOf(h.s).forklifts);
            Ok(h.cmd.SetStaffCount(ShiftId.night, FloorRole.@operator, 1).ok);
            Assert.Equal(auto, ContractSystem.WorkloadOf(h.s).forklifts);
            // a thinner evening crew does: the rush hours are day and evening work
            Ok(h.cmd.SetStaffCount(ShiftId.evening, FloorRole.@operator, 1).ok);
            Ok(ContractSystem.WorkloadOf(h.s).forklifts > auto);
        }

        [Fact(DisplayName = "a version 5 save gets its site’s opening clients; contracts and offers survive a save")]
        public void AVersion5SaveGetsItsSitesOpeningClients()
        {
            var h = Create();
            h.Run(30);
            var file = SaveFileJson(h.s);
            file["version"] = 5;
            ((JObject)file["state"]).Remove("contracts");
            foreach (var sh in Records(file["state"]["shipments"])) sh.Remove("contractId");
            file["state"]["scheduler"]["nextInboundAt"] = 100;
            var res = SaveSystem.RestoreSave(file);
            Ok(res != null);
            Assert.Equal(SAVE.version, res.state.schema);
            Assert.Equal(2, res.state.contracts.active.Count);
            Assert.True(((JObject)Fixture.ToJson(res.state.scheduler)).Property("nextInboundAt") == null, "the old booking timers are gone");
            // a round trip keeps everything
            h.cmd.Debug.ContractOffer();
            var again = SaveSystem.RestoreSave(SaveFileJson(h.s));
            DeepEqual(again.state.contracts, h.s.contracts);
        }

        [Fact(DisplayName = "a contract saved asking for a share between whole shipments asks for the count its share shows")]
        public void AContractSavedAskingForAShareBetweenWholeShipments()
        {
            var h = Create();
            Quiet(h.s);
            Ok(h.cmd.Debug.ContractOffer().ok);
            var file = SaveFileJson(h.s);
            // from before the tiers changed: 82% and 85% over the last 10 asked for 9 of 10
            var book = Records(file["state"]["contracts"]["active"]);
            book[0]["terms"]["sla"] = 0.82;
            book[1]["terms"]["sla"] = 0.85;
            file["state"]["contracts"]["offers"][0]["terms"]["sla"] = 0.82;
            var res = SaveSystem.RestoreSave(file);
            foreach (var c in res.state.contracts.active.Values) Assert.True(c.terms.sla == 0.8, c.client);
            Assert.Equal(0.8, res.state.contracts.offers[0].terms.sla);
            // a whole count is kept as it was
            var again = SaveSystem.RestoreSave(SaveFileJson(res.state));
            DeepEqual(again.state.contracts, res.state.contracts);
        }

        [Fact(DisplayName = "a save from before the opening hours forgets what an opening client judged in them")]
        public void ASaveFromBeforeTheOpeningHoursForgets()
        {
            var h = Create();
            Quiet(h.s);
            var two = h.s.contracts.active.Values;
            var c = two[0];
            var d = two[1];
            var signed = SignClient(h);
            // as the previous version left it nine hours in: misses judged, a warning, three shipments since
            h.s.time = c.signedAt + Min(540);
            Judging(d);
            foreach (var k in new[] { c, d, signed })
            {
                k.record = new List<bool> { true, false, true, false, false, true, false, false, false, true };
                k.warnedAt = h.s.time - 600;
                k.sinceWarning = 3;
            }
            var res = SaveSystem.RestoreSave(SaveFileJson(h.s));
            var saved = res.state.contracts.active;
            Assert.True(saved[c.id].record.Count == 0, "nothing before its opening hours were over counts");
            Assert.Equal(-1, saved[c.id].warnedAt);
            Assert.Equal(0, saved[c.id].sinceWarning);
            Assert.Equal("Settling in", ContractViews.View(res.state).active.FindFirst(k => k.id == c.id).status);
            // a client already judging keeps its record
            foreach (var k in new[] { d, signed })
            {
                DeepEqual(saved[k.id].record, k.record, k.client);
                Assert.True(saved[k.id].warnedAt == k.warnedAt, k.client);
                Assert.True(saved[k.id].sinceWarning == 3, k.client);
            }
        }

        [Fact(DisplayName = "the Contracts tab shows what an offer adds to the workload; unhappy clients and offers need attention")]
        public void TheContractsTabShowsWhatAnOfferAdds()
        {
            var h = Create();
            Quiet(h.s);
            var offer = ContractSystem.MakeOffer(h.s);
            h.s.contracts.offers.Add(offer);
            var v = ContractViews.View(h.s);
            Assert.Equal(2, v.active.Count);
            var card = v.offers[0];
            Assert.Equal(offer.id, card.id);
            var fl = card.capacity.rows.FindFirst(r => r.id == CapacityId.forklifts);
            Ok(fl.after.Value > fl.pct.Value, $"{fl.pct}% → {fl.after}%");
            Ok(card.impact.Length > 0, "a line on what it does to the limits");
            Match(card.flows, "^\\d+ deliveries \\+ \\d+ orders a day$");
            var items = Views.Bottlenecks(h.s);
            Ok(items.Any(b => b.id == "offers" && b.contracts == true), "an offer is waiting");
            var c = h.s.contracts.active.Values[0];
            c.record = new List<bool> { true, false, false, true, false, false, true, false };
            c.warnedAt = h.s.time;
            c.sinceWarning = 3;
            items = Views.Bottlenecks(h.s);
            var unhappy = items.FindFirst(b => b.id == $"sla:{c.id}");
            Ok(unhappy != null && unhappy.tone == Tone.bad && unhappy.contracts == true);
            Match(unhappy.detail, "Put it right, or they will not renew\\.$", "an opening client in its first term stays to its end");
            var cc = ContractViews.View(h.s).active[0];
            Assert.True(cc.client == c.client, "the unhappy client is listed first");
            Assert.Equal("Unhappy", cc.status);
            Assert.True(cc.staysTerm);
            // past its first term (renewed), it is a client like any other
            c.signedAt -= c.terms.termDays * DAY_SIM_SECONDS;
            unhappy = Views.Bottlenecks(h.s).FindFirst(b => b.id == $"sla:{c.id}");
            Match(unhappy.detail, $"{SLA.grace - 3} more shipments to put it right, or they leave");
            cc = ContractViews.View(h.s).active[0];
            Assert.False(cc.staysTerm);
            Assert.Equal(SLA.grace - 3, cc.graceLeft);
        }

        [Fact(DisplayName = "time left reads in days and hours from two days up")]
        public void TimeLeftReadsInDaysAndHoursFromTwoDaysUp()
        {
            double Hours(double n) => Min(n * 60);
            Assert.Equal("3 h 30 min", ContractViews.Remaining(Hours(3.5)));
            Assert.Equal("2 d 2 h", ContractViews.Remaining(Hours(50)));
            Assert.Equal("3 d", ContractViews.Remaining(Hours(72) - Min(0.4)));
            // at the very end, never "0 min"
            Assert.Equal("under a minute", ContractViews.Remaining(Min(0.3)));
            Assert.Equal("under a minute", ContractViews.Remaining(-Min(5)));
            Assert.Equal("1 min", ContractViews.Remaining(Min(1)));
        }

        [Fact(DisplayName = "a client holding plenty of stock skips its routine delivery (extra loads do not overfill the racks)")]
        public void AClientHoldingPlentyOfStockSkipsItsRoutineDelivery()
        {
            var h = Create();
            Quiet(h.s);
            var c = h.s.contracts.active.Values[0];
            var b = ScheduleSystem.ContractBooking(c);
            b.cover = new Cover { target = 0.5, balance = b.cover.balance }; // what it holds is far above this target
            Assert.True(ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = b, routine = true }) == null, "routine delivery skipped");
            Ok(!string.IsNullOrEmpty(ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = b })), "a booking that is not routine still comes");
            Ok(COVER_SKIP >= 1.5 && COVER_HOURS > 0);
        }

        [Fact(DisplayName = "windows grow with the load: the biggest tier-4 load fits its window, even as an express order")]
        public void WindowsGrowWithTheLoad()
        {
            var h = Create();
            Quiet(h.s);
            // the tightest base windows and the biggest loads there are
            var t = Contracts.TierDef(4);
            var c = h.s.contracts.active.Values[0];
            var terms = c.terms.Copy();
            terms.pallets = (int[])t.pallets.Clone();
            terms.truckKinds = new List<TruckKind>(t.truckKinds);
            terms.unloadWindow = JsMath.Round(STANDARD.unloadWindow * t.slack);
            terms.loadWindow = JsMath.Round(STANDARD.loadWindow * t.slack);
            c.terms = terms;
            int pallets = t.pallets[1];
            // a truck takes about 9 game minutes to reach a door, then at least 3 a pallet
            double service = 9 + pallets * 3;
            bool Close(double a, double b) => Math.Abs(a - b) < 1e-6;
            // (a booked slot also allows for the dock routine: locking on, and letting a loaded truck go; DockLock, round 4)
            double routineOut = Format.GameMinutes(DockLock.BookedIn + DockLock.BookedOut);
            double routineIn = Format.GameMinutes(DockLock.BookedIn);
            var order = h.s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), pallets = pallets, priority = Priority.express })];
            double loadMinutes = Format.GameMinutes(order.deadline - order.eta - order.transitTime);
            Ok(loadMinutes >= service, $"a {pallets}-pallet express order gets {Js.S(loadMinutes)} min for {Js.S(service)} min of work");
            Ok(Close(loadMinutes, c.terms.loadWindow * STANDARD.expressWindow + ScheduleSystem.LoadAllowance(pallets) + routineOut), "the express share applies to the base window only");
            var delivery = h.s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(c), pallets = pallets })];
            double unloadMinutes = Format.GameMinutes(delivery.deadline - delivery.eta);
            Ok(unloadMinutes >= service, $"a {pallets}-pallet delivery gets {Js.S(unloadMinutes)} min for {Js.S(service)} min of work");
            Ok(Close(unloadMinutes, c.terms.unloadWindow + ScheduleSystem.LoadAllowance(pallets) + routineIn));
            // a small load keeps the plain window (so the lower tiers' usual loads are as they were)
            var small = h.s.contracts.active.Values[1];
            var sh = h.s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(small), pallets = (int)STANDARD.basePallets, priority = Priority.standard })];
            Ok(Close(Format.GameMinutes(sh.deadline - sh.eta - sh.transitTime), small.terms.loadWindow + routineOut));
            Assert.Equal(0, ScheduleSystem.LoadAllowance(STANDARD.basePallets - 1));
        }

        // ---------------------------------------------------------------------------
        // Stock left by a client who has gone
        // ---------------------------------------------------------------------------

        static List<Shipment> Collections(GameState s) => s.shipments.Values.Filter(sh => sh.collection);

        static Contract MetroOf(GameState s) => s.contracts.active.Values.FindFirst(k => k.client == "Metro Builders");

        /// <summary>A new client for these products, on Metro Builders' terms.</summary>
        static ContractOffer OfferFor(GameState s, string id, string client, List<string> skus) => new ContractOffer
        {
            id = id,
            client = client,
            category = "Hardware",
            skus = skus,
            destinations = new List<string>(),
            terms = s.contracts.active.Values[0].terms.Copy(),
            tier = 1,
            expiresAt = s.time + Min(600),
            renewalOf = null,
        };

        /// <summary>The free general rack positions, in the layout's order.</summary>
        static List<string> FreeGeneral(SimHarness h)
        {
            var L = h.L();
            return L.rackSlotIds.Filter(id => L.slots[id].zone == SlotZone.general && string.IsNullOrEmpty(h.s.slots[id].palletId) && string.IsNullOrEmpty(h.s.slots[id].reservedBy));
        }

        [Fact(DisplayName = "a client who has gone collects the stock no other client orders: after a while, a truckload at a time, for a handling fee")]
        public void AClientWhoHasGoneCollectsTheStock()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            var metro = MetroOf(s);
            var L = h.L();
            int Racked(string sku) => s.pallets.Values.Count(p => p.sku == sku && p.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack);
            Ok(Racked("GLV-N") > 0, "gloves in the racks from the opening stock");
            Ok(h.cmd.CancelContract(metro.id).ok);
            InventoryRow Row(string sku) => Views.InventoryRows(s).FindFirst(r => r.sku == sku);
            Assert.Equal("No client", Row("GLV-N").status);
            Assert.Equal("Awaiting collection", Row("GLV-N").note);
            Assert.True(Row("BX-M").note == "", "Northgate Retail still orders boxes");
            // nothing goes straight away: its last trucks come in, and the player can sign someone who stocks it
            h.Run(Min(COLLECTION.afterMinutes) - 2);
            Assert.Empty(Collections(s));
            Ok(h.Run(Min(10), () => Collections(s).Count > 0), "a collection is booked once the contract has been over a while");
            var first = Collections(s)[0];
            string sku = first.lines[0].sku;
            Assert.True(first.lines.Count == 1, "one product a truck");
            Ok(metro.skus.Contains(sku));
            Assert.Equal("Metro Builders", first.customer);
            Assert.Equal(metro.id, first.contractId);
            Assert.True(first.revenue == first.totalPallets * COLLECTION.feePerPallet, "the handling fee, not an order’s pay");
            Assert.Equal(0, first.penalty);
            Assert.True(first.palletIds.Count == first.totalPallets, "its pallets are allocated");
            Assert.Equal("Collection booked", Row(sku).note);
            // a few at a time, their trucks spaced out
            h.Run(5);
            var open = Collections(s);
            Ok(open.Count >= 2 && open.Count <= COLLECTION.maxOpen, $"{open.Count} collections open");
            Ok(open[1].eta - open[0].eta >= Min(COLLECTION.stagger) - 1e-6);
            // the stock goes and the fee is paid
            Ok(
                h.Run(Min(360), () => Collections(s).All(sh => sh.status == ShipmentStatus.delivered) && Racked("GLV-N") + Racked("HLM-Y") + Racked("TPE-48") == 0),
                "Metro Builders’ stock has gone");
            foreach (var sh in Collections(s)) Assert.Equal(sh.revenue, sh.revenueEarned);
            Ok(s.economy.ledger.Any(e => e.label == $"Collected {first.id}" && e.amount == first.revenue));
            Ok(!Views.InventoryRows(s).Any(r => metro.skus.Contains(r.sku)), "nothing of theirs left to list");
        }

        [Fact(DisplayName = "stock no client on the books ever had goes back to its supplier, not to a client who never stored it")]
        public void StockNoClientEverHadGoesBackToItsSupplier()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            // electronics no client here stocks (as a save from before contracts could hold)
            var slots = FreeGeneral(h);
            foreach (var id in slots.GetRange(0, Math.Min(3, slots.Count))) s.slots[id].palletId = Factories.CreatePallet(s, "ELC-T", new PalletInSlot(id)).id;
            Ok(h.Run(3, () => Collections(s).Count > 0));
            var sh = Collections(s)[0];
            Assert.Null(sh.contractId);
            Assert.True(sh.customer == "Brightline Components", "the electronics supplier");
            Assert.Equal(3 * COLLECTION.feePerPallet, sh.revenue);
            var n = s.notifications.FindFirst(x => x.title == "Collection booked: 3 pallets of Electronics");
            Match(n.body, "^No client here orders it any more, so it goes back to its supplier, Brightline Components, which pays \\$\\d+ a pallet for the handling\\. Truck due \\d\\d:\\d\\d\\.$");
        }

        /// <summary>Metro Builders cancelled and over long enough ago that its first collection is booked within three seconds.</summary>
        static Shipment CancelMetroAndCollect(SimHarness h, out Contract metro)
        {
            var s = h.s;
            metro = MetroOf(s);
            Ok(h.cmd.CancelContract(metro.id).ok);
            metro.endedAt -= Min(COLLECTION.afterMinutes);
            Ok(h.Run(3, () => Collections(s).Count > 0));
            return Collections(s)[0];
        }

        [Fact(DisplayName = "a collection pays its fee and stays out of the on-time record, the client’s service level, XP and the day’s shipment counts")]
        public void ACollectionPaysItsFeeAndStaysOutOfTheRecords()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            var sh = CancelMetroAndCollect(h, out var metro);
            // on the road, and well past its window
            sh.status = ShipmentStatus.inTransit;
            sh.loaded = sh.totalPallets;
            sh.deadline = s.time - Min(60);
            Ok(!Views.Bottlenecks(s).Any(b => b.id == "late"), "nothing late to point at: a collection has no penalty to pay");
            var before = (cash: s.economy.cash, m: Copy(s.metrics), xp: s.progress.xp, done: s.progress.shipmentsCompleted, rep: s.reputation, c: Copy(metro));
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            Assert.Equal(ShipmentStatus.delivered, sh.status);
            Assert.False(sh.late);
            Assert.True(sh.revenueEarned == sh.totalPallets * COLLECTION.feePerPallet, "the fee, with no on-time bonus");
            Assert.Equal(0, sh.penaltyCharged);
            Assert.Equal(before.cash + sh.revenueEarned, s.economy.cash);
            Assert.Equal(before.rep, s.reputation);
            DeepEqual(s.metrics.onTimeWindow, before.m.onTimeWindow);
            Assert.True(s.metrics.completedToday == before.m.completedToday, "the day report counts the site’s own shipments");
            Assert.Equal(before.m.lateToday, s.metrics.lateToday);
            DeepEqual(s.metrics.lateByCause, before.m.lateByCause);
            Assert.Equal(before.xp, s.progress.xp);
            Assert.True(s.progress.shipmentsCompleted == before.done, "no shipment towards the goals");
            Assert.Equal(before.c.shipments, metro.shipments);
            DeepEqual(metro.record, before.c.record);
            Assert.Equal(before.c.revenue, metro.revenue);
            var n = s.notifications[0];
            Assert.Equal($"{sh.id} collected", n.title);
            Match(n.body, "^Metro Builders took \\d+ pallets? of .+\\. Handling fee \\+\\$\\d+$");
        }

        [Fact(DisplayName = "without operations software a collection’s picks wait behind a paying order’s, even one booked after it")]
        public void WithoutOperationsSoftwareACollectionsPicksWait()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            Ok(s.upgrades.Get(UpgradeId.opsSoftware) == 0);
            var fleet = s.forklifts.Values;
            foreach (var f in fleet) f.brokenUntil = s.time + 1e6; // nobody picks yet
            var col = CancelMetroAndCollect(h, out _);
            var northgate = s.contracts.active.Values.FindFirst(k => k.client == "Northgate Retail");
            var order = s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(northgate), sku = "BX-M", pallets = 2 })];
            List<Task> Picks(Shipment sh) => s.tasks.Values.Filter(k => k.type == TaskType.pick && k.shipmentId == sh.id);
            Ok(Picks(col).Count > 0 && Picks(order).Count > 0, "both are released");
            Ok(Picks(col)[0].priority < Picks(order)[0].priority);
            fleet[0].brokenUntil = 0; // one forklift back at work
            bool Started(Shipment sh) => Picks(sh).Any(k => k.status == TaskStatus.active);
            Ok(h.Run(Min(30), () => Started(col) || Started(order)));
            Ok(Started(order) && !Started(col), "the order is picked first");
        }

        [Fact(DisplayName = "a collection’s truck kept waiting in the yard is billed no detention")]
        public void ACollectionsTruckKeptWaitingIsBilledNoDetention()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            s.settings.autopilot = false; // nobody sends it to a door
            var sh = CancelMetroAndCollect(h, out _);
            var truck = s.trucks[sh.truckId];
            Ok(h.Run(Min(90), () => truck.status == TruckStatus.queued || (truck.status == TruckStatus.waitingAtGate && truck.checkedIn)), "the truck waits in the yard");
            truck.gateInAt = s.time - Min(ECONOMY.detentionFreeMinutes + 60);
            h.Run(2);
            Assert.Equal(0, truck.detentionCharged);
            Ok(!s.economy.ledger.Any(e => e.label == $"Detention {truck.id}"));
        }

        [Fact(DisplayName = "a client signed for the product keeps its stock: a collection not yet loading is called off and its truck never comes")]
        public void AClientSignedForTheProductKeepsItsStock()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            CancelMetroAndCollect(h, out _);
            var sh = Collections(s).FindFirst(x => x.lines[0].sku == "GLV-N");
            Ok(sh != null, "the gloves are being collected");
            var truck = s.trucks[sh.truckId];
            Assert.True(truck.spawned == false, "its truck is not on the road yet");
            Ok(s.tasks.Values.Any(k => k.shipmentId == sh.id), "picking has started");
            var offer = OfferFor(s, "OF-T1", "Clearwater Clinic", new List<string> { "GLV-N", "HLM-Y" });
            s.contracts.offers.Add(offer);
            Ok(h.cmd.AcceptOffer(offer.id).ok);
            h.Run(2);
            Assert.Equal(ShipmentStatus.cancelled, sh.status);
            Assert.True(s.trucks[truck.id] == null, "a truck not yet on the road never comes");
            Ok(!s.pallets.Values.Any(p => p.shipmentId == sh.id), "its pallets are stock again");
            Ok(!s.tasks.Values.Any(k => k.shipmentId == sh.id && k.status == TaskStatus.pending));
            Assert.Equal("", Views.InventoryRows(s).FindFirst(r => r.sku == "GLV-N").note);
            Match(s.notifications.FindFirst(n => n.title == $"Collection {sh.id} called off").body, "orders Nitrile Gloves again");
            h.Run(5);
            Ok(!Collections(s).Any(x => x.status != ShipmentStatus.cancelled && x.lines.Any(l => l.sku == "GLV-N" || l.sku == "HLM-Y")), "and none is booked again");
        }

        [Fact(DisplayName = "a collection called off with its truck already in the yard sends the truck away empty")]
        public void ACollectionCalledOffWithItsTruckInTheYard()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            s.settings.autopilot = false; // nobody sends it to a door
            var sh = CancelMetroAndCollect(h, out _);
            var truck = s.trucks[sh.truckId];
            Ok(h.Run(Min(90), () => truck.status == TruckStatus.queued || (truck.status == TruckStatus.waitingAtGate && truck.checkedIn)), "the truck waits in the yard");
            var offer = OfferFor(s, "OF-T2", "Lakeview Hardware", new List<string> { sh.lines[0].sku });
            s.contracts.offers.Add(offer);
            Ok(h.cmd.AcceptOffer(offer.id).ok);
            h.Run(2);
            Assert.Equal(ShipmentStatus.cancelled, sh.status);
            Assert.Equal(TruckStatus.leaving, truck.status);
            Assert.Empty(truck.cargo);
            Ok(!s.pallets.Values.Any(p => p.shipmentId == sh.id));
        }

        [Fact(DisplayName = "a collection called off while its truck drives to its door loads nothing: the truck leaves empty once it stops")]
        public void ACollectionCalledOffWhileItsTruckDrivesToItsDoor()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            var sh = CancelMetroAndCollect(h, out _);
            var truck = s.trucks[sh.truckId];
            Ok(h.Run(Min(120), () => truck.status == TruckStatus.movingToDock), "the truck drives to its door");
            Ok(sh.picked > 0, "some of its stock is already staged");
            var offer = OfferFor(s, "OF-T3", "Lakeview Hardware", new List<string> { sh.lines[0].sku });
            s.contracts.offers.Add(offer);
            Ok(h.cmd.AcceptOffer(offer.id).ok);
            // the next pass of the contracts, before the truck has stopped
            h.Run(2, () => s.tick % 30 == 8);
            Ok(truck.status == TruckStatus.movingToDock || truck.status == TruckStatus.docking, truck.status.ToString());
            Assert.Equal(ShipmentStatus.cancelled, sh.status);
            Ok(!s.pallets.Values.Any(p => p.shipmentId == sh.id), "its pallets are stock again");
            Ok(!s.tasks.Values.Any(k => k.shipmentId == sh.id && k.status == TaskStatus.pending));
            Ok(h.Run(Min(30), () => truck.status == TruckStatus.leaving), "it leaves from its door");
            Assert.Equal(ShipmentStatus.cancelled, sh.status);
            Assert.Equal(0, sh.loaded);
            Assert.True(truck.cargo.Count == 0, "with nothing aboard");
            Assert.Equal(1, s.notifications.Count(n => n.title == $"Collection {sh.id} called off"));
        }

        [Fact(DisplayName = "the client’s deliveries still on their way come in first, and one collection takes the lot")]
        public void TheClientsDeliveriesStillOnTheirWayComeInFirst()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            var metro = MetroOf(s);
            // three pallets of tape in the racks, and four more on a truck due after the wait
            var slots = FreeGeneral(h);
            foreach (var id in slots.GetRange(0, Math.Min(3, slots.Count))) s.slots[id].palletId = Factories.CreatePallet(s, "TPE-48", new PalletInSlot(id)).id;
            var inbound = s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(metro), sku = "TPE-48", pallets = 4, etaMinutes = COLLECTION.afterMinutes + 10 })];
            Ok(h.cmd.CancelContract(metro.id).ok);
            Shipment Tape() => Collections(s).FindFirst(sh => sh.lines[0].sku == "TPE-48");
            h.Run(Min(COLLECTION.afterMinutes) + 30);
            Ok(Collections(s).Count > 0, "the gloves are already being collected");
            Assert.True(Tape() == null, "the tape waits for its delivery");
            Ok(h.Run(Min(240), () => Tape() != null), "then it is collected");
            Assert.Equal(ShipmentStatus.delivered, inbound.status);
            Assert.True(Tape().totalPallets == 7, "what was racked and what came in, on one truck");
        }

        [Fact(DisplayName = "a last delivery that cannot get into racks full of the client’s stock does not hold up its collection")]
        public void ALastDeliveryThatCannotGetIntoRacksDoesNotHoldUpItsCollection()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            var metro = MetroOf(s);
            ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(metro), sku = "TPE-48", pallets = 4, etaMinutes = 5 });
            Ok(h.cmd.CancelContract(metro.id).ok);
            // every free rack taken by tape nobody orders now
            FillRacks(h, "TPE-48");
            h.Run(Min(COLLECTION.afterMinutes) + 5);
            Ok(Helpers.ComputeInventory(s, h.L())["TPE-48"].incoming > 0, "the delivery’s tape still waits for rack space");
            Ok(Collections(s).Any(sh => sh.lines[0].sku == "TPE-48"), "the tape is collected all the same, which makes room");
        }
    }
}
