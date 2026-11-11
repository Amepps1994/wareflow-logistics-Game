using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Game
{
    /// <summary>
    /// The batch pictures' steps for round 5's new features (HudShotHooks "f5:…"; Editor/HudShot). The state each picture
    /// needs is set up directly, as a picture of a later moment: "f5:certify:iso9001:AA[:u]" (a certificate held at the site
    /// on screen, with its audit in the record), "f5:book:brcgs[:u]" (an audit booked as the Book button books it),
    /// "f5:auditing:brcgs" (that audit three hours into the auditor's day, with a finding), "f5:offer" (the specialist
    /// client's offer at the top of the Contracts tab), "f5:handbook:accreditation" (the help on a Handbook page),
    /// "f5:advisor:accreditation" (an advisor's card), "f5:cash:50000" (the company's cash for a step that spends). What
    /// came of each goes to the log.
    /// </summary>
    public sealed partial class Hud
    {
        void ShotFeatures5(string arg)
        {
            var net = runner.Net;
            var s = net.Active.state;
            var a = (arg ?? "").Split(':');
            string step = a.Length > 0 ? a[0] : "", x = a.Length > 1 ? a[1] : "", y = a.Length > 2 ? a[2] : "";
            string what = "nothing";
            switch (step)
            {
                case "cash":
                    if (double.TryParse(x, out var cash)) s.economy.cash = cash;
                    net.Spread(s);
                    what = Format.FmtMoney(s.economy.cash);
                    break;
                case "level":
                    // the network level (and a reputation to go with it), for a picture of a later career
                    if (int.TryParse(x, out var level)) net.progress.level = Mathf.Clamp(level, 1, Levels.LEVELS.Count);
                    if (double.TryParse(y, out var rep)) s.reputation = rep;
                    net.Spread(s);
                    what = $"level {net.progress.level}, reputation {Js.S(System.Math.Floor(s.reputation))}";
                    break;
                case "certify":
                {
                    var d = Accreditation.ById(x) ?? Accreditation.SCHEMES[0];
                    var book = net.progress.accreditation ??= new AccreditationBook();
                    bool u = a.Length > 3 && a[3] == "u";
                    var rec = new AuditRecord { site = s.siteId, scheme = d.id, grade = y.Length > 0 ? y : "A", unannounced = u, day = s.day, sampled = 24, onTime = 24 };
                    if (rec.grade != "AA")
                    {
                        rec.minors = 2;
                        rec.findings.Add("Minor: 2 near misses between forklifts and people on foot.");
                        rec.findings.Add("Minor: Late loads: 92% of 24 shipments on time (95% expected).");
                    }
                    AccreditationSystem.Keep(book, rec);
                    var c = AccreditationSystem.Grant(book, rec, s);
                    what = $"{d.@short} {Accreditation.GradeText(c.grade, u)} to day {Format.DayOf(c.until)}";
                    break;
                }
                case "book":
                {
                    if (s.economy.cash < 20000) s.economy.cash = 20000;
                    var r = runner.Commands.BookAudit(x, y == "u");
                    what = r.message;
                    break;
                }
                case "auditing":
                {
                    var au = AccreditationSystem.AuditAt(net.progress, s.siteId);
                    if (au == null)
                    {
                        if (s.economy.cash < 20000) s.economy.cash = 20000;
                        runner.Commands.BookAudit(x, false);
                        au = AccreditationSystem.AuditAt(net.progress, s.siteId);
                    }
                    if (au == null) break;
                    double hour = 60 * SIM_SECONDS_PER_GAME_MINUTE;
                    au.at = s.time - 3 * hour;
                    au.until = au.at + Accreditation.AUDIT_HOURS * hour;
                    net.CheckAccreditation();
                    if (au.findings.Count == 0) au.findings.Add(new AuditFinding { at = s.time - hour, check = AuditCheck.nearMisses, major = false, text = "2 near misses between forklifts and people on foot." });
                    what = $"{au.scheme} audit {Format.ClockString(au.at)} to {Format.ClockString(au.until)}, {au.findings.Count} finding(s)";
                    break;
                }
                case "offer":
                {
                    // the specialist client's offer: every other client is held back for the draw, then let go again
                    var spec = Accreditation.SCHEMES.FirstOrDefault(d => AccreditationSystem.Holds(s, d.id) && s.progress.level >= Sim.Data.Clients.ClientDef(d.client).minLevel);
                    if (spec == null) break;
                    var held = new List<ContractOffer>();
                    foreach (var c in Sim.Data.Clients.CLIENTS)
                        if (c.name != spec.client) held.Add(new ContractOffer { id = $"HOLD-{c.name}", client = c.name, category = c.category, terms = new ContractTerms() });
                    s.contracts.offers.AddRange(held);
                    var o = ContractSystem.MakeOffer(s);
                    s.contracts.offers.RemoveAll(h => h.id.StartsWith("HOLD-"));
                    if (o != null) s.contracts.offers.Insert(0, o);
                    ShowTab(HudTab.contracts);
                    what = o != null ? $"{o.client} {o.id} ({AccreditationViews.OfferLine(o)})" : "no offer";
                    break;
                }
                case "handbook":
                    OpenHandbook(x.Length > 0 ? x : "accreditation");
                    what = handbookTopic;
                    break;
                case "advisor":
                {
                    var tip = Advisor.Make(x.Length > 0 ? x : "accreditation", net.States, net.progress, s, true);
                    if (tip == null) break;
                    advisorForced = true;
                    ShowAdvisor(tip);
                    what = tip.title;
                    break;
                }
            }
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: f5:{arg} -> {what}");
        }
    }
}
