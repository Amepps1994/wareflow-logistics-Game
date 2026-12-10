using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    /// <summary>One thing a scheme asks of a site before it can be audited, and whether the site has it.</summary>
    public sealed class SchemeNeed
    {
        public string text;
        public bool met;
    }

    /// <summary>
    /// Accreditations and audits (Config/Accreditation): booking an audit, the auditor's day on the floor, the grade and
    /// the certificate, and what a certificate does to the work a site is offered. The network runs the audits once a sim
    /// second (Network.CheckAccreditation). Every timing is a hash of the site's seed and the audit's number, never the
    /// game's random stream, and nothing here runs or prices anything for a site that has never booked an audit.
    /// </summary>
    public static class AccreditationSystem
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        // -------------------------------------------------------------------------------------------------------------
        // Certificates
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The site's latest certificate for a scheme, running or lapsed, or null when it has never held one.</summary>
        public static Certificate Cert(Progress p, string site, string scheme)
        {
            var certs = p?.accreditation?.certs;
            if (certs == null) return null;
            foreach (var c in certs)
                if (c.site == site && c.scheme == scheme) return c;
            return null;
        }

        /// <summary>The site's certificate for a scheme while it runs, or null.</summary>
        public static Certificate Valid(Progress p, string site, string scheme, double now)
        {
            var c = Cert(p, site, scheme);
            return c != null && c.lapsed != true && now < c.until ? c : null;
        }

        /// <summary>This site holds a running certificate for the scheme.</summary>
        public static bool Holds(GameState s, string scheme) => s != null && Valid(s.progress, s.siteId, scheme, s.time) != null;

        /// <summary>The audit booked or under way at a site, or null (one at a time a site).</summary>
        public static Audit AuditAt(Progress p, string site)
        {
            var audits = p?.accreditation?.audits;
            if (audits == null) return null;
            foreach (var a in audits)
                if (a.site == site) return a;
            return null;
        }

        /// <summary>The site's last finished audit for a scheme, or null.</summary>
        public static AuditRecord LastAudit(Progress p, string site, string scheme)
        {
            var h = p?.accreditation?.history;
            if (h == null) return null;
            for (int i = h.Count - 1; i >= 0; i--)
                if (h[i].site == site && h[i].scheme == scheme) return h[i];
            return null;
        }

        /// <summary>The layout has a hazard cage (rack positions in the hazard zone).</summary>
        public static bool HasHazardCage(Layout.SiteLayout L)
        {
            if (L == null) return false;
            foreach (var id in L.rackSlotIds)
                if (L.slots[id]?.zone == SlotZone.hazard) return true;
            return false;
        }

        // -------------------------------------------------------------------------------------------------------------
        // What a certificate does to the work offered
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>The client offers work at this site: every client does, but a specialist one only where its scheme is held.</summary>
        public static bool Opens(GameState s, ClientDef c)
        {
            var d = Accreditation.OfClient(c?.name);
            return d == null || Holds(s, d.id);
        }

        /// <summary>
        /// The factor a certified site's offer from this client is priced at, and the scheme behind it: a specialist
        /// client's rate, or the best premium of the schemes the site holds whose trades include the client's. 1 (and no
        /// scheme) otherwise.
        /// </summary>
        public static double PayFactor(GameState s, string client, string category, out string scheme)
        {
            scheme = null;
            var spec = Accreditation.OfClient(client);
            if (spec != null)
            {
                scheme = spec.id;
                return Accreditation.SPECIALIST_PAY;
            }
            var certs = s?.progress?.accreditation?.certs;
            if (certs == null || category == null) return 1;
            double k = 1;
            foreach (var d in Accreditation.SCHEMES)
            {
                if (1 + d.premium <= k || Array.IndexOf(d.industries, category) < 0 || !Holds(s, d.id)) continue;
                k = 1 + d.premium;
                scheme = d.id;
            }
            return k;
        }

        /// <summary>
        /// Price a new offer for the site's certificates (ContractSystem.MakeOffer, after every other pricing): its rates
        /// and any fixed charge go up by the factor, and the offer remembers the scheme for its card. An offer at a site
        /// with no certificate, from a client no scheme names, is left exactly as it was.
        /// </summary>
        public static void Price(GameState s, ContractOffer o)
        {
            if (o == null) return;
            double k = PayFactor(s, o.client, o.category, out var scheme);
            if (scheme == null || Math.Abs(k - 1) < 1e-9) return;
            var t = o.terms;
            t.rateIn = JsMath.Round(t.rateIn * k);
            t.rateOut = JsMath.Round(t.rateOut * k);
            BusinessSystem.ScaleFixed(t, k);
            o.scheme = scheme;
            o.schemePay = k;
        }

        /// <summary>
        /// A specialist client renews only where its scheme is still held (ContractSystem.Run, as a renewal falls due): with
        /// the certificate gone it says so, and the contract runs to the end of its term. True for every other client.
        /// </summary>
        public static bool Renews(SimContext ctx, Contract c)
        {
            var d = Accreditation.OfClient(c?.client);
            if (d == null || Holds(ctx.s, d.id)) return true;
            Helpers.Notify(ctx, NotificationSeverity.warning, $"{c.client} will not renew", $"It works only with sites that hold a {d.@short} certificate, and {ctx.s.siteName}'s has lapsed. The contract ends with its term; earn the certificate again (Company tab) to win the client back.", null, true, NotificationLink.company);
            return false;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Booking
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>What the scheme asks of the site before an audit: the network level, another certificate, research, a cold room, a hazard cage, safety training.</summary>
        public static List<SchemeNeed> Needs(GameState s, SchemeDef d)
        {
            var o = new List<SchemeNeed> { new SchemeNeed { text = $"Network level {d.level}", met = s.progress.level >= d.level } };
            if (d.needsScheme != null) o.Add(new SchemeNeed { text = $"{Accreditation.ById(d.needsScheme).@short} certificate at this site", met = Holds(s, d.needsScheme) });
            if (d.needsResearch != null) o.Add(new SchemeNeed { text = $"Research: {Research.ById(d.needsResearch)?.title ?? d.needsResearch}", met = ResearchSystem.Has(s.progress, d.needsResearch) });
            if (d.needsColdRoom) o.Add(new SchemeNeed { text = "A cold room (Upgrades → Warehouse)", met = Sites.EffectiveFixtures(s).coldRoom });
            if (d.needsHazard) o.Add(new SchemeNeed { text = "A hazard cage", met = HasHazardCage(Layout.Site.GetLayout(s)) });
            if (d.needsTraining) o.Add(new SchemeNeed { text = "Safety training (Upgrades → Site)", met = SafetySystem.HasSafetyTraining(s) });
            return o;
        }

        /// <summary>
        /// Why this site cannot book an audit for the scheme now, or null when it can: the guided shift, what the scheme
        /// needs, an audit already booked here, a certificate not yet due for renewal, a failed audit too recent, or cash.
        /// </summary>
        public static string Blocker(GameState s, SchemeDef d)
        {
            if (s.tutorial != null && s.tutorial.active) return "Opens once the guided shift is over.";
            string level = Blockers.LevelBlocker(s.progress.level, d.level);
            if (level != null) return level;
            foreach (var n in Needs(s, d))
                if (!n.met) return $"Needs {LowerFirst(n.text)}.";
            var booked = AuditAt(s.progress, s.siteId);
            if (booked != null)
            {
                var bd = Accreditation.ById(booked.scheme);
                return booked.scheme == d.id
                    ? booked.started ? "The auditor is on site now." : $"Booked for day {Format.DayOf(booked.at)}{(booked.unannounced ? ", unannounced" : $" at {Format.ClockString(booked.at)}")}."
                    : $"The {bd?.@short ?? booked.scheme} audit is booked here first: one audit at a time a site.";
            }
            var cert = Valid(s.progress, s.siteId, d.id, s.time);
            if (cert != null && cert.until - s.time > Accreditation.RENEW_FROM_DAYS * DAY_SIM_SECONDS)
                return $"Certified to day {Format.DayOf(cert.until)}: the renewal audit can be booked from day {Format.DayOf(cert.until - Accreditation.RENEW_FROM_DAYS * DAY_SIM_SECONDS)}.";
            var last = LastAudit(s.progress, s.siteId, d.id);
            if (last != null && last.grade == null && s.day < last.day + Accreditation.RETRY_DAYS)
                return $"Failed on day {last.day}: the scheme takes a new booking from day {last.day + Accreditation.RETRY_DAYS}.";
            return Blockers.CashBlocker(s.economy.cash, d.fee, $"The {d.@short} audit");
        }

        /// <summary>"a cold room" from "A cold room"; a name that starts with capitals ("ISO 9001") is left as it is.</summary>
        static string LowerFirst(string t) => t.Length > 1 && char.IsUpper(t[0]) && !char.IsUpper(t[1]) ? char.ToLowerInvariant(t[0]) + t.Substring(1) : t;

        /// <summary>Sim time of an hour on a game day (day 1 starts its clock at 08:00).</summary>
        public static double TimeAt(int day, double hour) => ((day - 1) * 24 + hour - SHIFT_START_HOUR) * HOUR;

        /// <summary>A number in [0, 1) from the site's seed, the audit's number and a salt: never the game's random stream.</summary>
        static double Roll(int seed, int seq, string salt)
        {
            int h = unchecked(seed * 31 + seq * 7919);
            foreach (char ch in salt) h = unchecked(h * 31 + ch);
            int r = unchecked(h ^ 0x5bd1e995);
            Rng.Next(ref r);
            return Rng.Next(ref r);
        }

        /// <summary>
        /// When the auditor arrives: an announced audit at 08:00, the same morning if booked before 06:00 and the next
        /// morning otherwise; an unannounced one on one of the next UNANNOUNCED_DAYS days, on the hour or half past between
        /// UNANNOUNCED_EARLIEST and UNANNOUNCED_LATEST.
        /// </summary>
        public static double ArrivalAt(GameState s, int seq, bool unannounced)
        {
            if (!unannounced) return TimeAt(Format.HourOf(s.time) < Accreditation.SAME_DAY_BEFORE ? s.day : s.day + 1, Accreditation.START_HOUR);
            int days = 1 + (int)Math.Floor(Roll(s.seed, seq, "day") * Accreditation.UNANNOUNCED_DAYS);
            int hours = Accreditation.UNANNOUNCED_LATEST - Accreditation.UNANNOUNCED_EARLIEST + 1;
            double hour = Accreditation.UNANNOUNCED_EARLIEST + Math.Floor(Roll(s.seed, seq, "hour") * hours) + (Roll(s.seed, seq, "half") < 0.5 ? 0 : 0.5);
            return TimeAt(s.day + days, Math.Min(Accreditation.UNANNOUNCED_LATEST, hour));
        }

        /// <summary>When the site is told an announced auditor is coming (Accreditation.EVE_HOURS before they arrive).</summary>
        public static double EveOf(Audit a) => a.at - Accreditation.EVE_HOURS * HOUR;

        /// <summary>
        /// The site's audit the player should be getting ready for or working through: an announced one whose eve has come, or
        /// any auditor on the floor; null otherwise (an unannounced auditor is not known of before they arrive).
        /// </summary>
        public static Audit Watched(Progress p, string site, double now)
        {
            var a = AuditAt(p, site);
            if (a == null) return null;
            if (now >= a.at && now < a.until) return a;
            return !a.unannounced && now >= EveOf(a) && now < a.at ? a : null;
        }

        /// <summary>Book an audit at the site: the fee paid now (a fee of the day), the auditor's day set. Returns why not, or null.</summary>
        public static string Book(SimContext ctx, string schemeId, bool unannounced, out Audit audit)
        {
            audit = null;
            var s = ctx.s;
            var d = Accreditation.ById(schemeId);
            if (d == null) return "Unknown scheme.";
            string why = Blocker(s, d);
            if (why != null) return why;
            var book = s.progress.accreditation ??= new AccreditationBook();
            int seq = ++book.seq;
            double at = ArrivalAt(s, seq, unannounced);
            Helpers.Spend(ctx, d.fee, $"Audit: {d.@short}{(unannounced ? ", unannounced" : "")}", LedgerKind.fee);
            audit = new Audit { id = $"AU-{seq}", site = s.siteId, scheme = d.id, unannounced = unannounced, at = at, until = at + Accreditation.AUDIT_HOURS * HOUR, fee = d.fee, bookedDay = s.day };
            book.audits.Add(audit);
            return null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // The auditor's day
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>What the auditor reads off the site: today's shipments, late ones and perfect orders, accidents and near misses so far, today's cold-chain breaches and write-offs.</summary>
        public static AuditCounters Read(GameState s) => new AuditCounters
        {
            completed = s.metrics.completedToday,
            late = s.metrics.lateToday,
            perfect = s.metrics.perfectToday ?? 0,
            accidents = s.safety?.accidents ?? 0,
            nearMisses = s.safety?.nearMisses ?? 0,
            cold = s.metrics.coldBreachesToday ?? 0,
            shrink = s.metrics.shrinkToday,
        };

        static bool Checks(SchemeDef d, AuditCheck c) => Array.IndexOf(d.checks, c) >= 0;

        static bool Strict(SchemeDef d, AuditCheck c) => Array.IndexOf(d.strict, c) >= 0;

        static int Count(Audit a, AuditCheck c)
        {
            int n = 0;
            foreach (var f in a.findings) if (f.check == c) n++;
            return n;
        }

        /// <summary>The general racks' share in use (put-away reservations count), as the congestion figure reads it.</summary>
        public static double RackShare(GameState s)
        {
            var L = Layout.Site.GetLayout(s);
            int used = 0, cap = 0;
            foreach (var id in L.rackSlotIds)
            {
                var def = L.slots[id];
                if (def.zone != SlotZone.general) continue;
                cap++;
                var st = s.slots[id];
                if (st != null && (st.palletId != null || st.reservedBy != null)) used++;
            }
            return cap > 0 ? (double)used / cap : 0;
        }

        static AuditFinding Note(GameState s, Audit a, AuditCheck c, bool major, string text)
        {
            var f = new AuditFinding { at = s.time, check = c, major = major, text = text };
            a.findings.Add(f);
            return f;
        }

        /// <summary>
        /// The auditor's look round, once a sim second while they are on site: what has happened since the last look and
        /// falls under the scheme's checks is written down (an accident always a major finding; a cold-chain breach or a
        /// stock loss major where the scheme is strict on it; near misses a minor one for every few, every one where the
        /// scheme is strict; over-full racks once). Returns the new findings.
        /// </summary>
        public static List<AuditFinding> Look(GameState s, Audit a, SchemeDef d)
        {
            var o = new List<AuditFinding>();
            var now = Read(s);
            var last = a.last ?? a.start ?? now;
            var start = a.start ?? now;
            if (Checks(d, AuditCheck.accidents))
                for (int i = last.accidents; i < now.accidents; i++) o.Add(Note(s, a, AuditCheck.accidents, true, "An accident on the floor: a forklift and someone on foot."));
            if (Checks(d, AuditCheck.cold))
                for (int i = last.cold; i < now.cold && Count(a, AuditCheck.cold) < Accreditation.COLD_CAP; i++)
                    o.Add(Note(s, a, AuditCheck.cold, Strict(d, AuditCheck.cold), "A frozen pallet out of the cold chain past its limit."));
            if (Checks(d, AuditCheck.nearMisses))
            {
                int per = Strict(d, AuditCheck.nearMisses) ? 1 : Accreditation.NEAR_MISS_PER;
                int want = Math.Min(Accreditation.NEAR_MISS_CAP, Math.Max(0, now.nearMisses - start.nearMisses) / per);
                while (Count(a, AuditCheck.nearMisses) < want)
                    o.Add(Note(s, a, AuditCheck.nearMisses, false, per == 1 ? "A near miss between a forklift and someone on foot." : $"{per} near misses between forklifts and people on foot."));
            }
            if (Checks(d, AuditCheck.shrink) && now.shrink > last.shrink + 1e-9 && Count(a, AuditCheck.shrink) < Accreditation.SHRINK_CAP)
                o.Add(Note(s, a, AuditCheck.shrink, Strict(d, AuditCheck.shrink), $"Stock written off at a recount: {Format.Plural((int)Math.Round(now.shrink - last.shrink), "unit")} unaccounted for."));
            if (Checks(d, AuditCheck.full) && Count(a, AuditCheck.full) == 0 && RackShare(s) >= Accreditation.FULL_SHARE)
                o.Add(Note(s, a, AuditCheck.full, false, "Racks over-full: pallets waiting in the aisles with nowhere to go."));
            a.last = now;
            return o;
        }

        /// <summary>
        /// The auditor's last look and their verdict: the service judged on the shipments in the window (with the day
        /// before's records when it saw fewer than MIN_SAMPLE), orders short or damaged, and the grade from every finding.
        /// The record of it is returned (grade null when it failed); the network grants or withdraws the certificate.
        /// </summary>
        public static AuditRecord Close(GameState s, Audit a, SchemeDef d)
        {
            Look(s, a, d);
            var start = a.start ?? Read(s);
            var now = a.last ?? Read(s);
            int sampled = Math.Max(0, now.completed - start.completed);
            int late = Math.Max(0, now.late - start.late);
            int onTime = sampled - late;
            int perfect = Math.Max(0, now.perfect - start.perfect);
            if (Checks(d, AuditCheck.onTime))
            {
                int judged = sampled, judgedOnTime = onTime;
                if (judged < Accreditation.MIN_SAMPLE)
                {
                    // too little work in the window: the auditor reads the day before's records too
                    foreach (var r in s.economy.days)
                        if (r.day == s.day - 1)
                        {
                            judged += r.shipments;
                            judgedOnTime += Math.Max(0, r.shipments - r.late);
                        }
                }
                if (judged > 0)
                {
                    double share = (double)judgedOnTime / judged;
                    string pct = $"{Js.S(JsMath.Round(share * 100))}% of {Format.Plural(judged, "shipment")} on time";
                    string expected = $"{Js.S(JsMath.Round(Accreditation.ON_TIME_GOOD * 100))}% expected";
                    if (share < Accreditation.ON_TIME_MAJOR) Note(s, a, AuditCheck.onTime, true, $"Service out of control: {pct} ({expected}).");
                    else if (share < Accreditation.ON_TIME_MINOR)
                    {
                        Note(s, a, AuditCheck.onTime, false, $"Late loads: {pct} ({expected}).");
                        Note(s, a, AuditCheck.onTime, false, "No corrective action recorded for the late loads.");
                    }
                    else if (share < Accreditation.ON_TIME_GOOD) Note(s, a, AuditCheck.onTime, false, $"Late loads: {pct} ({expected}).");
                }
                sampled = judged;
                onTime = judgedOnTime;
            }
            if (Checks(d, AuditCheck.perfect) && s.metrics.perfectToday != null)
            {
                int imperfect = Math.Max(0, (now.completed - start.completed) - (now.late - start.late) - perfect);
                int n = Math.Min(Accreditation.PERFECT_CAP, imperfect / Accreditation.PERFECT_PER);
                for (int i = 0; i < n; i++) Note(s, a, AuditCheck.perfect, false, i == 0 ? $"{Format.Plural(imperfect, "order")} went out on time but short or damaged." : "Damaged and short loads not traced back to their cause.");
            }
            int majors = 0, minors = 0;
            var texts = new List<string>();
            foreach (var f in a.findings)
            {
                if (f.major) majors++;
                else minors++;
                texts.Add($"{(f.major ? "Major" : "Minor")}: {f.text}");
            }
            return new AuditRecord
            {
                site = a.site,
                scheme = a.scheme,
                grade = Accreditation.GradeFor(majors, minors),
                unannounced = a.unannounced,
                day = s.day,
                majors = majors,
                minors = minors,
                sampled = sampled,
                onTime = onTime,
                findings = texts,
            };
        }

        /// <summary>
        /// A passed audit's certificate: a new one runs from now; a renewal before the old one ends runs on from its end
        /// (the anniversary is kept). Returns it.
        /// </summary>
        public static Certificate Grant(AccreditationBook book, AuditRecord r, GameState s)
        {
            var c = Cert(new Progress { accreditation = book }, r.site, r.scheme);
            bool running = c != null && c.lapsed != true && s.time < c.until;
            double from = running ? c.until : s.time;
            if (c == null)
            {
                c = new Certificate { site = r.site, scheme = r.scheme };
                book.certs.Add(c);
            }
            c.grade = r.grade;
            c.unannounced = r.unannounced ? true : (bool?)null;
            c.since = s.time;
            c.day = s.day;
            c.until = from + Accreditation.ValidDays(r.grade) * DAY_SIM_SECONDS;
            c.warned = null;
            c.lapsed = null;
            return c;
        }

        /// <summary>A failed audit withdraws the site's certificate for the scheme (as the real schemes do): it is kept as lapsed.</summary>
        public static void Withdraw(AccreditationBook book, string site, string scheme)
        {
            var c = Cert(new Progress { accreditation = book }, site, scheme);
            if (c != null) c.lapsed = true;
        }

        /// <summary>Keep a finished audit in the record (the last KEEP_HISTORY).</summary>
        public static void Keep(AccreditationBook book, AuditRecord r)
        {
            book.history.Add(r);
            if (book.history.Count > Accreditation.KEEP_HISTORY) book.history.RemoveRange(0, book.history.Count - Accreditation.KEEP_HISTORY);
        }

        /// <summary>Certificates running across the company (every site), for the achievements and the Company tab.</summary>
        public static int Running(Progress p, double now)
        {
            int n = 0;
            var certs = p?.accreditation?.certs;
            if (certs == null) return 0;
            foreach (var c in certs)
                if (c.lapsed != true && now < c.until) n++;
            return n;
        }

        /// <summary>The schemes the company holds somewhere right now (distinct), for the achievements.</summary>
        public static HashSet<string> SchemesHeld(Progress p, double now)
        {
            var o = new HashSet<string>();
            var certs = p?.accreditation?.certs;
            if (certs == null) return o;
            foreach (var c in certs)
                if (c.lapsed != true && now < c.until) o.Add(c.scheme);
            return o;
        }
    }
}
