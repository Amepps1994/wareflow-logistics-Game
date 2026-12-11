using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim
{
    /// <summary>
    /// Round 5, new features: the audits and certificates of every site (Config/Accreditation), checked once a sim second on
    /// a tick slot of their own (21, from CheckElements). The auditor arrives, looks round, leaves with a grade; a
    /// certificate is granted or withdrawn, warned of before it ends and lapses when it does. Everything is told through the
    /// site on screen, naming the site it happened at. Nothing runs for a career that has never booked an audit.
    /// </summary>
    public sealed partial class Network
    {
        /// <summary>Told when an audit finishes, with the scheme, the grade (null for a fail) and whether it was unannounced (the game's achievements and records).</summary>
        public static Action<string, string, bool> onAudit;

        string SiteName(string id) => sites.TryGetValue(id, out var sim) ? sim.state.siteName : Sites.SiteDef(id).@short;

        /// <summary>The audits and certificates, once a sim second.</summary>
        public void CheckAccreditation()
        {
            var book = progress.accreditation;
            if (book == null) return;
            var lead = Active.state;
            if (lead.gameOver) return;
            bool settle = false;
            foreach (var a in book.audits.ToArray())
            {
                var d = Accreditation.ById(a.scheme);
                if (d == null || !sites.TryGetValue(a.site, out var sim))
                {
                    book.audits.Remove(a);
                    continue;
                }
                var s = sim.state;
                var ctx = LeadContext();
                string where = SiteName(a.site);
                if (!a.started)
                {
                    // the evening before an announced audit: the site is told to get ready (once: the check runs once a sim
                    // second, so one look falls in the second the eve begins; nothing is kept in the save)
                    double eve = AccreditationSystem.EveOf(a);
                    if (!a.unannounced && s.time >= eve && s.time - 1 < eve)
                        Helpers.Notify(ctx, NotificationSeverity.info, $"The {d.@short} auditor comes to {where} at {Format.ClockString(a.at)} tomorrow",
                            $"They will be on the floor until {Format.ClockString(a.until)}, looking hardest at {d.focus}. Hold off new clients, forklifts and building work until they have left: each adds work and traffic while they watch. Keep the racks from overflowing and people clear of the forklifts: pedestrian barriers and safety training (Upgrades) make near misses and accidents rarer.",
                            null, true, NotificationLink.company);
                    if (s.time < a.at) continue;
                    a.started = true;
                    a.start = AccreditationSystem.Read(s);
                    a.last = a.start;
                    Helpers.Notify(ctx, NotificationSeverity.info,
                        a.unannounced ? $"Unannounced {d.@short} audit at {where}" : $"The {d.@short} auditor is at {where}",
                        $"{(a.unannounced ? "The auditor arrived without warning and" : "The auditor")} will be on the floor until {Format.ClockString(a.until)}, looking hardest at {d.focus}. The Company tab shows what they find.",
                        null, true, NotificationLink.company);
                    continue;
                }
                foreach (var f in AccreditationSystem.Look(s, a, d))
                    Helpers.Record(ctx, f.major ? NotificationSeverity.warning : NotificationSeverity.info, $"Audit finding ({(f.major ? "major" : "minor")}): {d.@short} at {where}", f.text, null, NotificationLink.company);
                if (s.time < a.until) continue;
                // the auditor's verdict
                var r = AccreditationSystem.Close(s, a, d);
                book.audits.Remove(a);
                AccreditationSystem.Keep(book, r);
                string count = UiModel.AccreditationViews.FindingsText(r.majors, r.minors);
                if (r.grade != null)
                {
                    var c = AccreditationSystem.Grant(book, r, s);
                    double rep = Accreditation.RepFor(r.grade, r.unannounced);
                    if (rep > 0)
                    {
                        Helpers.AdjustReputation(lead, rep);
                        settle = true;
                    }
                    var spec = Data.Clients.ClientDef(d.client);
                    string opens = $"{d.client}{(spec != null ? $" ({spec.category.ToLowerInvariant()})" : "")} can now offer work there, at specialist rates, and {d.industryWords}' offers there pay {Js.S(JsMath.Round(d.premium * 100))}% more.";
                    Helpers.Notify(ctx, NotificationSeverity.success,
                        $"{d.@short} certificate for {where}: grade {Accreditation.GradeText(r.grade, r.unannounced)}",
                        $"Passed with {count}. {opens} It runs to day {Format.DayOf(c.until)}{(rep > 0 ? $"; reputation +{Js.S(rep)}" : "")}.",
                        null, true, NotificationLink.company);
                    ctx.fx.Add(new SoundEffect { id = SoundId.success });
                }
                else
                {
                    bool had = AccreditationSystem.Valid(progress, a.site, a.scheme, s.time) != null;
                    AccreditationSystem.Withdraw(book, a.site, a.scheme);
                    Helpers.Notify(ctx, NotificationSeverity.warning,
                        $"{d.@short} audit failed at {where}",
                        $"The auditor left with {count}{(had ? ", and the certificate is withdrawn" : "")}. The scheme takes a new booking from day {r.day + Accreditation.RETRY_DAYS}; the Company tab lists what they found.",
                        null, true, NotificationLink.company);
                }
                onAudit?.Invoke(a.scheme, r.grade, r.unannounced);
            }
            // certificates: a reminder before one ends, and the end
            foreach (var c in book.certs)
            {
                if (c.lapsed == true || !sites.TryGetValue(c.site, out var sim)) continue;
                var s = sim.state;
                var d = Accreditation.ById(c.scheme);
                if (d == null) continue;
                var booked = AccreditationSystem.AuditAt(progress, c.site);
                bool renewing = booked != null && booked.scheme == c.scheme;
                if (c.warned != true && !renewing && c.until - s.time <= Accreditation.WARN_DAYS * DAY_SIM_SECONDS && s.time < c.until)
                {
                    c.warned = true;
                    Helpers.Notify(LeadContext(), NotificationSeverity.warning, $"{d.@short} certificate at {SiteName(c.site)} ends on day {Format.DayOf(c.until)}",
                        $"Book the renewal audit (Company tab) before then, or {d.client}'s contract will not be renewed there and the {Js.S(JsMath.Round(d.premium * 100))}% premium stops.", null, true, NotificationLink.company);
                }
                if (s.time >= c.until && !renewing)
                {
                    c.lapsed = true;
                    Helpers.Notify(LeadContext(), NotificationSeverity.warning, $"{d.@short} certificate lapsed at {SiteName(c.site)}",
                        $"New offers there no longer carry its premium, and {d.client} will not renew. A new audit earns it back.", null, true, NotificationLink.company);
                }
                else if (s.time >= c.until && renewing && booked.started == false && booked.at > c.until)
                {
                    // the renewal audit was booked too late to keep the certificate running: it lapses until the audit passes
                    c.lapsed = true;
                    Helpers.Record(LeadContext(), NotificationSeverity.warning, $"{d.@short} certificate lapsed at {SiteName(c.site)}", $"It ran out before the renewal audit on day {Format.DayOf(booked.at)}; a pass then earns it back.", null, NotificationLink.company);
                }
            }
            if (settle) Settle();
        }
    }
}
