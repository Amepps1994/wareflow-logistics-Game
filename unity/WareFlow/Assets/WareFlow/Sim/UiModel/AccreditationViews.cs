using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.UiModel
{
    /// <summary>Where a site stands with a scheme, for its card's colour and buttons.</summary>
    public enum SchemeState { locked, open, booked, auditing, certified, renewal, lapsed }

    /// <summary>One scheme's card on the Company tab, for the site on screen.</summary>
    public sealed class SchemeCard
    {
        public string id;
        public string title;
        public string @short;
        public string blurb;
        /// <summary>What a certificate brings here, in a sentence.</summary>
        public string opens;
        /// <summary>What the auditor looks hardest at.</summary>
        public string focus;
        public string fee;
        public SchemeState state;
        /// <summary>Where it stands, in a line ("Certified, grade A+, to day 49").</summary>
        public string status;
        public Tone tone;
        /// <summary>The grade as the certificate shows it, while one runs (or null).</summary>
        public string grade;
        /// <summary>What the scheme asks of the site first, each met or not.</summary>
        public List<SchemeNeed> needs = new List<SchemeNeed>();
        /// <summary>Why it cannot be booked now (null when it can).</summary>
        public string blocker;
        /// <summary>Findings so far (an audit under way), or the last audit's, with their heading; empty with none.</summary>
        public string findingsHead;
        public List<string> findings = new List<string>();
        /// <summary>An audit under way: how much of the auditor's day has gone (0-1).</summary>
        public double share;
    }

    public sealed class AccreditationView
    {
        /// <summary>The site the cards are for.</summary>
        public string site;
        public string intro;
        /// <summary>Certificates running here, and at the company's other sites in words (empty when none).</summary>
        public int held;
        public List<string> elsewhere = new List<string>();
        public List<SchemeCard> cards = new List<SchemeCard>();
    }

    /// <summary>The Company tab's accreditations (Config/Accreditation) and the line on a certified offer's card: every figure and sentence.</summary>
    public static class AccreditationViews
    {
        static string Day(double t) => $"day {Format.DayOf(t)}";

        static string Pct(double share) => $"{Js.S(JsMath.Round(share * 100))}%";

        /// <summary>What a certificate for this scheme brings to a site, in a sentence.</summary>
        public static string Opens(SchemeDef d)
        {
            var c = Clients.ClientDef(d.client);
            string goods = c != null ? Products.Product(c.skus[0]).name.ToLowerInvariant() : "";
            return $"{d.client} ({goods}) offers work here at {Pct(Accreditation.SPECIALIST_PAY - 1)} over the usual rates, and {d.industryWords}' offers pay {Pct(d.premium)} more.";
        }

        public static AccreditationView View(GameState s)
        {
            var p = s.progress;
            var v = new AccreditationView
            {
                site = s.siteName,
                intro = $"Certificates are earned site by site in a day's audit: book it (the fee is paid then) and the auditor spends {Js.S(Accreditation.AUDIT_HOURS)} hours on the floor the next morning, or turns up unannounced on one of the next {Js.S(Accreditation.UNANNOUNCED_DAYS)} days for a \"+\" grade and more reputation. Findings grade the audit from AA to D; three major findings, or too many minor ones, fail it. A certificate runs {Js.S(Accreditation.VALID_DAYS)} days ({Js.S(Accreditation.VALID_DAYS_D)} after a D).",
            };
            foreach (var c in p.accreditation?.certs ?? new List<Certificate>())
            {
                if (c.lapsed == true || s.time >= c.until) continue;
                var d = Accreditation.ById(c.scheme);
                if (d == null) continue;
                if (c.site == s.siteId) v.held++;
                else v.elsewhere.Add($"{Sites.SiteDef(c.site).@short}: {d.@short} {Accreditation.GradeText(c.grade, c.unannounced == true)}");
            }
            foreach (var d in Accreditation.SCHEMES) v.cards.Add(Card(s, d));
            return v;
        }

        public static SchemeCard Card(GameState s, SchemeDef d)
        {
            var p = s.progress;
            var card = new SchemeCard
            {
                id = d.id,
                title = d.title,
                @short = d.@short,
                blurb = d.blurb,
                opens = Opens(d),
                focus = $"The auditor looks hardest at {d.focus}.",
                fee = Format.FmtMoney(d.fee),
                needs = AccreditationSystem.Needs(s, d),
                blocker = AccreditationSystem.Blocker(s, d),
            };
            var audit = AccreditationSystem.AuditAt(p, s.siteId);
            if (audit != null && audit.scheme != d.id) audit = null;
            var cert = AccreditationSystem.Cert(p, s.siteId, d.id);
            bool running = cert != null && cert.lapsed != true && s.time < cert.until;
            var last = AccreditationSystem.LastAudit(p, s.siteId, d.id);
            if (audit != null && audit.started)
            {
                card.state = SchemeState.auditing;
                card.tone = Tone.info;
                int majors = 0, minors = 0;
                foreach (var f in audit.findings) if (f.major) majors++; else minors++;
                card.status = $"Auditor on site until {Format.ClockString(audit.until)}{(audit.unannounced ? " (unannounced)" : "")}: {(majors + minors == 0 ? "nothing found yet" : $"{FindingsText(majors, minors)} so far")}. The service is judged at the end.";
                card.share = Math.Max(0, Math.Min(1, (s.time - audit.at) / Math.Max(1, audit.until - audit.at)));
                card.findingsHead = "Found so far";
                foreach (var f in audit.findings) card.findings.Add($"{(f.major ? "Major" : "Minor")}: {f.text}");
            }
            else if (audit != null)
            {
                card.state = SchemeState.booked;
                card.tone = Tone.info;
                card.status = audit.unannounced
                    ? $"Audit booked, unannounced: the auditor will come by day {audit.bookedDay + Accreditation.UNANNOUNCED_DAYS}, without warning."
                    : $"Audit booked: {Day(audit.at)}, {Format.ClockString(audit.at)} to {Format.ClockString(audit.until)}.";
                if (running) card.grade = Accreditation.GradeText(cert.grade, cert.unannounced == true);
            }
            else if (running)
            {
                bool due = cert.until - s.time <= Accreditation.RENEW_FROM_DAYS * DAY_SIM_SECONDS;
                card.state = due ? SchemeState.renewal : SchemeState.certified;
                card.tone = due ? Tone.warn : Tone.good;
                card.grade = Accreditation.GradeText(cert.grade, cert.unannounced == true);
                card.status = due
                    ? $"Certified, grade {card.grade}, to {Day(cert.until)}: book the renewal audit before then."
                    : $"Certified, grade {card.grade}, to {Day(cert.until)} (granted {Day(cert.since)}).";
            }
            else if (cert != null)
            {
                card.state = SchemeState.lapsed;
                card.tone = Tone.warn;
                card.status = last != null && last.grade == null && last.day >= cert.day
                    ? $"Withdrawn on day {last.day} after a failed audit."
                    : $"Lapsed on {Day(cert.until)}: book a new audit to earn it back.";
            }
            else
            {
                card.state = card.blocker == null || !Locked(s, d) ? SchemeState.open : SchemeState.locked;
                card.tone = Tone.neutral;
                card.status = last != null && last.grade == null ? $"Failed on day {last.day} ({Format.Plural(last.majors, "major finding")}, {Format.Plural(last.minors, "minor")})." : "Not held at this site.";
            }
            if (card.findings.Count == 0 && last != null)
            {
                card.findingsHead = $"Last audit, day {last.day}: {(last.grade != null ? $"grade {Accreditation.GradeText(last.grade, last.unannounced)}" : "failed")}{(last.sampled > 0 ? $", {Js.S(last.onTime)} of {Format.Plural(last.sampled, "shipment")} on time" : "")}";
                card.findings.AddRange(last.findings);
                if (last.findings.Count == 0) card.findings.Add("No findings.");
            }
            return card;
        }

        /// <summary>"1 minor finding", "2 major findings and 1 minor one", "no findings".</summary>
        public static string FindingsText(int majors, int minors) =>
            majors + minors == 0 ? "no findings" : majors == 0 ? Format.Plural(minors, "minor finding") : minors == 0 ? Format.Plural(majors, "major finding") : $"{Format.Plural(majors, "major finding")} and {Format.Plural(minors, "minor one")}";

        /// <summary>The scheme is out of reach for reasons the player cannot fix by waiting for cash: its level or what it needs.</summary>
        static bool Locked(GameState s, SchemeDef d)
        {
            if (s.progress.level < d.level) return true;
            foreach (var n in AccreditationSystem.Needs(s, d)) if (!n.met) return true;
            return false;
        }

        /// <summary>
        /// The line on an offer's card when an accreditation priced it: "Specialist client: works only with GDP-certified
        /// sites; 30% over the usual rates" or "BRCGS-certified site: 6% more". Null for every other offer.
        /// </summary>
        public static string OfferLine(ContractOffer o)
        {
            var d = Accreditation.ById(o?.scheme);
            if (d == null || o.schemePay == null) return null;
            string pct = Pct(o.schemePay.Value - 1);
            return d.client == o.client
                ? $"Specialist client: works only with {d.@short}-certified sites; {pct} over the usual rates"
                : $"{d.@short}-certified site: {pct} more than an uncertified one";
        }
    }
}
