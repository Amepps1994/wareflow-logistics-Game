using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Features5
{
    /// <summary>
    /// Accreditations and audits (round 5, new features): five schemes, each booked site by site, an auditor's working day
    /// graded on what the site's own counters show, a certificate that runs, warns, lapses and renews, and what a
    /// certificate does to the work offered. A site that never books an audit is offered and priced exactly as before.
    /// </summary>
    public class AccreditationTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        static Network Career(int level = 1, double cash = 200000, bool unit = true)
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = unit });
            st.economy.cash = cash;
            var n = new Network(new List<GameState> { st });
            n.progress.level = level;
            return n;
        }

        static GameCommands Cmd(Network n) => new GameCommands(() => n.Active);

        /// <summary>Put the auditor on site and take them through their day with the counters as the test sets them.</summary>
        static AuditRecord Audit(Network n, string scheme, System.Action<GameState> during, bool unannounced = false)
        {
            var s = n.Active.state;
            var r = Cmd(n).BookAudit(scheme, unannounced);
            Assert.True(r.ok, r.message);
            var a = AccreditationSystem.AuditAt(n.progress, s.siteId);
            s.time = a.at;
            s.day = Format.DayOf(s.time);
            n.CheckAccreditation();
            Assert.True(a.started);
            during(s);
            s.time = a.until;
            n.CheckAccreditation();
            Assert.Null(AccreditationSystem.AuditAt(n.progress, s.siteId));
            return n.progress.accreditation.history.Last();
        }

        static void Shipments(GameState s, int done, int late, int perfect = -1)
        {
            s.metrics.completedToday += done;
            s.metrics.lateToday += late;
            s.metrics.perfectToday = (s.metrics.perfectToday ?? 0) + (perfect < 0 ? done - late : perfect);
        }

        [Fact(DisplayName = "five schemes, each with its specialist client and its goods, which nothing else stocks")]
        public void TheSchemes()
        {
            Assert.Equal(5, Accreditation.SCHEMES.Count);
            Assert.Equal(5, Accreditation.SCHEMES.Select(d => d.id).Distinct().Count());
            foreach (var d in Accreditation.SCHEMES)
            {
                var c = Clients.ClientDef(d.client);
                Assert.NotNull(c);
                Assert.Same(d, Accreditation.OfClient(c.name));
                Assert.Contains(c.skus[0], Accreditation.SPECIALIST_SKUS);
                Assert.True(d.fee > 0 && d.premium > 0 && d.checks.Length > 0 && d.blurb.EndsWith("."));
                foreach (var x in d.strict) Assert.Contains(x, d.checks);
                if (d.needsScheme != null) Assert.NotNull(Accreditation.ById(d.needsScheme));
                if (d.needsResearch != null) Assert.NotNull(Research.ById(d.needsResearch));
            }
            // the specialist goods: only their own clients carry them, and no site opens with them
            foreach (var sku in Accreditation.SPECIALIST_SKUS)
            {
                Assert.NotNull(Products.Product(sku));
                Assert.All(Clients.CLIENTS.Where(c => c.skus.Contains(sku)), c => Assert.NotNull(Accreditation.OfClient(c.name)));
                Assert.All(Sites.SITES, site => Assert.False(site.stock.ContainsKey(sku)));
                Assert.True(Products.SKU_COLORS.ContainsKey(sku));
                Assert.True(Carriers.SUPPLIERS.ContainsKey(Products.Product(sku).category));
            }
        }

        [Fact(DisplayName = "grades: AA to D by points (a major is four), three majors or too many points fail")]
        public void Grades()
        {
            Assert.Equal("AA", Accreditation.GradeFor(0, 0));
            Assert.Equal("AA", Accreditation.GradeFor(0, 1));
            Assert.Equal("A", Accreditation.GradeFor(0, 3));
            Assert.Equal("B", Accreditation.GradeFor(1, 1));
            Assert.Equal("C", Accreditation.GradeFor(1, 4));
            Assert.Equal("D", Accreditation.GradeFor(2, 3));
            Assert.Null(Accreditation.GradeFor(2, 4));
            Assert.Null(Accreditation.GradeFor(3, 0));
            Assert.Equal("AA+", Accreditation.GradeText("AA", true));
            Assert.Equal(Accreditation.VALID_DAYS_D, Accreditation.ValidDays("D"));
            Assert.Equal(Accreditation.REP_AA + Accreditation.REP_UNANNOUNCED, Accreditation.RepFor("AA", true));
            Assert.Equal(0, Accreditation.RepFor(null, true));
        }

        [Fact(DisplayName = "with no certificate: no specialist client in the pool, every price as it was, nothing in the save")]
        public void NothingWithoutACertificate()
        {
            var n = Career(4);
            var s = n.Active.state;
            foreach (var c in Clients.CLIENTS)
                Assert.Equal(Accreditation.OfClient(c.name) == null, AccreditationSystem.Opens(s, c));
            foreach (var c in Clients.CLIENTS.Where(c => Accreditation.OfClient(c.name) == null))
            {
                Assert.Equal(1, AccreditationSystem.PayFactor(s, c.name, c.category, out var scheme));
                Assert.Null(scheme);
            }
            var o = new ContractOffer { client = "Sunvale Grocers", category = "Grocery", terms = new ContractTerms { rateIn = 40, rateOut = 50 } };
            string before = Json.Stringify(o);
            AccreditationSystem.Price(s, o);
            Assert.Equal(before, Json.Stringify(o));
            // an hour of play makes many offers, none from a specialist, and writes no accreditation record
            for (int i = 0; i < 30 * 60 * 6; i++) n.Tick();
            Assert.Null(n.progress.accreditation);
            Assert.DoesNotContain(s.contracts.offers, x => Accreditation.OfClient(x.client) != null || x.scheme != null);
            Assert.DoesNotContain("accreditation", Json.Stringify(n.progress));
        }

        [Fact(DisplayName = "booking: what a scheme needs first, the fee paid as a fee, the auditor at 08:00 the next morning")]
        public void Booking()
        {
            var n = Career(1, 200000);
            var s = n.Active.state;
            var brcgs = Accreditation.ById("brcgs");
            Assert.Equal("Opens at network level 2.", AccreditationSystem.Blocker(s, brcgs));
            n.progress.level = 2;
            Assert.Equal("Needs ISO 9001 certificate at this site.", AccreditationSystem.Blocker(s, brcgs));
            Assert.Equal("Needs research: Gate number-plate cameras.", AccreditationSystem.Blocker(s, Accreditation.ById("tapa")));
            var iso = Accreditation.ById("iso9001");
            Assert.Null(AccreditationSystem.Blocker(s, iso));
            double cash = s.economy.cash, fees = s.economy.feesToday;
            var r = Cmd(n).BookAudit("iso9001", false);
            Assert.True(r.ok, r.message);
            Assert.Equal(cash - iso.fee, s.economy.cash);
            Assert.Equal(fees + iso.fee, s.economy.feesToday);
            Assert.Contains(s.economy.ledger, e => e.kind == LedgerKind.fee && e.label == "Audit: ISO 9001");
            var a = AccreditationSystem.AuditAt(n.progress, s.siteId);
            // booked at 08:00 on day 1: the auditor comes at 08:00 on day 2 for eight hours
            Assert.Equal(2, Format.DayOf(a.at));
            Assert.Equal(8, Format.HourOf(a.at), 6);
            Assert.Equal(Accreditation.AUDIT_HOURS * HOUR, a.until - a.at, 6);
            // one audit at a time a site, and the same scheme cannot be booked twice
            Assert.StartsWith("Booked for day 2", AccreditationSystem.Blocker(s, iso));
            Assert.False(Cmd(n).BookAudit("iso9001", true).ok);
        }

        [Fact(DisplayName = "an unannounced auditor comes on one of the next three days between 07:00 and 10:00, the same for the same career")]
        public void Unannounced()
        {
            var days = new HashSet<int>();
            for (int seq = 1; seq <= 40; seq++)
            {
                var s = Career().Active.state;
                double at = AccreditationSystem.ArrivalAt(s, seq, true);
                Assert.Equal(at, AccreditationSystem.ArrivalAt(s, seq, true));
                int day = Format.DayOf(at);
                Assert.InRange(day, s.day + 1, s.day + Accreditation.UNANNOUNCED_DAYS);
                Assert.InRange(Format.HourOf(at), Accreditation.UNANNOUNCED_EARLIEST - 1e-6, Accreditation.UNANNOUNCED_LATEST + 1e-6);
                days.Add(day);
            }
            Assert.True(days.Count >= 2, "the day varies with the audit");
        }

        [Fact(DisplayName = "a clean day earns AA, a certificate for 42 days, reputation, and opens the specialist client")]
        public void ACleanAudit()
        {
            var n = Career();
            var s = n.Active.state;
            double rep = s.reputation = 70;
            var rec = Audit(n, "iso9001", st => Shipments(st, 20, 0));
            Assert.Equal("AA", rec.grade);
            Assert.Equal(0, rec.majors + rec.minors);
            Assert.Equal(20, rec.sampled);
            var cert = AccreditationSystem.Valid(n.progress, s.siteId, "iso9001", s.time);
            Assert.NotNull(cert);
            Assert.Equal(s.time + Accreditation.VALID_DAYS * DAY_SIM_SECONDS, cert.until, 6);
            Assert.Equal(rep + Accreditation.REP_AA, s.reputation, 6);
            Assert.Contains(s.notifications, x => x.title == $"ISO 9001 certificate for {s.siteName}: grade AA");
            // what it opens: the specialist client, at its rate, and the retail trades' premium
            Assert.True(AccreditationSystem.Opens(s, Clients.ClientDef("Castlegate Motors")));
            Assert.Equal(Accreditation.SPECIALIST_PAY, AccreditationSystem.PayFactor(s, "Castlegate Motors", "Automotive", out var sp));
            Assert.Equal("iso9001", sp);
            Assert.Equal(1.04, AccreditationSystem.PayFactor(s, "Northgate Retail", "Retail", out var rs), 9);
            Assert.Equal("iso9001", rs);
            Assert.Equal(1, AccreditationSystem.PayFactor(s, "Sunvale Grocers", "Grocery", out _));
            var o = new ContractOffer { client = "Northgate Retail", category = "Retail", terms = new ContractTerms { rateIn = 50, rateOut = 100 } };
            AccreditationSystem.Price(s, o);
            Assert.Equal(52, o.terms.rateIn);
            Assert.Equal(104, o.terms.rateOut);
            Assert.Equal("iso9001", o.scheme);
            Assert.StartsWith("ISO 9001-certified site: 4% more", AccreditationViews.OfferLine(o));
        }

        [Fact(DisplayName = "findings: an accident is major; near misses a minor for every two; over-full racks once; late loads by how late")]
        public void Findings()
        {
            var n = Career();
            var rec = Audit(n, "iso9001", s =>
            {
                s.safety.accidents++;
                n.CheckAccreditation();
                Shipments(s, 20, 3);
            });
            // 85% on time: two minor findings; an accident: one major
            Assert.Equal(1, rec.majors);
            Assert.Equal(2, rec.minors);
            Assert.Equal("C", rec.grade);
            Assert.Contains(rec.findings, f => f.StartsWith("Major: An accident"));
            Assert.Contains(rec.findings, f => f.Contains("85% of 20 shipments on time"));
            // the ADR auditor counts every near miss
            var adr = Accreditation.ById("adr");
            var a = new Audit { site = "southfield", scheme = "adr" };
            var st = n.Active.state;
            a.start = AccreditationSystem.Read(st);
            st.safety.nearMisses += 3;
            Assert.Equal(3, AccreditationSystem.Look(st, a, adr).Count);
            var b = new Audit { site = "southfield", scheme = "iso9001", start = AccreditationSystem.Read(st) };
            st.safety.nearMisses += 3;
            Assert.Empty(AccreditationSystem.Look(st, b, Accreditation.ById("iso9001")));
            Assert.Single(AccreditationSystem.Look(st, b, Accreditation.ById("brcgs")));
        }

        [Fact(DisplayName = "three majors fail the audit: no certificate, a running one withdrawn, a new booking from two days on")]
        public void AFailedAudit()
        {
            var n = Career();
            var s = n.Active.state;
            Audit(n, "iso9001", st => Shipments(st, 20, 0));
            Assert.True(AccreditationSystem.Holds(s, "iso9001"));
            // the renewal, from a week before the end
            var cert = AccreditationSystem.Valid(n.progress, s.siteId, "iso9001", s.time);
            s.time = cert.until - 6 * DAY_SIM_SECONDS;
            s.day = Format.DayOf(s.time);
            var rec = Audit(n, "iso9001", st =>
            {
                st.safety.accidents += 3;
                Shipments(st, 20, 0);
            });
            Assert.Null(rec.grade);
            Assert.False(AccreditationSystem.Holds(s, "iso9001"));
            Assert.True(AccreditationSystem.Cert(n.progress, s.siteId, "iso9001").lapsed);
            Assert.Contains(s.notifications, x => x.title == $"ISO 9001 audit failed at {s.siteName}");
            Assert.StartsWith("Failed on day", AccreditationSystem.Blocker(s, Accreditation.ById("iso9001")));
            Assert.Equal(SchemeState.lapsed, AccreditationViews.Card(s, Accreditation.ById("iso9001")).state);
        }

        [Fact(DisplayName = "too little work in the window: the auditor reads the day before's records as well")]
        public void ThinWindow()
        {
            var n = Career();
            var s = n.Active.state;
            s.economy.days.Add(new DayRecord { day = 1, shipments = 30, late = 6 });
            var rec = Audit(n, "iso9001", st => Shipments(st, 2, 0));
            Assert.Equal(32, rec.sampled);
            Assert.Equal(26, rec.onTime);
            Assert.Contains(rec.findings, f => f.Contains("81% of 32 shipments on time"));
        }

        [Fact(DisplayName = "the cold chain is a major finding under GDP and BRCGS; a renewal keeps the anniversary")]
        public void ColdAndRenewal()
        {
            var n = Career(3, 400000, false);
            var s = n.Active.state;
            Audit(n, "iso9001", st => Shipments(st, 20, 0));
            var gdp = Accreditation.ById("gdp");
            Assert.Contains(AccreditationSystem.Needs(s, gdp), x => x.text.StartsWith("A cold room") && !x.met);
            s.upgrades[UpgradeId.coldRoom] = 1;
            Assert.Null(AccreditationSystem.Blocker(s, gdp));
            var rec = Audit(n, "gdp", st =>
            {
                st.metrics.coldBreachesToday = (st.metrics.coldBreachesToday ?? 0) + 1;
                Shipments(st, 20, 0);
            }, true);
            Assert.Equal(1, rec.majors);
            Assert.Equal("B", rec.grade);
            Assert.True(rec.unannounced);
            Assert.Equal("B+", Accreditation.GradeText(rec.grade, rec.unannounced));
            // renewing a week before the end runs the new term on from the old one's end
            var cert = AccreditationSystem.Valid(n.progress, s.siteId, "iso9001", s.time);
            double end = cert.until;
            s.time = end - 5 * DAY_SIM_SECONDS;
            s.day = Format.DayOf(s.time);
            Audit(n, "iso9001", st => Shipments(st, 20, 0));
            Assert.Equal(end + Accreditation.VALID_DAYS * DAY_SIM_SECONDS, AccreditationSystem.Cert(n.progress, s.siteId, "iso9001").until, 6);
        }

        [Fact(DisplayName = "a certificate warns three days before its end, then lapses; its specialist client will not renew")]
        public void LapseAndRenewals()
        {
            var n = Career();
            var s = n.Active.state;
            Audit(n, "iso9001", st => Shipments(st, 20, 0));
            var cert = AccreditationSystem.Valid(n.progress, s.siteId, "iso9001", s.time);
            s.time = cert.until - 2 * DAY_SIM_SECONDS;
            n.CheckAccreditation();
            Assert.True(cert.warned);
            Assert.Contains(s.notifications, x => x.title.StartsWith($"ISO 9001 certificate at {s.siteName} ends on day"));
            s.time = cert.until;
            n.CheckAccreditation();
            Assert.True(cert.lapsed);
            Assert.False(AccreditationSystem.Holds(s, "iso9001"));
            var ctx = SimContext.Make(s, new List<SimEffect>(), TICK);
            Assert.False(AccreditationSystem.Renews(ctx, new Contract { client = "Castlegate Motors" }));
            Assert.True(AccreditationSystem.Renews(ctx, new Contract { client = "Northgate Retail" }));
            Assert.Contains(s.notifications, x => x.title == "Castlegate Motors will not renew");
        }

        [Fact(DisplayName = "a certified site is offered its specialist client's work, priced at the specialist rate")]
        public void SpecialistOffers()
        {
            var n = Career(1);
            var s = n.Active.state;
            Audit(n, "iso9001", st => Shipments(st, 20, 0));
            // with the other clients taken, the specialist is the one left to offer
            foreach (var c in Clients.CLIENTS.Where(c => c.name != "Castlegate Motors"))
                s.contracts.offers.Add(new ContractOffer { id = $"X-{c.name}", client = c.name, category = c.category, terms = new ContractTerms() });
            var o = ContractSystem.MakeOffer(s);
            Assert.NotNull(o);
            Assert.Equal("Castlegate Motors", o.client);
            Assert.Equal("iso9001", o.scheme);
            Assert.Equal(Accreditation.SPECIALIST_PAY, o.schemePay);
            Assert.Contains("AUT-P", o.skus);
            Assert.StartsWith("Specialist client", AccreditationViews.OfferLine(o));
        }

        [Fact(DisplayName = "certificates and audits save and load, and the Company tab's cards read them")]
        public void SavesAndViews()
        {
            var n = Career();
            var s = n.Active.state;
            Audit(n, "iso9001", st => Shipments(st, 20, 1));
            n.progress.level = 2;
            Assert.True(Cmd(n).BookAudit("brcgs", false).ok);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new Newtonsoft.Json.Linq.JObject())));
            Assert.NotNull(back);
            var book = back.state.progress.accreditation;
            Assert.Single(book.certs);
            Assert.Single(book.history);
            Assert.Equal("AA", book.history[0].grade);
            Assert.Equal(Json.Stringify(n.progress.accreditation), Json.Stringify(book));
            var v = AccreditationViews.View(back.state);
            Assert.Equal(1, v.held);
            Assert.Equal(5, v.cards.Count);
            var iso = v.cards.Single(c => c.id == "iso9001");
            Assert.Equal("AA", iso.grade);
            Assert.Equal(SchemeState.certified, iso.state);
            Assert.StartsWith("Last audit, day", iso.findingsHead);
            Assert.Equal(SchemeState.booked, v.cards.Single(c => c.id == "brcgs").state);
            Assert.Equal(SchemeState.locked, v.cards.Single(c => c.id == "adr").state);
        }
    }
}
