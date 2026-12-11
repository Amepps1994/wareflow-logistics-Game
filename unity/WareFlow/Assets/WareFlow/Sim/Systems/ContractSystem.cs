using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;
using static WareFlow.Sim.Config.Levels;
using static WareFlow.Sim.Config.Warehouse;

namespace WareFlow.Sim.Systems
{
    public sealed class ContractResult
    {
        public bool ok;
        public string message;
        public Contract contract;
    }

    public sealed class Workload
    {
        /// <summary>Share of forklift capacity the contracts need on an average day (1 = flat out).</summary>
        public double forklifts;
        /// <summary>Share of dock time they need.</summary>
        public double docks;
        /// <summary>The doors each kind of truck may use: the deliveries' share of theirs, and the orders' of theirs.</summary>
        public double docksIn;
        public double docksOut;
        /// <summary>A hub's sorters: the share of what the thinnest shift's crew can do (0 elsewhere).</summary>
        public double sorters;
        /// <summary>The tightest of them.</summary>
        public double overall;
        /// <summary>The same in the rush hours, which bring about 40% more trucks than the day's average.</summary>
        public double peakForklifts;
        public double peakDocks;
        public double peak;
        public double movesPerHour;
        public double capacityPerHour;
    }

    /// <summary>
    /// ContractSystem (the original `systems/contractSystem.ts`): the site's clients. Offers arrive every few game hours
    /// (more often, and better paid, with a good reputation); the player accepts or declines them. Active contracts book
    /// their deliveries and orders through the schedule system, are judged on their recent on-time record (a warning,
    /// then termination if service stays poor), offer to renew near the end of a term when they are happy, and can be
    /// cancelled for a fee. A client who has gone collects the stock no remaining client orders.
    /// </summary>
    public static class ContractSystem
    {
        static double Minutes(double m) => Format.SimSecondsFromGameMinutes(m);

        public static ContractBook EmptyContracts(double time = 0) => new ContractBook
        {
            active = new OrderedMap<Contract>(),
            offers = new List<ContractOffer>(),
            past = new List<Contract>(),
            nextOfferAt = time + Minutes(OFFERS.firstAfter),
            seq = 100,
            offerSeq = 0,
        };

        // -------------------------------------------------------------------------------------------------------------
        // Terms
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Deliveries or orders a day as offers state them: whole, at least one.</summary>
        public static double PerDay(double n) => Math.Max(1, JsMath.Round(n));

        /// <summary>Mean pallets per delivery.</summary>
        public static double MeanPallets(ContractTerms t) => InboundPallets(t.pallets);

        /// <summary>Expected revenue per day at these terms (on time, before bonuses and penalties).</summary>
        public static double DailyValue(ContractTerms t)
        {
            double express = 1 + t.expressShare * (STANDARD.expressPay - 1);
            // deliveries follow the orders once the client's stock is in (see COVER_HOURS)
            double outPallets = t.outPerDay * OutboundPallets(t.pallets);
            double inPallets = Math.Min(t.inPerDay * InboundPallets(t.pallets), outPallets);
            // off-peak deliveries agreed: a little less a pallet in (OffPeak)
            double rateIn = t.offPeak == true ? t.rateIn * (1 - OFF_PEAK.discount) : t.rateIn;
            // a contract priced the real way (Config/Business PRICING) adds its fixed daily charge
            return JsMath.Round(inPallets * rateIn + outPallets * t.rateOut * express + (t.fixedPerDay ?? 0));
        }

        /// <summary>XP a day at these terms when every delivery and order is on time (the same pallets as DailyValue).</summary>
        public static double DailyXp(ContractTerms t)
        {
            double outPallets = t.outPerDay * OutboundPallets(t.pallets);
            double inPallets = Math.Min(t.inPerDay * InboundPallets(t.pallets), outPallets);
            return JsMath.Round((inPallets + outPallets) * XP_PER_PALLET.onTime);
        }

        /// <summary>Can this site store every product of the contract?</summary>
        public static bool CanStore(GameState s, IEnumerable<string> skus)
        {
            bool cold = Sites.EffectiveFixtures(s).coldRoom;
            foreach (var k in skus) if (Products.Product(k).storage == StorageType.cold && !cold) return false;
            return true;
        }

        /// <summary>What a site lacks to take these products ("" when nothing).</summary>
        public static string MissingFor(GameState s, IEnumerable<string> skus) => CanStore(s, skus) ? "" : "Needs a cold room for frozen goods";

        static ContractTerms BuildTerms(GameState s, int tier, ClientDef client, double volume)
        {
            var def = TierDef(tier);
            var style = client?.style ?? ClientStyle.steady;
            double perDay = Rng.Rand(s, def.perDay[0], def.perDay[1]) * volume * (style == ClientStyle.bulk ? 0.8 : 1);
            // bulk clients send the biggest trucks the building takes, with fuller loads
            List<TruckKind> kinds0;
            if (style == ClientStyle.bulk)
            {
                kinds0 = new List<TruckKind>();
                foreach (var k in def.truckKinds) if (k != TruckKind.van) kinds0.Add(k);
                kinds0.Add(TruckKind.semi);
            }
            else kinds0 = new List<TruckKind>(def.truckKinds);
            var fit = FitToSite(kinds0, style == ClientStyle.bulk ? new[] { def.pallets[0] + 1, def.pallets[1] + 2 } : new[] { def.pallets[0], def.pallets[1] }, SiteTrucks(s));
            double pay = def.value * PayForReputation(s.reputation) * Rng.Rand(s, 0.95, 1.08) * StandingPay(s.progress, client?.name) * PerkSystem.PayFactor(s);
            double express = style == ClientStyle.express ? Math.Min(0.5, def.expressShare * 1.8) : style == ClientStyle.bulk ? def.expressShare * 0.5 : def.expressShare;
            return new ContractTerms
            {
                inPerDay = Round1(perDay * Rng.Rand(s, 0.9, 1.05)),
                outPerDay = Round1(perDay * Rng.Rand(s, 0.95, 1.12)),
                pallets = fit.pallets,
                truckKinds = fit.truckKinds,
                expressShare = Round2(express),
                unloadWindow = JsMath.Round(STANDARD.unloadWindow * def.slack),
                loadWindow = JsMath.Round(STANDARD.loadWindow * def.slack * (style == ClientStyle.express ? 0.92 : 1)),
                rateIn = JsMath.Round(STANDARD.rateIn * pay * (style == ClientStyle.bulk ? 0.95 : 1)),
                rateOut = JsMath.Round(STANDARD.rateOut * pay * (style == ClientStyle.express ? 1.06 : style == ClientStyle.bulk ? 0.95 : 1)),
                sla = def.sla,
                termDays = Rng.RandInt(s, OFFERS.termDays[0], OFFERS.termDays[1]),
            };
        }

        static double Round1(double x) => JsMath.Round(x * 10) / 10;
        static double Round2(double x) => JsMath.Round(x * 100) / 100;

        // -------------------------------------------------------------------------------------------------------------
        // Starters and signing
        // -------------------------------------------------------------------------------------------------------------

        static Contract NewContract(GameState s, string client, string category, IEnumerable<string> skus, IEnumerable<string> destinations, ContractTerms terms, bool starter)
        {
            var book = s.contracts;
            string id = $"CT-{++book.seq}";
            var c = new Contract
            {
                id = id,
                client = client,
                category = category,
                skus = new List<string>(skus),
                destinations = new List<string>(destinations),
                terms = terms,
                status = ContractStatus.active,
                signedAt = s.time,
                endsAt = s.time + terms.termDays * DAY_SIM_SECONDS,
                endedAt = -1,
                nextInAt = s.time + Minutes(Rng.Rand(s, FIRST_DELIVERY[0], FIRST_DELIVERY[1])),
                nextOutAt = s.time + Minutes(Rng.Rand(s, FIRST_ORDER[0], FIRST_ORDER[1])),
                record = new List<bool>(),
                shipments = 0,
                onTime = 0,
                revenue = 0,
                penalties = 0,
                warnedAt = -1,
                sinceWarning = 0,
                renewalOffered = false,
                starter = starter,
            };
            book.active[id] = c;
            return c;
        }

        /// <summary>
        /// The site's opening clients, already running: their first trucks are due within the hour. A new career's small
        /// unit at Southfield opens with its own smaller clients, who send vans.
        /// </summary>
        public static List<Contract> SignStarters(GameState s, string siteId)
        {
            var def = s.building != null && siteId == "southfield" && s.building.size == 1 ? UNIT_STARTERS : STARTERS[siteId];
            var tier = TierDef(def.tier);
            var fit = FitToSite(tier.truckKinds, tier.pallets, SiteTrucks(s));
            var o = new List<Contract>();
            for (int i = 0; i < def.clients.Length; i++)
            {
                var st = def.clients[i];
                var client = Clients.ClientDef(st.client);
                var terms = new ContractTerms
                {
                    inPerDay = st.inPerDay,
                    outPerDay = st.outPerDay,
                    pallets = fit.pallets,
                    truckKinds = fit.truckKinds,
                    expressShare = tier.expressShare,
                    unloadWindow = JsMath.Round(STANDARD.unloadWindow * tier.slack),
                    loadWindow = JsMath.Round(STANDARD.loadWindow * tier.slack),
                    rateIn = JsMath.Round(STANDARD.rateIn * tier.value),
                    rateOut = JsMath.Round(STANDARD.rateOut * tier.value),
                    sla = tier.sla,
                    termDays = def.termDays,
                };
                var c = NewContract(s, st.client, client?.category ?? "General", st.skus, client?.destinations ?? new string[0], terms, true);
                c.nextInAt = s.time + StarterStaggerIn(i);
                c.nextOutAt = s.time + StarterStaggerOut(i);
                o.Add(c);
            }
            return o;
        }

        /// <summary>The opening flows are staggered so the first hour is not one burst: sim seconds until the i-th client's first booking of each kind.</summary>
        static double StarterStaggerIn(int i) => Minutes(16 + i * 9);
        static double StarterStaggerOut(int i) => Minutes(22 + i * 11);

        /// <summary>
        /// The guided shift has ended: the opening clients' flows start as they would at a fresh site, never sooner than
        /// already due. After a finished shift the yard is empty, so a first delivery is already on its way and a first
        /// order is booked with the usual time to pick it before its truck arrives.
        /// </summary>
        public static void RestartStarterFlows(SimContext ctx)
        {
            var s = ctx.s;
            bool yardEmpty = s.trucks.Values.All(t => t.status == TruckStatus.leaving || t.status == TruckStatus.inTransit || t.status == TruckStatus.completed);
            var active = s.contracts.active.Values.Filter(c => c.status == ContractStatus.active);
            for (int i = 0; i < active.Count; i++)
            {
                var c = active[i];
                c.nextInAt = Math.Max(c.nextInAt, s.time + StarterStaggerIn(i));
                c.nextOutAt = Math.Max(c.nextOutAt, s.time + StarterStaggerOut(i));
            }
            var first = active.At(0);
            if (!yardEmpty || first == null) return;
            var second = active.At(1) ?? first;
            ScheduleSystem.ScheduleInbound(ctx, new InboundOpts { booking = ScheduleSystem.ContractBooking(first), etaMinutes = 2 });
            ScheduleSystem.ScheduleOutbound(ctx, new OutboundOpts { booking = ScheduleSystem.ContractBooking(second) });
            first.nextInAt = Math.Max(first.nextInAt, s.time + ScheduleSystem.BookingInterval(s, first.terms.inPerDay));
            second.nextOutAt = Math.Max(second.nextOutAt, s.time + ScheduleSystem.BookingInterval(s, second.terms.outPerDay));
        }

        /// <summary>Bill shipments booked outside the contract flows (the opening scenario) to the client whose products they carry.</summary>
        public static void AdoptShipments(GameState s)
        {
            var active = s.contracts.active.Values.Filter(c => c.status == ContractStatus.active);
            foreach (var sh in s.shipments.Values)
            {
                if (!string.IsNullOrEmpty(sh.contractId) || sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) continue;
                Contract best = null;
                int bestPallets = 0;
                foreach (var c in active)
                {
                    int n = 0;
                    foreach (var l in sh.lines) n += c.skus.Contains(l.sku) ? l.pallets : 0;
                    if (n > bestPallets)
                    {
                        best = c;
                        bestPallets = n;
                    }
                }
                if (best != null) sh.contractId = best.id;
            }
        }

        /// <summary>Products the site handles: every active contract's (that it can store).</summary>
        public static List<string> ContractSkus(GameState s)
        {
            var seen = new HashSet<string>();
            var list = new List<string>();
            foreach (var c in s.contracts.active.ValuesInPlace)
                if (c.status == ContractStatus.active)
                    foreach (var k in c.skus)
                        if (seen.Add(k)) list.Add(k);
            return list.Filter(k => CanStore(s, new[] { k }));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Offers
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Reputation shortens the wait between offers (0.7× at 100, 1.6× near 0), and so do account managers in the office.</summary>
        public static double OfferPace(GameState s) => MathUtil.Clamp(1.45 - s.reputation / 125, 0.7, 1.6) * OfficeEffects.Of(s).offerPace * PerkSystem.OfferPace(s);

        /// <summary>Shipments an unhappy client allows after its warning before it walks away: the agreed grace, and more with account managers.</summary>
        public static double GraceFor(GameState s) => SLA.grace + OfficeEffects.Of(s).grace;

        // -------------------------------------------------------------------------------------------------------------
        // What clients remember (Contracts.STANDING, Progress.clients): the company's, across every site
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>What this client remembers of the company, or null when nothing yet.</summary>
        public static ClientStanding Standing(Progress p, string client) =>
            client != null && p?.clients != null && p.clients.TryGetValue(client, out var cs) ? cs : null;

        /// <summary>This client's record, made when it is first needed.</summary>
        static ClientStanding Remember(GameState s, string client)
        {
            var all = s.progress.clients ??= new Dictionary<string, ClientStanding>();
            if (!all.TryGetValue(client, out var cs)) all[client] = cs = new ClientStanding();
            return cs;
        }

        /// <summary>The client is staying away for now (it walked out, or was cancelled, lately).</summary>
        public static bool Away(GameState s, string client) => Standing(s.progress, client)?.awayUntil is double until && s.time < until;

        /// <summary>
        /// What the client's standing does to its new offers' pay: +STANDING.loyalPay for each term on target (up to
        /// STANDING.loyalTerms), -STANDING.lostPay for each time it was lost (up to STANDING.lostTimes); exactly 1 for a
        /// client with no record.
        /// </summary>
        public static double StandingPay(Progress p, string client)
        {
            var cs = Standing(p, client);
            if (cs == null) return 1;
            return 1 + STANDING.loyalPay * Math.Min(cs.goodTerms, STANDING.loyalTerms) - STANDING.lostPay * Math.Min(cs.walkedOut + cs.cancelled, STANDING.lostTimes);
        }

        /// <summary>
        /// One line on what the client remembers, for its offers: "Loyal: 3 terms on target, pays 6% more" or "Walked out
        /// once: pays 5% less", or null with nothing to say.
        /// </summary>
        public static string StandingText(Progress p, string client)
        {
            var cs = Standing(p, client);
            if (cs == null) return null;
            int lost = cs.walkedOut + cs.cancelled;
            double pay = StandingPay(p, client) - 1;
            string paysText = Math.Abs(pay) < 1e-9 ? "pays as usual" : pay > 0 ? $"pays {Js.S(JsMath.Round(pay * 100))}% more" : $"pays {Js.S(JsMath.Round(-pay * 100))}% less";
            var parts = new List<string>();
            if (cs.goodTerms > 0) parts.Add($"{Format.Plural(cs.goodTerms, "term")} on target");
            if (cs.walkedOut > 0) parts.Add(cs.walkedOut == 1 ? "walked out once" : $"walked out {Js.S(cs.walkedOut)} times");
            if (cs.cancelled > 0) parts.Add(cs.cancelled == 1 ? "you cancelled them once" : $"you cancelled them {Js.S(cs.cancelled)} times");
            if (parts.Count == 0) return null;
            string head = lost == 0 && cs.goodTerms >= STANDING.loyalFrom ? "Loyal: " : "";
            string text = string.Join(", ", parts);
            return $"{head}{char.ToUpperInvariant(text[0])}{text.Substring(1)}; {paysText}{(lost == 0 && cs.goodTerms >= STANDING.loyalFrom ? ", renews a day longer" : "")}.";
        }

        /// <summary>A new offer for this site at the network level, or null when no client fits.</summary>
        public static ContractOffer MakeOffer(GameState s)
        {
            int level = s.progress.level;
            var site = Sites.SiteDef(s.siteId);
            var taken = new HashSet<string>();
            foreach (var c in s.contracts.active.ValuesInPlace) if (c.status == ContractStatus.active) taken.Add(c.client);
            foreach (var o in s.contracts.offers) taken.Add(o.client);
            // (a specialist client offers only where its accreditation is held: AccreditationSystem.Opens)
            var pool = Clients.CLIENTS.Filter(c => c.minLevel <= level && !taken.Contains(c.name) && !Away(s, c.name) && c.skus.Any(k => Products.Product(k).unlockLevel <= level) && AccreditationSystem.Opens(s, c));
            if (pool.Count == 0) return null;
            // the site's specialities come up more often
            double Weight(ClientDef c)
            {
                double a = 0;
                foreach (var k in c.skus) a += site.demand.TryGetValue(k, out var w) ? w : 1;
                return a / c.skus.Length + (c.minLevel == level ? 0.6 : 0);
            }
            var client = Rng.WeightedPick(s, pool, Weight);
            // mostly the top tier on offer (as big as the building takes), sometimes a smaller one
            int top = SiteTier(s, level);
            int tier = Math.Max(1, top - (Rng.Chance(s, 0.35) ? 1 : 0) - (Rng.Chance(s, 0.12) ? 1 : 0));
            var skus = new List<string>();
            foreach (var k in client.skus) if (Products.Product(k).unlockLevel <= level) skus.Add(k);
            var book = s.contracts;
            var terms = BuildTerms(s, tier, client, 1);
            // the real business prices it as a fixed daily charge plus a rate per pallet, at its price list and the client's credit
            if (Business.On(s)) BusinessSystem.PriceTerms(s, terms, client.name);
            var offer = new ContractOffer
            {
                id = $"OF-{++book.offerSeq}",
                client = client.name,
                category = client.category,
                skus = skus,
                destinations = new List<string>(client.destinations),
                terms = terms,
                tier = tier,
                expiresAt = s.time + Minutes(Rng.Rand(s, OFFERS.expires[0], OFFERS.expires[1])),
                renewalOf = null,
            };
            // a certified site's premium, or a specialist client's rate (no change at a site with no certificate)
            AccreditationSystem.Price(s, offer);
            return offer;
        }

        static ContractOffer RenewalOffer(GameState s, Contract c)
        {
            var t = c.terms;
            var terms = t.Copy();
            terms.inPerDay = Round1(t.inPerDay * RENEWAL.volume);
            terms.outPerDay = Round1(t.outPerDay * RENEWAL.volume);
            terms.rateIn = JsMath.Round(t.rateIn * RENEWAL.pay);
            terms.rateOut = JsMath.Round(t.rateOut * RENEWAL.pay);
            // a loyal client (STANDING.loyalFrom terms on target) asks for a longer term
            if (Standing(s.progress, c.client)?.goodTerms >= STANDING.loyalFrom) terms.termDays = Math.Min(STANDING.longestTerm, t.termDays + 1);
            // the real business: put out to tender, the renewal matches a rival's lower price; otherwise the fixed charge
            // goes up with the rates, and the whole is indexed to the price list
            double? cut = BusinessSystem.Retender(s, c);
            if (cut != null)
            {
                terms.rateIn = JsMath.Round(t.rateIn * (1 - cut.Value));
                terms.rateOut = JsMath.Round(t.rateOut * (1 - cut.Value));
                BusinessSystem.ScaleFixed(terms, 1 - cut.Value);
            }
            else if (Business.On(s))
            {
                BusinessSystem.ScaleFixed(terms, RENEWAL.pay);
                BusinessSystem.RenewTerms(s, terms, c.client);
            }
            return new ContractOffer
            {
                rivalCut = cut,
                id = $"OF-{++s.contracts.offerSeq}",
                client = c.client,
                category = c.category,
                skus = c.skus,
                destinations = c.destinations,
                terms = terms,
                tier = 0,
                expiresAt = c.endsAt,
                renewalOf = c.id,
            };
        }

        /// <summary>
        /// An offer's terms as signed on the player's choice (Contracts.OFFER_TERMS): as offered, strict (a higher on-time
        /// share, more pay: most from an express client, least from a bulk one) or relaxed (a lower share, less pay). A
        /// renewal is signed as offered.
        /// </summary>
        public static ContractTerms TermsFor(ContractOffer offer, TermsChoice choice)
        {
            if (choice == TermsChoice.standard || !string.IsNullOrEmpty(offer.renewalOf)) return offer.terms;
            var t = offer.terms.Copy();
            var style = Clients.ClientDef(offer.client)?.style ?? ClientStyle.steady;
            double pay = choice == TermsChoice.strict
                ? style == ClientStyle.express ? OFFER_TERMS.strictPayExpress : style == ClientStyle.bulk ? OFFER_TERMS.strictPayBulk : OFFER_TERMS.strictPay
                : OFFER_TERMS.relaxedPay;
            t.sla = choice == TermsChoice.strict ? Math.Max(t.sla, OFFER_TERMS.strictSla) : Math.Min(t.sla, OFFER_TERMS.relaxedSla);
            t.rateIn = JsMath.Round(t.rateIn * pay);
            t.rateOut = JsMath.Round(t.rateOut * pay);
            BusinessSystem.ScaleFixed(t, pay);
            return t;
        }

        /// <summary>The chance a client meets the player's counter-offer (Contracts.COUNTER): reputation and its record.</summary>
        public static double CounterChance(GameState s, string client)
        {
            var cs = Standing(s.progress, client);
            double p = COUNTER.baseChance + COUNTER.perReputation * (s.reputation - 60);
            if (cs != null) p += COUNTER.perGoodTerm * Math.Min(cs.goodTerms, STANDING.loyalTerms) - COUNTER.perLost * Math.Min(cs.walkedOut + cs.cancelled, STANDING.lostTimes);
            return MathUtil.Clamp(p, COUNTER.minChance, COUNTER.maxChance);
        }

        /// <summary>
        /// The client's answer to the counter-offer, drawn once from the game's seed and the offer's own id (never from the
        /// game's random stream, so a career where nobody asks plays exactly as before): a number in [0, 1).
        /// </summary>
        static double CounterRoll(GameState s, ContractOffer o)
        {
            int h = s.seed;
            foreach (char ch in o.id) h = unchecked(h * 31 + ch);
            int r = unchecked(h ^ 0x2c1b3c6d);
            Rng.Next(ref r);
            return Rng.Next(ref r);
        }

        /// <summary>
        /// Ask the client of an open offer for more pay, once an offer: it meets it (Contracts.COUNTER.ask), meets it half
        /// way, or says no; on a no the terms stand and it wants an answer within the hour.
        /// </summary>
        public static ContractResult CounterOffer(SimContext ctx, string offerId)
        {
            var s = ctx.s;
            var offer = s.contracts.offers.FindFirst(o => o.id == offerId);
            if (offer == null) return new ContractResult { ok = false, message = "That offer is no longer open." };
            if (!string.IsNullOrEmpty(offer.renewalOf)) return new ContractResult { ok = false, message = $"{offer.client}'s renewal is offered on their running terms." };
            if (offer.counter != null) return new ContractResult { ok = false, message = $"You have already asked {offer.client} once." };
            double p = CounterChance(s, offer.client);
            double roll = CounterRoll(s, offer);
            var t = offer.terms;
            if (roll < p + COUNTER.halfChance)
            {
                bool yes = roll < p;
                double k = yes ? COUNTER.ask : COUNTER.half;
                offer.counter = yes ? "yes" : "half";
                t.rateIn = JsMath.Round(t.rateIn * k);
                t.rateOut = JsMath.Round(t.rateOut * k);
                BusinessSystem.ScaleFixed(t, k);
                string pct = Js.S(JsMath.Round((k - 1) * 100));
                return new ContractResult { ok = true, message = yes ? $"{offer.client} agreed: {pct}% more a pallet." : $"{offer.client} met you half way: {pct}% more a pallet." };
            }
            offer.counter = "no";
            offer.expiresAt = Math.Min(offer.expiresAt, s.time + Minutes(COUNTER.noAnswerMinutes));
            return new ContractResult { ok = true, message = $"{offer.client} said no: the terms stand, and they want an answer within the hour." };
        }

        /// <summary>Accept an offer as offered: a new contract starts (or a renewal extends one).</summary>
        public static ContractResult AcceptOffer(SimContext ctx, string offerId) => AcceptOffer(ctx, offerId, TermsChoice.standard);

        /// <summary>Accept an offer on the terms chosen (TermsFor): a new contract starts (or a renewal extends one).</summary>
        public static ContractResult AcceptOffer(SimContext ctx, string offerId, TermsChoice choice)
        {
            var s = ctx.s;
            var book = s.contracts;
            int i = book.offers.FindIndexOf(o => o.id == offerId);
            var offer = book.offers.At(i);
            if (offer == null) return new ContractResult { ok = false, message = "That offer is no longer open." };
            string missing = MissingFor(s, offer.skus);
            if (missing.Length > 0) return new ContractResult { ok = false, message = $"{missing}." };
            book.offers.RemoveAt(i);
            if (!string.IsNullOrEmpty(offer.renewalOf))
            {
                var rc = book.active[offer.renewalOf];
                if (rc == null || rc.status != ContractStatus.active) return new ContractResult { ok = false, message = "That contract has already ended." };
                rc.terms = offer.terms;
                rc.endsAt += offer.terms.termDays * DAY_SIM_SECONDS;
                rc.renewalOffered = false;
                // a new term: the client may ask for more again (VolumeSystem)
                rc.ask = null;
                Remember(s, rc.client).goodTerms++;
                Helpers.Record(ctx, NotificationSeverity.success, $"{rc.client} renewed", $"{offer.terms.termDays} more days at the new terms.");
                ctx.fx.Add(new SoundEffect { id = SoundId.cash });
                return new ContractResult { ok = true, message = $"Renewed {rc.client} for {offer.terms.termDays} days.", contract = rc };
            }
            var c = NewContract(s, offer.client, offer.category, offer.skus, offer.destinations, TermsFor(offer, choice), false);
            // a national or flagship client keeps its size class: the national stage's goals ask for one (round 8)
            if (offer.tier >= Goals.NATIONAL_TIER) c.tier = offer.tier;
            RefreshSkus(s);
            Helpers.Record(ctx, NotificationSeverity.success, $"Contract signed: {c.client}", $"First delivery in about {Js.S(JsMath.Round(Format.GameMinutes(c.nextInAt - s.time)))} min; orders start once their stock is in.");
            ctx.fx.Add(new SoundEffect { id = SoundId.cash });
            return new ContractResult { ok = true, message = $"Signed {c.client}: {Js.S(PerDay(c.terms.inPerDay))} deliveries and {Js.S(PerDay(c.terms.outPerDay))} orders a day.", contract = c };
        }

        public static ContractResult DeclineOffer(SimContext ctx, string offerId)
        {
            var book = ctx.s.contracts;
            int i = book.offers.FindIndexOf(o => o.id == offerId);
            var offer = book.offers.At(i);
            if (offer == null) return new ContractResult { ok = false, message = "That offer is no longer open." };
            book.offers.RemoveAt(i);
            if (!string.IsNullOrEmpty(offer.renewalOf)) return new ContractResult { ok = true, message = $"{offer.client}'s contract will end with its term." };
            return new ContractResult { ok = true, message = $"Declined {offer.client}." };
        }

        /// <summary>Cancel fee for a contract: half a day of its expected revenue, at least the minimum.</summary>
        public static double CancelFee(Contract c) => Math.Max(SLA.cancelFeeMin, JsMath.Round((DailyValue(c.terms) * SLA.cancelFeeDays) / 50) * 50);

        public static ContractResult CancelContract(SimContext ctx, string id)
        {
            var s = ctx.s;
            var c = s.contracts.active[id];
            if (c == null || c.status != ContractStatus.active) return new ContractResult { ok = false, message = "That contract is not running." };
            double fee = CancelFee(c);
            Helpers.Spend(ctx, fee, $"Cancelled {c.client}", LedgerKind.fee);
            Helpers.AdjustReputation(s, SLA.cancelledRep, ReputationCause.clients);
            var cs = Remember(s, c.client);
            cs.cancelled++;
            cs.awayUntil = s.time + STANDING.awayDaysCancelled * DAY_SIM_SECONDS;
            EndContract(ctx, c, ContractStatus.cancelled);
            return new ContractResult { ok = true, message = $"Cancelled {c.client}: ${Format.FmtInt(fee)} fee. Booked trucks still come." };
        }

        /// <summary>End a running contract now, as the real business does when a client fails or is put on stop: no fee, no reputation.</summary>
        public static void EndAs(SimContext ctx, Contract c, ContractStatus status) => EndContract(ctx, c, status);

        static void EndContract(SimContext ctx, Contract c, ContractStatus status)
        {
            var s = ctx.s;
            var book = s.contracts;
            c.status = status;
            c.endedAt = s.time;
            book.active.Remove(c.id);
            book.past.Insert(0, c);
            if (book.past.Count > 6) book.past.RemoveRange(6, book.past.Count - 6);
            book.offers = book.offers.Filter(o => o.renewalOf != c.id);
            RefreshSkus(s);
        }

        /// <summary>Keep the active product list in line with the contracts (new products start without a low-stock alarm).</summary>
        public static void RefreshSkus(GameState s)
        {
            var want = ContractSkus(s);
            foreach (var sku in want) if (!s.activeSkus.Contains(sku) && !s.lowStockAlerted.Contains(sku)) s.lowStockAlerted.Add(sku);
            s.activeSkus = want;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Service level
        // -------------------------------------------------------------------------------------------------------------

        public static double OnTimeShare(Contract c) => c.record.Count > 0 ? (double)c.record.Count(x => x) / c.record.Count : 1;

        /// <summary>
        /// Below the agreed service: more misses than the agreed share allows over the last SLA.window (8 of 10 allows 2),
        /// so the count an offer states holds while the record is still filling up.
        /// </summary>
        public static bool BelowService(Contract c) => c.record.Count(x => !x) > SLA.window - JsMath.Round(c.terms.sla * SLA.window);

        /// <summary>Sim time an opening client starts judging the service (SLA.starterGrace after it was signed).</summary>
        public static double JudgedFrom(Contract c) => c.signedAt + Minutes(SLA.starterGrace);

        /// <summary>An opening client still in its first hours, when no outcome counts towards its service level.</summary>
        public static bool InStarterGrace(GameState s, Contract c) => c.starter && s.time < JudgedFrom(c);

        /// <summary>
        /// An opening client in its first term: poor service brings a warning and costs the renewal, but the client stays to
        /// the end of the term.
        /// </summary>
        public static bool InStarterTerm(GameState s, Contract c) => c.starter && s.time < c.signedAt + c.terms.termDays * DAY_SIM_SECONDS;

        /// <summary>A shipment of a contract finished: judge the client's service level.</summary>
        public static void RecordContractOutcome(SimContext ctx, Shipment sh, bool onTime)
        {
            var s = ctx.s;
            if (string.IsNullOrEmpty(sh.contractId)) return;
            var c = s.contracts.active[sh.contractId] ?? s.contracts.past.FindFirst(k => k.id == sh.contractId);
            if (c == null) return;
            c.shipments++;
            if (onTime) c.onTime++;
            c.revenue += sh.revenueEarned;
            c.penalties += sh.penaltyCharged;
            if (c.status != ContractStatus.active) return;
            // an opening client gives the site time to settle in: nothing before then is judged
            if (InStarterGrace(s, c)) return;
            c.record.Add(onTime);
            if (c.record.Count > SLA.window) c.record.RemoveAt(0);
            if (c.record.Count < SLA.minShipments) return;
            double pct = JsMath.Round(OnTimeShare(c) * 100);
            if (BelowService(c))
            {
                if (c.warnedAt < 0)
                {
                    c.warnedAt = s.time;
                    c.sinceWarning = 0;
                    string then = InStarterTerm(s, c) ? "They stay to the end of this term, but will not renew unless service improves." : $"Improve within {Js.S(GraceFor(s))} shipments or they walk away.";
                    Helpers.Notify(
                        ctx,
                        NotificationSeverity.warning,
                        $"{c.client} is unhappy with the service",
                        $"Only {Js.S(pct)}% of their recent shipments were on time; the contract asks for {Js.S(JsMath.Round(c.terms.sla * 100))}%. {then}",
                        null,
                        true,
                        NotificationLink.contracts);
                    return;
                }
                // an opening client sees its first term out: the shipments it allows to put things right count from then
                if (InStarterTerm(s, c)) return;
                if (++c.sinceWarning >= GraceFor(s))
                {
                    Helpers.AdjustReputation(s, SLA.terminatedRep, ReputationCause.clients);
                    var cs = Remember(s, c.client);
                    cs.walkedOut++;
                    cs.awayUntil = s.time + STANDING.awayDaysWalked * DAY_SIM_SECONDS;
                    Helpers.Notify(ctx, NotificationSeverity.critical, $"{c.client} ended the contract", $"Service stayed below {Js.S(JsMath.Round(c.terms.sla * 100))}% on time. Reputation {Js.S(SLA.terminatedRep)}. They will not offer work again for {Js.S(STANDING.awayDaysWalked)} days, and pay less when they do.", null, true, NotificationLink.contracts);
                    EndContract(ctx, c, ContractStatus.terminated);
                }
            }
            else if (c.warnedAt >= 0)
            {
                c.warnedAt = -1;
                c.sinceWarning = 0;
                Helpers.Notify(ctx, NotificationSeverity.success, $"{c.client} is satisfied again", $"{Js.S(pct)}% of their recent shipments on time.", null, false);
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // The system
        // -------------------------------------------------------------------------------------------------------------

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.tick % 30 != 7) return;
            var book = s.contracts;
            // offers expire; new ones arrive while there is room
            var expired = book.offers.Filter(o => s.time >= o.expiresAt && string.IsNullOrEmpty(o.renewalOf));
            if (expired.Count > 0) book.offers = book.offers.Filter(o => !expired.Contains(o));
            if (s.tutorial.active) return;
            int open = book.offers.Count(o => string.IsNullOrEmpty(o.renewalOf));
            if (s.time >= book.nextOfferAt)
            {
                book.nextOfferAt = s.time + Minutes(Rng.Rand(s, OFFERS.every[0], OFFERS.every[1]) * OfferPace(s));
                // (round 7: four from network level 8 since audit 2.10, Contracts.MaxOpenOffers)
                if (open < MaxOpenOffers(s.progress.level))
                {
                    var offer = MakeOffer(s);
                    if (offer != null)
                    {
                        book.offers.Add(offer);
                        Helpers.Notify(ctx, NotificationSeverity.info, $"Contract offer: {offer.client}", $"{Js.S(PerDay(offer.terms.inPerDay))} deliveries and {Js.S(PerDay(offer.terms.outPerDay))} orders a day, about ${Format.FmtInt(DailyValue(offer.terms))} a day.", null, true, NotificationLink.contracts);
                    }
                }
            }
            // terms: renewals for happy clients, then the end of the term
            foreach (var c in book.active.Values)
            {
                if (c.status != ContractStatus.active) continue;
                if (!c.renewalOffered && s.time >= c.endsAt - Minutes(RENEWAL.lead))
                {
                    c.renewalOffered = true;
                    // (a specialist client renews only while the site still holds its accreditation: AccreditationSystem.Renews)
                    if (c.warnedAt < 0 && !BelowService(c) && AccreditationSystem.Renews(ctx, c))
                    {
                        var renewal = RenewalOffer(s, c);
                        book.offers.Add(renewal);
                        if (renewal.rivalCut != null)
                            Helpers.Notify(ctx, NotificationSeverity.warning, $"{c.client} has put its work out to tender", $"A rival warehouse quoted {Js.S(JsMath.Round(renewal.rivalCut.Value * 1000) / 10)}% less. Renew at that price, or let the contract end in {Js.S(JsMath.Round(RENEWAL.lead / 60))} h.", null, true, NotificationLink.contracts);
                        else Helpers.Notify(ctx, NotificationSeverity.info, $"{c.client} would like to renew", $"Their contract ends in {Js.S(JsMath.Round(RENEWAL.lead / 60))} h.", null, true, NotificationLink.contracts);
                    }
                }
                if (s.time >= c.endsAt)
                {
                    // seen out on target: the client remembers it
                    if (c.warnedAt < 0 && !BelowService(c)) Remember(s, c.client).goodTerms++;
                    Helpers.Notify(ctx, NotificationSeverity.info, $"{c.client}'s contract has ended", "No more trucks will be booked for them.", null, false, NotificationLink.contracts);
                    EndContract(ctx, c, ContractStatus.ended);
                }
            }
            CollectLeftovers(ctx);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Stock left by clients who have gone
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A collection still to be loaded here: booked, being picked or at a door, not yet on the road.</summary>
        public static bool Collecting(Shipment sh) => sh.collection && sh.status != ShipmentStatus.inTransit && sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled;

        /// <summary>
        /// Stock nobody orders any more goes back to the client who owned it, a truckload at a time (to its supplier when no
        /// client on the books had it). Once that contract has been over for COLLECTION.afterMinutes, none of the product is
        /// still on its way into racks with room for it and no order still waits for some, a collection is booked.
        /// </summary>
        static void CollectLeftovers(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            var book = s.contracts;
            var under = new HashSet<string>(ContractSkus(s));
            // (round 8: an outside firm's stock stays while its spot job runs: SpotWork)
            under.UnionWith(SpotWork.HeldSkus(s));
            var open = new List<Shipment>();
            foreach (var sh in s.shipments.Values)
            {
                // one called off while its truck was driving: the truck goes once it stops
                if (sh.collection && sh.status == ShipmentStatus.cancelled && !string.IsNullOrEmpty(sh.truckId) && s.trucks[sh.truckId] != null) SendOffEmpty(ctx, s.trucks[sh.truckId]);
                // (round 8: a trip to the overflow store is no client's collection: Overflow)
                if (!Collecting(sh) || sh.overflow != null) continue;
                // (slow stock a running client takes back at the player's ask stays booked: SlowStockSystem)
                if (sh.returned != true && sh.lines.Any(l => under.Contains(l.sku)) && CallOffCollection(ctx, sh)) continue;
                open.Add(sh);
            }
            if (open.Count >= COLLECTION.maxOpen) return;
            // what an order could take: in a rack, on no order, not being moved
            var freeKeys = new List<string>();
            var free = new Dictionary<string, int>();
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (under.Contains(p.sku) || !string.IsNullOrEmpty(p.shipmentId) || !string.IsNullOrEmpty(p.taskId) || !(p.loc is PalletInSlot ps) || L.slots[ps.slotId]?.kind != SlotKind.rack) continue;
                if (!free.ContainsKey(p.sku))
                {
                    free[p.sku] = 0;
                    freeKeys.Add(p.sku);
                }
                free[p.sku]++;
            }
            if (free.Count == 0) return;
            var waiting = new HashSet<string>();
            foreach (var sh in open) foreach (var l in sh.lines) waiting.Add(l.sku);
            // the client's last orders still short of the product take what comes in
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (sh.type != ShipmentType.outbound || sh.@short <= 0 || sh.status == ShipmentStatus.delivered || sh.status == ShipmentStatus.cancelled) continue;
                foreach (var l in sh.lines) if (sh.palletIds.Count(id => s.pallets[id]?.sku == l.sku) < l.pallets) waiting.Add(l.sku);
            }
            // and its last deliveries come in first, so one truck takes the lot: unless no rack has room for them
            var inv = Helpers.ComputeInventory(s, L);
            bool Room(string sku) => L.rackSlotIds.Any(id => Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], sku));
            Contract Owner(string sku) => book.past.FindFirst(c => c.skus.Contains(sku));
            var candidates = freeKeys.Filter(sku =>
            {
                if (waiting.Contains(sku) || ((inv[sku]?.incoming ?? 0) > 0 && Room(sku))) return false;
                var c = Owner(sku);
                return c == null || s.time - c.endedAt >= Minutes(COLLECTION.afterMinutes);
            });
            candidates.StableSort((a, b) =>
            {
                double d = free[b] - free[a];
                return d != 0 ? d : string.CompareOrdinal(a, b);
            });
            if (candidates.Count == 0) return;
            string nsku = candidates[0];
            int pallets = free[nsku];
            var owner = Owner(nsku);
            // spaced out behind a collection already on its way
            double after = s.time;
            foreach (var sh in open) after = Math.Max(after, sh.eta);
            // the owner's trucks and places, at the handling fee; stock whose contract has dropped off the books has no
            // client to name, so it goes back to its supplier on spot terms
            Booking booking;
            if (owner != null) booking = ScheduleSystem.ContractBooking(owner);
            else
            {
                booking = ScheduleSystem.SpotBooking(s);
                booking.client = Carriers.SUPPLIERS.TryGetValue(Products.Product(nsku).category, out var sup) && sup.Length > 0 ? sup[0] : "Generic Supply";
            }
            var b2 = booking.Copy();
            b2.rateOut = COLLECTION.feePerPallet;
            b2.expressShare = 0;
            string id = ScheduleSystem.ScheduleOutbound(ctx, new OutboundOpts
            {
                booking = b2,
                sku = nsku,
                pallets = pallets,
                priority = Priority.standard,
                etaMinutes = open.Count > 0 ? Format.GameMinutes(after - s.time) + COLLECTION.stagger : (double?)null,
                allowanceMinutes = COLLECTION.windowMinutes,
                collection = true,
            });
            var shc = id != null ? s.shipments[id] : null;
            if (shc == null) return;
            string who = owner != null ? $"{shc.customer} takes it away and pays" : $"it goes back to its supplier, {shc.customer}, which pays";
            Helpers.Notify(
                ctx,
                NotificationSeverity.info,
                $"Collection booked: {Format.Plural(shc.totalPallets, "pallet")} of {Products.Product(nsku).name}",
                $"No client here orders it any more, so {who} ${Js.S(COLLECTION.feePerPallet)} a pallet for the handling. Truck due {Format.ClockString(shc.eta)}.",
                new EntityRef(EntityKind.shipment, shc.id),
                false);
        }

        /// <summary>
        /// The product is under contract again, so its stock stays: a collection that has not started loading is called
        /// off. One already loading leaves with what it has (false).
        /// </summary>
        static bool CallOffCollection(SimContext ctx, Shipment sh)
        {
            var s = ctx.s;
            if (sh.loaded > 0 || s.tasks.Some(k => k.shipmentId == sh.id && k.status == TaskStatus.active && k.to is EndpointTruck)) return false;
            var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
            if (t != null && !t.spawned) s.trucks.Remove(t.id);
            sh.status = ShipmentStatus.cancelled;
            foreach (var pid in sh.palletIds)
            {
                var p = s.pallets[pid];
                if (p != null && p.shipmentId == sh.id && !(p.loc is PalletOnTruck)) p.shipmentId = null;
            }
            // so a truck that reaches its door before it is sent off is given none of them to load
            sh.palletIds = sh.palletIds.Filter(pid => s.pallets[pid]?.loc is PalletOnTruck);
            foreach (var k in s.tasks.Values) if (k.shipmentId == sh.id && k.status == TaskStatus.pending) TaskSystem.CancelTask(s, k);
            if (t != null && t.spawned) SendOffEmpty(ctx, t);
            string names = string.Join(" and ", sh.lines.Map(l => Products.Product(l.sku).name));
            Helpers.Record(ctx, NotificationSeverity.info, $"Collection {sh.id} called off", $"A client here orders {names} again, so the stock stays.", new EntityRef(EntityKind.shipment, sh.id));
            return true;
        }

        /// <summary>A called-off collection's truck leaves empty from the gate, staging or its door (nothing yet while it drives).</summary>
        static void SendOffEmpty(SimContext ctx, Truck t)
        {
            string rest = TruckSystem.TruckAtRest(t);
            if (rest == TruckSystem.AtDock) DockSystem.FinishAtDock(ctx, t);
            else if (!string.IsNullOrEmpty(rest)) TruckSystem.SendToExit(ctx, t);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Workload estimate
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>Forklifts crewed in the rush hours: the thinner of the day and evening rosters (every forklift when every one is crewed).</summary>
        static int WorkingFleet(GameState s)
        {
            int all = s.forklifts.Count;
            if (s.staffing.roster.autoCrew) return all;
            return Math.Max(1, Math.Min(all, Math.Min(StaffSystem.Wanted(s, ShiftId.day, StaffRole.@operator), StaffSystem.Wanted(s, ShiftId.evening, StaffRole.@operator))));
        }

        /// <summary>How busy the site's contracts keep it (plus `extra` terms being considered).</summary>
        public static Workload WorkloadOf(GameState s, ContractTerms extra = null)
        {
            var terms = new List<ContractTerms>();
            foreach (var c in s.contracts.active.ValuesInPlace) if (c.status == ContractStatus.active) terms.Add(c.terms);
            if (extra != null) terms.Add(extra);
            double moves = 0;
            // With a sorting area a delivery a forklift unloads goes into a sort lane and is put away from there: two trips
            // a pallet. One that rides a conveyor takes only the put-away. Deliveries go to the conveyor docks and to docks
            // open to both, in proportion.
            var docksNow = s.docks.Values;
            int belts = docksNow.Count(d => d.conveyor == DockConveyor.fitted);
            int both = docksNow.Count(d => d.conveyor == null && d.mode == DockMode.any);
            double conveyed = belts != 0 ? (double)belts / (belts + both) : 0;
            double forkliftIn = Sites.EffectiveFixtures(s).sortingArea ? WORKLOAD.sortedInboundMoves : 1;
            // at the hub the sorters push every cage from the chute bank to a holding row: no forklift move until the pick
            bool hub = s.building?.hub == true;
            double inboundMoves = hub ? 0 : conveyed + (1 - conveyed) * forkliftIn;
            double inPerPallet = conveyed * WORKLOAD.conveyorPerPallet + (1 - conveyed) * WORKLOAD.dockPerPallet;
            double inMinutes = 0;
            double outMinutes = 0;
            foreach (var t in terms)
            {
                double pOut = OutboundPallets(t.pallets);
                // in steady state deliveries carry what the orders take (smaller loads, same number of trucks)
                double pIn = Math.Min(InboundPallets(t.pallets), (t.outPerDay * pOut) / Math.Max(0.1, t.inPerDay));
                moves += (t.inPerDay * pIn * inboundMoves + t.outPerDay * pOut * WORKLOAD.outboundMoves) / 24;
                inMinutes += t.inPerDay * UnloadMinutes(hub, pIn, inPerPallet);
                outMinutes += t.outPerDay * LoadMinutes(hub, pOut);
            }
            double dockMinutes = inMinutes + outMinutes;
            int n = WorkingFleet(s);
            double speed = (1 + 0.04 * s.upgrades.Get(UpgradeId.forkliftSpeed)) * (s.upgrades.Get(UpgradeId.automatedSorting) > 0 ? 1.05 : 1);
            double capacity = WORKLOAD.movesPerHour * JsMath.Pow(n, WORKLOAD.fleetExponent) * speed;
            var fixtures = Sites.EffectiveFixtures(s);
            int docks = fixtures.docks + fixtures.inDocks;
            double forklifts = capacity > 0 ? moves / capacity : 1;
            // the doors as a whole, and each kind of truck at the doors it may use
            double day = 24 * 60 * WORKLOAD.dockUsable;
            int takesIn = docksNow.Count(d => d.conveyor == DockConveyor.fitted || (d.conveyor == null && d.mode != DockMode.outbound));
            int takesOut = docksNow.Count(d => d.conveyor == null && d.mode != DockMode.inbound);
            double docksIn = inMinutes != 0 ? inMinutes / (Math.Max(1, takesIn) * day) : 0;
            double docksOut = outMinutes != 0 ? outMinutes / (Math.Max(1, takesOut) * day) : 0;
            double dockShare = Math.Max(Math.Max(dockMinutes / (docks * day), docksIn), docksOut);
            // a hub's sorters push every cage to a holding row as well as scan it: the thinnest shift's crew against the
            // day's deliveries (CAPACITY.hubSorterPerHour is the audit's pace)
            double sorters = 0;
            if (hub)
            {
                double minSorters = double.PositiveInfinity;
                foreach (var kv in s.staffing.roster.counts) minSorters = Math.Min(minSorters, kv.Value.TryGetValue(FloorRole.sorter, out var v) ? v : double.NaN);
                double crew = Math.Max(1, minSorters);
                double cagesPerDay = 0;
                foreach (var t in terms) cagesPerDay += t.inPerDay * Math.Min(InboundPallets(t.pallets), (t.outPerDay * OutboundPallets(t.pallets)) / Math.Max(0.1, t.inPerDay));
                sorters = cagesPerDay / (crew * CAPACITY.hubSorterPerHour * 24 * WORKLOAD.dockUsable);
            }
            double overall = Math.Max(Math.Max(forklifts, dockShare), sorters);
            return new Workload
            {
                forklifts = forklifts,
                docks = dockShare,
                docksIn = docksIn,
                docksOut = docksOut,
                sorters = sorters,
                overall = overall,
                peakForklifts = forklifts * PEAK_LOAD,
                peakDocks = dockShare * PEAK_LOAD,
                peak = overall * PEAK_LOAD,
                movesPerHour = moves,
                capacityPerHour = capacity,
            };
        }

        /// <summary>For the tests and debug tools: pick an open offer (the first).</summary>
        public static ContractOffer FirstOffer(GameState s) => s.contracts.offers.At(0);

        /// <summary>Debug: put a fresh offer on the table now.</summary>
        public static ContractOffer ForceOffer(SimContext ctx)
        {
            var offer = MakeOffer(ctx.s);
            if (offer != null) ctx.s.contracts.offers.Add(offer);
            return offer;
        }
    }
}
