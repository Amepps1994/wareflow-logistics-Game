using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.UiModel
{
    /// <summary>One advisor's tip: when something new first matters, a few words on it and the Handbook page that says more.</summary>
    public sealed class AdvisorTip
    {
        public string id;
        public string title;
        public string text;
        /// <summary>The Handbook page (Handbook topic id) and the tab worth opening ("company", "contracts", or null).</summary>
        public string topic;
        public string tab;
    }

    /// <summary>
    /// The advisor (round 5, new features): a card that explains a part of the game the first time it matters (the
    /// Company tab, accreditations and audits, the league's first month, a client asking for more, a warned incident,
    /// frozen goods on the clock, the real books, peak season, a certificate to renew, rest breaks), once each on this
    /// computer. It only reads the state; which tips have been seen is kept with the game's settings, not in a save.
    /// </summary>
    public static class Advisor
    {
        static AdvisorTip Tip(string id, string title, string text, string topic, string tab = null) =>
            new AdvisorTip { id = id, title = title, text = text, topic = topic, tab = tab };

        /// <summary>Every tip, in the order they are offered when more than one would show.</summary>
        public static readonly string[] IDS =
        {
            "company-tab", "accreditation", "audit-booked", "league", "volume-ask", "warned", "cold-chain", "real-business", "peak", "renewal", "breaks",
            // round 7 (Config/Gameplay7)
            "tight",
            // round 8 (Config/Gameplay8)
            "spot", "overflow",
            // round 7, the office and the staff
            "shift-lead", "people-office",
            // round 8, the office and the staff
            "briefings",
            // audit 2.10: what the overflow store costs, once a call-back has been booked
            "overflow-cost",
        };

        /// <summary>The first tip not yet seen whose moment has come at the site on screen, or null.</summary>
        public static AdvisorTip Next(IList<GameState> states, Progress p, GameState s, ICollection<string> seen)
        {
            if (s == null || p == null || s.gameOver || (s.tutorial != null && s.tutorial.active)) return null;
            foreach (var id in IDS)
            {
                if (seen != null && seen.Contains(id)) continue;
                var t = Make(id, states, p, s);
                if (t != null) return t;
            }
            return null;
        }

        /// <summary>The tip with this id if its moment has come (or whenever, with `force`: the batch pictures), else null.</summary>
        public static AdvisorTip Make(string id, IList<GameState> states, Progress p, GameState s, bool force = false)
        {
            switch (id)
            {
                case "company-tab":
                    if (!force && s.day < 2) return null;
                    return Tip(id, "The Company tab", "Research, the trade league, accreditations and the trophy cabinet live on the Company tab. Research works at every site for good; the league ranks you against four rival firms every month.", "research", "company");
                case "accreditation":
                {
                    if (!force && (s.day < 3 || p.accreditation != null || s.reputation < 70)) return null;
                    var d = Accreditation.ById("iso9001");
                    return Tip(id, "Certificates win work", $"Some clients only work with accredited sites, and pay well for it. An ISO 9001 audit costs {Format.FmtMoney(d.fee)}: book it on the Company tab and keep tomorrow clean for the auditor, and {d.client} can offer you work.", "accreditation", "company");
                }
                case "audit-booked":
                {
                    var a = AccreditationSystem.AuditAt(p, s.siteId);
                    if (a == null) return null;
                    var d = Accreditation.ById(a.scheme);
                    if (d == null) return null;
                    return Tip(id, "Ready for the auditor?", $"The {d.@short} auditor will look hardest at {d.focus}. An accident is always a major finding: keep people and forklifts apart, keep the racks from overflowing, and keep the work on time while they are here. New clients and forklifts can wait until they have left.", "accreditation", "company");
                }
                case "league":
                    if (!force && (p.league == null || p.league.months.Count == 0)) return null;
                    return Tip(id, "Your first league month", "The trade league has scored its first month: on time counts most, then reputation, safety and volume. Win a month for a trophy; every third month the trade's awards are given out.", "league", "company");
                case "volume-ask":
                    foreach (var c in s.contracts.active.ValuesInPlace)
                        if (c.status == ContractStatus.active && c.ask != null && c.ask.answer == null)
                            return Tip(id, "A client wants to send more", $"{c.client} has asked to send more work for the rest of its term. Its card on the Contracts tab shows the busiest hour now and with the extra work: take it, ask for a better rate, or let it pass.", "clients", "contracts");
                    return null;
                case "warned":
                    if (s.warnings == null) return null;
                    foreach (var w in s.warnings.list)
                        if (w.phase == WarnPhase.warned || w.phase == WarnPhase.due)
                            return Tip(id, "Trouble you can see coming", "Some incidents are warned of ahead of time: a sick call before a shift, works at a dock door, a limit on the power. Its card comes in time to plan round it, and its choices cost less than being caught out.", "events");
                    return null;
                case "cold-chain":
                    foreach (var pl in s.pallets.ValuesInPlace)
                        if (pl.warmSince != null)
                            return Tip(id, "Frozen goods on the clock", $"A frozen pallet out of the freezer has {Js.S(Operations.COLD_CHAIN.minutes)} minutes before it is written off. Frozen work goes first; keep the doors their trucks need free.", "stock");
                    return null;
                case "real-business":
                    if (!force && (p.business == null || s.day < p.business.since + 1)) return null;
                    return Tip(id, "Keeping real books", "Clients now pay their invoices on their own terms, payroll goes out at midnight and rent a month ahead, so cash can run short while the business makes a profit. The Company tab has the month's accounts and a week's forecast.", "money", "company");
                case "peak":
                    if (!force && Peak.PeakInfoOf(s.day).phase != PeakPhase.coming) return null;
                    return Tip(id, "Peak season is coming", "In a few days the carriers book far more trucks and every pallet pays more. Get the doors, forklifts and crews ready now: agency crews can be hired for the peak.", "events");
                case "renewal":
                {
                    var certs = p.accreditation?.certs;
                    if (certs == null) return null;
                    foreach (var c in certs)
                        if (c.site == s.siteId && c.lapsed != true && s.time < c.until && c.until - s.time <= Accreditation.RENEW_FROM_DAYS * Balance.DAY_SIM_SECONDS)
                        {
                            var d = Accreditation.ById(c.scheme);
                            return Tip(id, "A certificate to renew", $"{d?.@short ?? c.scheme} at {s.siteName} ends on day {Format.DayOf(c.until)}. Book the renewal audit now and the new term runs on from the old one's end.", "accreditation", "company");
                        }
                    return null;
                }
                case "tight":
                {
                    // round 7: the first order running late at a site, from day 2 (Promises, BackOrders, ReorderLevels)
                    const string text = "Its panel can ring the customer for a later time: a discount instead of a late penalty. A client's card can have short orders followed by back orders, and the Stock tab's reorder levels book a delivery before a product runs out.";
                    if (force) return Tip(id, "An order that will miss its time", text, "tight");
                    if (s.day < 2) return null;
                    foreach (var sh in s.shipments.ValuesInPlace)
                        if (Promises.Applies(s, sh) && sh.agreed == null && Describe.RunningLate(s, sh))
                            return Tip(id, "An order that will miss its time", $"{sh.id} for {sh.customer} will be late. {text}", "tight");
                    return null;
                }
                case "spot":
                {
                    // round 8: a quiet site from day 2 with spot work off: racks under half full, nothing waiting for a door (SpotWork)
                    const string text = "Switch on Spot work on the Contracts tab: urgent orders, more on an order, loads in and out the same day and short storage, paid over the contract rates. Take only what your doors and racks have room for.";
                    if (force) return Tip(id, "Room to spare", text, "spot");
                    if (s.day < 2 || SpotWork.On(s) || !SpotWork.Available(s)) return null;
                    if (Gameplay8Views.RacksFull(s, Layout.Site.GetLayout(s)) >= 0.5 || ReorderLevels.YardBacked(s)) return null;
                    return Tip(id, "Room to spare", text, "spot");
                }
                case "overflow":
                {
                    // round 8: the general racks nine tenths full (OverflowStore)
                    const string text = "Deliveries cannot unload into full racks, and the yard backs up behind them. The Stock tab's Overflow store takes free pallets of the slow movers for a fee and a nightly rent, and brings them back when they are wanted.";
                    if (force) return Tip(id, "The racks are nearly full", text, "spot");
                    if (Gameplay8Views.RacksFull(s, Layout.Site.GetLayout(s)) < 0.9) return null;
                    return Tip(id, "The racks are nearly full", text, "spot");
                }
                case "overflow-cost":
                {
                    // audit 2.10: the first call-back from the overflow store (by hand, for an order or for a reorder level)
                    string text = $"A pallet there and back costs two trips, two visits to a door and four forklift moves, and {Format.FmtMoney(OVERFLOW.perPalletNight)} a night: the store pays for stock the orders leave alone for days, not for what they want this evening. The Stock tab keeps {Js.S(Config.Contracts.COVER_HOURS)} hours of each product's orders in the racks; send the slow movers, and leave reorder levels to call stock back before buying more.";
                    if (force) return Tip(id, "When the overflow store pays", text, "spot");
                    if (s.overflow == null || !s.shipments.Some(OverflowStore.Recalling)) return null;
                    return Tip(id, "When the overflow store pays", text, "spot");
                }
                case "breaks":
                    if (!force && (s.metrics.breaksToday ?? 0) == 0) return null;
                    return Tip(id, "Rest breaks", $"Everyone gets a {Js.S(Operations.BREAKS.minutes)}-minute break in their shift, a few at a time, so the floor never stops. A forklift whose operator is on a break waits parked, or on charge.", "people");
                case "shift-lead":
                {
                    // from day 3, with someone Skilled to promote and no shift led yet
                    if (!force && (s.day < 3 || s.staff == null)) return null;
                    bool led = false, candidate = false;
                    foreach (var sh in Staff.SHIFT_IDS)
                    {
                        if (LeadSystem.LeadOf(s, sh) != null) led = true;
                        else if (LeadViews.Candidates(s, sh).Count > 0) candidate = true;
                    }
                    if (!force && (led || !candidate)) return null;
                    return Tip(id, "Shift leads", $"Make a Skilled or Expert person the lead of their shift (Staff tab → Shift leads) for {Format.FmtMoney(Leads.LEADS.pay)} an hour more: the crew works a little faster and safer while they are at work, and a lead is not worn down.", "people", "staff");
                }
                case "people-office":
                {
                    // both floors of the office rented and neither of the people office's desks taken
                    var fx = OfficeEffects.Of(s);
                    if (!force && (s.upgrades.Get(UpgradeId.siteOffice) < 3 || fx.staffed[OfficeRole.hr] > 0 || fx.staffed[OfficeRole.safety] > 0)) return null;
                    return Tip(id, "The people office", "With both floors of the office block, the people office has desks for an HR advisor (fewer sick calls and resignations, posts filled sooner, calmer Experts) and a health and safety advisor (fewer near misses and accidents). Fill them from the Staff tab → Site office.", "people", "staff");
                }
                case "briefings":
                {
                    // round 8: a shift has a lead, and briefings are off
                    bool led = false;
                    if (s.staff != null) foreach (var sh in Staff.SHIFT_IDS) if (LeadSystem.LeadOf(s, sh) != null) led = true;
                    if (!force && (!led || BriefingSystem.On(s))) return null;
                    return Tip(id, "Start-of-shift briefings", $"Your shift leads can brief their crews before each shift (Staff tab → Shift leads): {Js.S(Briefings.BRIEFING.minutes)} minutes at the board in the break area, paid, and the crew then works {Js.S(JsMath.Round((Briefings.BRIEFING.pace - 1) * 100))}% faster and keeps to the walkways while its lead is at work.", "people", "staff");
                }
            }
            return null;
        }
    }
}
