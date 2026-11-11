using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.UiModel
{
    public sealed class OfferCard
    {
        public string id;
        public string client;
        public string category;
        /// <summary>"Medium", or "Renewal".</summary>
        public string badge;
        public bool renewal;
        public List<string> products;
        public string flows;
        public string pallets;
        public string trucks;
        public string windows;
        public string pay;
        public string daily;
        /// <summary>"≈1,100 XP a day on time".</summary>
        public string xp;
        public string sla;
        public string term;
        public string expiresIn;
        /// <summary>Urgent when it expires within the hour.</summary>
        public bool expiring;
        /// <summary>What the site lacks to take it ('' when nothing).</summary>
        public string missing;
        /// <summary>The capacity forecast now and if accepted (a renewal: on its new terms), and a line on what it does.</summary>
        public CapacityView capacity;
        public string impact;
        public Tone impactTone;
        /// <summary>What the client remembers of the company (ContractSystem.StandingText), and whether it is to its credit; null with nothing to say.</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public string standing;
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)] public bool standingGood;
        /// <summary>A career that keeps the real books (Config/Business): the client's credit rating and payment terms; null otherwise.</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public string credit;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public Tone? creditTone;
        /// <summary>A renewal put out to tender (the real business): what the rival quoted; null otherwise.</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public string tender;
    }

    /// <summary>
    /// How an offer can be signed and its counter-offer (ContractSystem.TermsFor, CounterOffer): a view of its own, apart
    /// from OfferCard, which the view tests compare with the original game's.
    /// </summary>
    public sealed class OfferTermsView
    {
        /// <summary>A new offer's three ways to sign it, as offered first: null for a renewal, which is signed on its running terms.</summary>
        public List<TermsOption> choices;
        /// <summary>
        /// The counter-offer: null while it can still be asked (a new offer), or what the client said ("Agreed: 8% more a
        /// pallet", "Half way: 4% more a pallet", "Said no: answer within the hour"); and the chance it says yes, for its hint.
        /// </summary>
        public string counter;
        public bool canCounter;
        public double counterChance;
    }

    /// <summary>One way to sign an offer: its name, the on-time share it asks, its pay and what it is worth a day.</summary>
    public sealed class TermsOption
    {
        public TermsChoice choice;
        public string label;
        public string sla;
        public string pay;
        public string daily;
    }

    public sealed class OffPeakLine
    {
        public bool on;
        public bool wants;
        public string text;
        public string change;
        public string hint;
    }

    public sealed class ContractCard
    {
        public string id;
        /// <summary>Off-peak deliveries: where they stand, what is asked for, the change waiting for midnight; null for a client with no deliveries.</summary>
        public OffPeakLine offPeak;
        public string client;
        public string category;
        public bool starter;
        public List<string> products;
        public string flows;
        public string pay;
        public string daily;
        public double slaTarget;
        public int recentOnTime;
        public int recentTotal;
        public double recentShare;
        public bool warned;
        public string status;
        /// <summary>Clock time an opening client starts judging the service, while it has not yet (null otherwise).</summary>
        public string judgedFrom;
        public int graceLeft;
        public bool staysTerm;
        public Tone tone;
        public int shipments;
        public string revenue;
        public string penalties;
        public string endsIn;
        public bool renewalOffered;
        public string cancelFee;
    }

    public sealed class PastCard
    {
        public string id;
        public string client;
        public string outcome;
        public Tone tone;
    }

    public sealed class ContractsView
    {
        public CapacityView load;
        public List<OfferCard> offers = new List<OfferCard>();
        public List<ContractCard> active = new List<ContractCard>();
        public List<PastCard> past = new List<PastCard>();
        /// <summary>Daily value of the running contracts.</summary>
        public string dailyTotal;
        /// <summary>"Level 2 · offers up to Medium".</summary>
        public string reach;
        /// <summary>"New clients pay 7% more (reputation 72)".</summary>
        public string payNote;
        /// <summary>When the next offer is likely ('' when the table is full).</summary>
        public string nextOffer;
    }

    /// <summary>
    /// View models for the Contracts tab (the original `ui-model/contracts.ts`): the site's capacity forecast, open offers
    /// (with what each would do to it) and running contracts with their service level.
    /// </summary>
    public static class ContractViews
    {
        static readonly Dictionary<TruckKind, string> KIND_NAME = new Dictionary<TruckKind, string> { [TruckKind.van] = "vans", [TruckKind.box] = "lorries", [TruckKind.semi] = "artics" };

        static string TrucksText(List<TruckKind> kinds)
        {
            var uniq = new List<string>();
            foreach (var k in kinds)
                if (!uniq.Contains(KIND_NAME[k])) uniq.Add(KIND_NAME[k]);
            return string.Join(", ", uniq);
        }

        /// <summary>"9 deliveries + 10 orders a day".</summary>
        public static string FlowsText(ContractTerms t) => $"{Js.S(ContractSystem.PerDay(t.inPerDay))} deliveries + {Js.S(ContractSystem.PerDay(t.outPerDay))} orders a day";

        sealed class TermsLines
        {
            public string pallets, trucks, windows, pay, daily, sla;
        }

        static TermsLines Lines(ContractTerms t) => new TermsLines
        {
            pallets = $"{t.pallets[0]}–{t.pallets[1]} pallets a truck (≈{Js.S(JsMath.Round(ContractSystem.MeanPallets(t)))})",
            trucks = TrucksText(t.truckKinds),
            // an order's window runs to the exit gate: its truck must pull out of the dock the drive out of the yard sooner
            windows = $"unload within {Format.FmtDuration(t.unloadWindow)} · orders leave within {Format.FmtDuration(t.loadWindow - Format.GameMinutes(EXIT_ALLOWANCE))} · both +{Js.S(STANDARD.perPallet)} min a pallet over {Js.S(STANDARD.basePallets)}{(t.expressShare >= 0.05 ? $" · {Js.S(JsMath.Round(t.expressShare * 100))}% express" : "")}",
            pay = $"{FixedText(t)}${Js.S(t.rateIn)} in · ${Js.S(t.rateOut)} out per pallet",
            daily = Format.FmtMoney(ContractSystem.DailyValue(t)),
            // the share and the count it asks for over the shipments judged (8 of the last 10)
            sla = $"{Js.S(JsMath.Round(t.sla * 100))}% on time ({Js.S(JsMath.Round(t.sla * SLA.window))} of the last {SLA.window})",
        };

        /// <summary>"$300 a day fixed + " for terms priced the real way (Config/Business PRICING); "" for a per-pallet contract.</summary>
        static string FixedText(ContractTerms t) => t.fixedPerDay > 0 ? $"{Format.FmtMoney(t.fixedPerDay.Value)} a day fixed + " : "";

        /// <summary>A client's credit and terms, for an offer in a career that keeps the real books; null otherwise.</summary>
        static string CreditText(GameState s, string client, out Tone? tone)
        {
            tone = null;
            if (!Business.On(s)) return null;
            var r = Business.Rating(s, client);
            int days = Business.TermsDays(client);
            tone = r == CreditRating.A ? Tone.good : r == CreditRating.B ? Tone.neutral : Tone.warn;
            return $"{r} rating, {Business.RatingWords(r)} · invoices due {Format.Plural(days, "day")} after the work{(r == CreditRating.C ? " · pays a twentieth more for the risk" : "")}";
        }

        static List<string> ProductNames(List<string> skus) => skus.Map(k => Products.Product(k).name);

        /// <summary>Time left: minutes and hours, or days and hours from two days up ("under a minute" at the very end, never "0 min").</summary>
        public static string Remaining(double simDelta)
        {
            double m = Math.Max(0, Format.GameMinutes(simDelta));
            if (JsMath.Round(m) < 1) return "under a minute";
            if (m < 48 * 60) return Format.FmtDuration(m);
            double h = JsMath.Round(m / 60);
            return h % 24 != 0 ? $"{Js.S(Math.Floor(h / 24))} d {Js.S(h % 24)} h" : $"{Js.S(h / 24)} d";
        }

        public static OfferCard Offer(GameState s, ContractOffer o, CapacityForecastResult now = null)
        {
            now ??= CapacityForecast.Forecast(s);
            var lines = Lines(o.terms);
            var renewalOf = !string.IsNullOrEmpty(o.renewalOf) ? s.contracts.active[o.renewalOf] : null;
            // a renewal replaces the running terms rather than adding to them
            var weighed = Capacity.Offer(s, renewalOf != null ? new ForecastChange { replace = new ForecastReplace { contractId = renewalOf.id, terms = o.terms } } : new ForecastChange { add = new ForecastAdd { terms = o.terms, skus = o.skus } }, now);
            return new OfferCard
            {
                id = o.id,
                client = o.client,
                category = o.category,
                badge = !string.IsNullOrEmpty(o.renewalOf) ? "Renewal" : Config.Contracts.TierDef(o.tier).label,
                renewal = !string.IsNullOrEmpty(o.renewalOf),
                products = ProductNames(o.skus),
                flows = FlowsText(o.terms),
                pallets = lines.pallets,
                trucks = lines.trucks,
                windows = lines.windows,
                pay = lines.pay,
                daily = lines.daily,
                sla = lines.sla,
                // what the client is worth towards the next network level, the way the money is shown: every shipment on time
                xp = $"≈{Format.FmtInt(JsMath.Round(ContractSystem.DailyXp(o.terms) / 10) * 10)} XP a day on time",
                term = $"term {Format.Plural(o.terms.termDays, "day")}",
                expiresIn = Remaining(o.expiresAt - s.time),
                expiring = Format.GameMinutes(o.expiresAt - s.time) < 60,
                missing = ContractSystem.MissingFor(s, o.skus),
                capacity = weighed.view,
                impact = weighed.summary,
                impactTone = weighed.tone,
                standing = ContractSystem.StandingText(s.progress, o.client),
                standingGood = ContractSystem.StandingPay(s.progress, o.client) > 1,
                credit = CreditText(s, o.client, out var creditTone),
                creditTone = creditTone,
                tender = o.rivalCut != null ? $"Put out to tender: a rival quoted {Js.S(JsMath.Round(o.rivalCut.Value * 1000) / 10)}% less, so the renewal is priced to match. Decline and the contract ends with its term." : null,
            };
        }

        /// <summary>How an offer can be signed, and where its counter-offer stands.</summary>
        public static OfferTermsView OfferTerms(GameState s, ContractOffer o)
        {
            bool renewal = !string.IsNullOrEmpty(o.renewalOf);
            return new OfferTermsView
            {
                choices = renewal ? null : Choices(o),
                counter = o.counter == null ? null : o.counter == "yes" ? $"Agreed: {Js.S(JsMath.Round((COUNTER.ask - 1) * 100))}% more a pallet" : o.counter == "half" ? $"Half way: {Js.S(JsMath.Round((COUNTER.half - 1) * 100))}% more a pallet" : "Said no: answer within the hour",
                canCounter = !renewal && o.counter == null,
                counterChance = !renewal && o.counter == null ? JsMath.Round(ContractSystem.CounterChance(s, o.client) * 100) / 100 : 0,
            };
        }

        /// <summary>The three ways to sign a new offer, as offered first.</summary>
        static List<TermsOption> Choices(ContractOffer o)
        {
            var list = new List<TermsOption>();
            foreach (var (choice, name) in new[] { (TermsChoice.standard, "As offered"), (TermsChoice.strict, "Strict"), (TermsChoice.relaxed, "Relaxed") })
            {
                var t = ContractSystem.TermsFor(o, choice);
                list.Add(new TermsOption
                {
                    choice = choice,
                    label = name,
                    sla = $"{Js.S(JsMath.Round(t.sla * 100))}% on time",
                    pay = $"{FixedText(t)}${Js.S(t.rateIn)} in · ${Js.S(t.rateOut)} out",
                    daily = Format.FmtMoney(ContractSystem.DailyValue(t)),
                });
            }
            return list;
        }

        public static ContractCard Card(GameState s, Contract c)
        {
            double share = ContractSystem.OnTimeShare(c);
            int recentOnTime = c.record.Count(x => x);
            int judged = c.record.Count;
            bool warned = c.warnedAt >= 0;
            bool settling = ContractSystem.InStarterGrace(s, c);
            // nothing judged yet is not on target either: a neutral pill until the first judged shipment
            var tone = warned ? Tone.bad : judged >= 4 && share < c.terms.sla ? Tone.warn : judged > 0 ? Tone.good : Tone.neutral;
            // an opening client past its first hours has run since the site opened: not new while its first judged shipment is to come
            string status = warned ? "Unhappy" : tone == Tone.warn ? "Slipping" : judged > 0 ? "On target" : settling ? "Settling in" : c.starter ? "Not judged yet" : "New";
            return new ContractCard
            {
                id = c.id,
                client = c.client,
                category = c.category,
                starter = c.starter,
                products = ProductNames(c.skus),
                flows = FlowsText(c.terms),
                pay = Lines(c.terms).pay,
                daily = Format.FmtMoney(ContractSystem.DailyValue(c.terms)),
                slaTarget = JsMath.Round(c.terms.sla * 100),
                recentOnTime = recentOnTime,
                recentTotal = judged,
                recentShare = JsMath.Round(share * 100),
                warned = warned,
                status = status,
                judgedFrom = settling ? Format.ClockString(ContractSystem.JudgedFrom(c)) : null,
                graceLeft = warned ? Math.Max(0, SLA.grace - c.sinceWarning) : 0,
                staysTerm = ContractSystem.InStarterTerm(s, c),
                tone = tone,
                shipments = c.shipments,
                revenue = Format.FmtMoney(c.revenue),
                penalties = Format.FmtMoney(c.penalties),
                endsIn = Remaining(c.endsAt - s.time),
                renewalOffered = s.contracts.offers.Any(o => o.renewalOf == c.id),
                cancelFee = Format.FmtMoney(ContractSystem.CancelFee(c)),
                offPeak = OffPeakOf(c),
            };
        }

        /// <summary>The client's delivery agreement in words, what the player can ask for, and when a change takes effect.</summary>
        static OffPeakLine OffPeakOf(Contract c)
        {
            if (c.terms.inPerDay <= 0) return null;
            string pct = Js.S(JsMath.Round(OFF_PEAK.discount * 100));
            bool on = c.terms.offPeak == true;
            string change = c.offPeakChange != null ? $"from midnight: {(c.offPeakChange.on ? $"off-peak (−{pct}%)" : "any time")}" : "";
            return new OffPeakLine
            {
                on = on,
                wants = c.offPeakChange != null ? c.offPeakChange.on : on,
                text = on ? $"Deliveries off-peak, outside {OffPeak.RushWords()} (−{pct}% a pallet in)" : "Deliveries at any time",
                change = change,
                hint = $"Off-peak: the client books no delivery that would arrive {OffPeak.RushWords()}, and sends them at the other hours instead, for {pct}% less a pallet delivered. A change starts at midnight and holds for the day.",
            };
        }

        static (string text, Tone tone) Outcome(ContractStatus st)
        {
            switch (st)
            {
                case ContractStatus.terminated: return ("Ended by the client (poor service)", Tone.bad);
                case ContractStatus.cancelled: return ("Cancelled by you", Tone.warn);
                default: return ("Term ended", Tone.neutral);
            }
        }

        public static ContractsView View(GameState s)
        {
            var now = CapacityForecast.Forecast(s);
            var active = s.contracts.active.Values.Filter(c => c.status == ContractStatus.active);
            active.StableSort((a, b) =>
            {
                int w = (b.warnedAt >= 0 ? 1 : 0) - (a.warnedAt >= 0 ? 1 : 0);
                return w != 0 ? w : a.signedAt - b.signedAt;
            });
            double daily = 0;
            foreach (var c in active) daily += ContractSystem.DailyValue(c.terms);
            int level = s.progress.level;
            double pay = PayForReputation(s.reputation) - 1;
            int open = s.contracts.offers.Count(o => string.IsNullOrEmpty(o.renewalOf));
            var offers = new List<ContractOffer>(s.contracts.offers);
            offers.StableSort((a, b) =>
            {
                int r = (!string.IsNullOrEmpty(b.renewalOf) ? 1 : 0) - (!string.IsNullOrEmpty(a.renewalOf) ? 1 : 0);
                return r != 0 ? r : a.expiresAt - b.expiresAt;
            });
            int tier = Warehouse.SiteTier(s, level);
            var v = new ContractsView
            {
                load = Capacity.View(s, now),
                offers = offers.Map(o => Offer(s, o, now)),
                active = active.Map(c => Card(s, c)),
                past = s.contracts.past.Map(c =>
                {
                    var o = Outcome(c.status);
                    return new PastCard { id = c.id, client = c.client, outcome = o.text, tone = o.tone };
                }),
                dailyTotal = Format.FmtMoney(daily),
                // a building smaller than a distribution centre caps the offers below what the level would bring
                reach = $"Level {level} · offers up to {Config.Contracts.TierDef(tier).label}{(tier < Config.Contracts.TopTier(level) ? $" (grow the {Warehouse.SizeDef(Warehouse.SiteSize(s)).name.ToLowerInvariant()} for bigger)" : "")}",
                payNote = $"New clients pay {Js.S(Math.Abs(JsMath.Round(pay * 100)))}% {(pay >= 0 ? "more" : "less")} (reputation {Js.S(JsMath.Round(s.reputation))})",
                nextOffer = open < Config.Contracts.MaxOpenOffers(level) && !s.tutorial.active ? $"about {Remaining(Math.Max(s.contracts.nextOfferAt - s.time, 15 * SIM_SECONDS_PER_GAME_MINUTE))}" : "",
            };
            return v;
        }
    }
}
