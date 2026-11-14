using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// What a line of the Finances section is: a part of the day's cash change (item), the net of the day's revenue, costs
    /// and penalties (subtotal), the margin (ratio), the cash change itself (total), or the late penalties at risk, which are
    /// in no figure until they are charged (risk).
    /// </summary>
    public enum FinanceRow { item, subtotal, ratio, total, risk }

    /// <summary>One line of the Finances section, as the HUD draws it.</summary>
    public sealed class FinanceLine
    {
        public FinanceRow row;
        public string label;
        /// <summary>Signed whole dollars: + money in, − money out (a subtotal's or total's sum; 0 for the margin).</summary>
        public double amount;
        /// <summary>The figure as the row shows it ("+$12,340", "−$400", "49%").</summary>
        public string value;
        /// <summary>The figure's colour: good green, bad red, warn amber; null for plain ink.</summary>
        public Tone? tone;
        /// <summary>Hover text, or null.</summary>
        public string tip;
    }

    /// <summary>The late penalties the shipments running late now would be charged (FinanceViews.PenaltiesAtRisk).</summary>
    public sealed class PenaltyRisk
    {
        /// <summary>Shipments running late that carry a late penalty.</summary>
        public int count;
        /// <summary>Of them, those late whatever is done now.</summary>
        public int certain;
        /// <summary>What they would be charged if they finish in full, less the accountants' share (whole dollars, positive).</summary>
        public double amount;
        /// <summary>The site office's accountants take a share off each penalty (Helpers.Penalize).</summary>
        public bool disputed;
    }

    /// <summary>A site's purchases, sales, rewards and rescue loan lines today, as the tally has them (MoneyTally.Today).</summary>
    public struct MoneyDay
    {
        /// <summary>Upgrades, growth, conveyors and a site's opening paid today (dollars, positive).</summary>
        public double purchases;
        /// <summary>Forklifts sold back today (dollars, positive): booked as purchases with the money coming in.</summary>
        public double sales;
        /// <summary>Goals', milestones', day targets', the yearly peak's and the guided shift's rewards paid today (dollars).</summary>
        public double rewards;
        /// <summary>The rescue loan today: + the bank's loan paid in, − what went to repay it (dollars).</summary>
        public double loans;
        /// <summary>Lines of today booked before this sim time may have dropped out of the ledger unseen; null when counted from midnight.</summary>
        public double? since;
    }

    /// <summary>The Finances section's figures and lines for one site (FinanceViews.Today).</summary>
    public sealed class FinanceToday
    {
        public double revenue;
        public double wages;
        public double facility;
        public double fees;
        public double penalties;
        public double rewards;
        public double purchases;
        public double sales;
        public double loans;
        /// <summary>
        /// A career that keeps the real books (Config/Business): the day's cash moved less its profit booked (clients' payments
        /// in, work invoiced but not paid yet, payroll and bills paid at midnight, a month's rent ahead); 0 on a classic career.
        /// </summary>
        public double timing;
        /// <summary>Revenue less the day's costs and penalties: the day record's net, a profit target's and the top bar's.</summary>
        public double net;
        /// <summary>Net with the rewards paid, the purchases made, the sales and the rescue loan: what the day has done to the cash at this site.</summary>
        public double cashChange;
        /// <summary>Net as a whole percent of revenue; null with no revenue yet.</summary>
        public double? margin;
        public double? since;
        public PenaltyRisk risk = new PenaltyRisk();
        public List<FinanceLine> lines = new List<FinanceLine>();
        /// <summary>The captions under the lines, in order.</summary>
        public List<string> notes = new List<string>();
    }

    /// <summary>
    /// The Performance tab's Finances lines. Revenue, wages, running costs, fees and penalties are the site's day counters as
    /// Views.Perf has them, and Net today is still their net: the figure the day records, the Previous days table, a profit
    /// target and the top bar go by. Four things move the cash outside them with only a ledger line to show for it: a
    /// purchase (Helpers.Spend with LedgerKind.purchase: an upgrade, growing the building, a conveyor, opening a site), a
    /// forklift sold back (LedgerKind.purchase with the money coming in), a reward the network or the guided shift pays
    /// straight into the cash (a goal, a milestone, a day target, the yearly peak's bonus, the first shift) and the rescue
    /// loan (LedgerKind.loan: the bank's money in, the repayments out at midnight). The HUD
    /// counts those as their lines arrive (<see cref="MoneyTally"/>), and the lines add them after Net today with the cash
    /// change they come to: at one site, and summed over the company's sites, what the cash did since midnight, to the
    /// dollar (Sim.Tools PeakMeter checks the same books). The late penalties at risk stand apart: not charged yet.
    /// </summary>
    public static class FinanceViews
    {
        /// <summary>Lines the ledger keeps: Helpers.AddLedger trims it to its newest 80 (FinanceViewsTests pins the two together).</summary>
        public const int LEDGER_CAP = 80;

        const string NET_TIP = "Revenue less the day's wages, running costs, fees and penalties: the figure the day records, the Previous days table and a profit target go by.";
        const string MARGIN_TIP = "Net today as a share of the day's revenue.";
        const string REWARDS_TIP = "Paid straight into the cash: career goals and milestones met, the day target (paid just after midnight, for the day before), the yearly peak's bonus and the guided shift's reward.";
        const string PURCHASES_TIP = "Upgrades, growing the building, conveyors and opening a site: investments, kept out of the day's costs and Net today.";
        const string SALES_TIP = "Forklifts sold back: money in, kept out of the day's revenue and Net today.";
        const string LOAN_TIP = "The bank's rescue loan paid in, or the share of the takings that went to repay it at midnight: kept out of Net today.";
        const string CASH_TIP = "Net today with the rewards paid, the purchases made and any sale or rescue loan: what the day has done to the cash at this site.";
        const string TIMING_TIP = "The real books: work is paid for on the client's terms, payroll and the day's bills go out at midnight and the rent a month ahead, so the cash moves apart from the day's profit. This is the gap: payments received less work invoiced and not yet paid, less what was paid ahead, and the quarter's corporation tax when it goes out.";

        /// <summary>
        /// A revenue line booked for a reward paid straight into the cash, outside the day's revenue: "Goal: …"
        /// (Network.CheckGoals), "Milestone: …" (Network.CheckMilestones), "Day 12 target" (Network.CheckDaily), "Peak season
        /// bonus (grade A)" (Network's yearly peak) and "Mission: first shift" (ProgressionSystem's guided shift).
        /// </summary>
        public static bool IsReward(LedgerEntry x)
        {
            if (x == null || x.kind != LedgerKind.revenue || string.IsNullOrEmpty(x.label)) return false;
            string l = x.label;
            if (l.StartsWith("Goal: ", StringComparison.Ordinal) || l.StartsWith("Milestone: ", StringComparison.Ordinal) || l == "Mission: first shift") return true;
            // the board's monthly targets and the hall of fame's stars (round 8: Network.CheckBoard, CheckHallStars)
            if (l.StartsWith(Network.BOARD_REWARD, StringComparison.Ordinal) || l.StartsWith(Levels.STAR_REWARD, StringComparison.Ordinal)) return true;
            // the trade league's prizes and awards (Network.CheckLeague)
            if (l.StartsWith(LeagueSystem.PRIZE, StringComparison.Ordinal)) return true;
            if (l.StartsWith("Peak season bonus (grade ", StringComparison.Ordinal) && l.EndsWith(")", StringComparison.Ordinal)) return true;
            const string head = "Day ", tail = " target";
            if (l.Length <= head.Length + tail.Length || !l.StartsWith(head, StringComparison.Ordinal) || !l.EndsWith(tail, StringComparison.Ordinal)) return false;
            for (int i = head.Length; i < l.Length - tail.Length; i++)
                if (l[i] < '0' || l[i] > '9') return false;
            return true;
        }

        /// <summary>The late penalties at risk, less the share the site office's accountants dispute now.</summary>
        public static PenaltyRisk PenaltiesAtRisk(GameState s) => PenaltiesAtRisk(s, s.office != null ? OfficeEffects.Of(s).dispute : 0);

        /// <summary>
        /// The late penalties the shipments running late now (Describe.RunningLate) would be charged, as ShipmentSystem charges
        /// them: the shipment's penalty for the share of its load delivered (what is aboard for a load already on its way, the
        /// whole load for one still at the site or a delivery still to be unloaded), less <paramref name="dispute"/> of it,
        /// rounded per invoice as Helpers.Penalize takes it off. Detention and damage claims are left out. Certain: late
        /// whatever is done now (a delivery past its deadline, a load on the road, one that would arrive late leaving now),
        /// never the guided shift's own two trucks while it holds their clocks for the player.
        /// </summary>
        public static PenaltyRisk PenaltiesAtRisk(GameState s, double dispute)
        {
            var o = new PenaltyRisk { disputed = dispute > 0 };
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (!(sh.penalty > 0) || !Describe.RunningLate(s, sh)) continue;
                bool outbound = sh.type == ShipmentType.outbound;
                double fraction = outbound && Describe.OnItsWay(s, sh) && sh.totalPallets != 0 ? (double)sh.loaded / sh.totalPallets : 1;
                double amount = JsMath.Round(sh.penalty * fraction);
                if (dispute > 0) amount -= MathUtil.Round(amount * dispute);
                if (amount <= 0) continue;
                o.count++;
                o.amount += amount;
                bool own = s.tutorial.active && (sh.truckId == Tutorial.TUTORIAL_TRUCK || sh.truckId == Tutorial.TUTORIAL_OUTBOUND_TRUCK);
                if (!own && (!outbound || sh.status == ShipmentStatus.inTransit || s.time + sh.transitTime > sh.deadline)) o.certain++;
            }
            return o;
        }

        /// <summary>
        /// The Finances lines for a site: <paramref name="p"/> its Views.Perf, <paramref name="money"/> its purchases and
        /// rewards today (MoneyTally.Today), <paramref name="risk"/> its penalties at risk, <paramref name="sites"/> the
        /// company's open sites.
        /// </summary>
        public static FinanceToday Today(GameState s, PerfView p, MoneyDay money, PenaltyRisk risk, int sites)
        {
            var o = new FinanceToday
            {
                revenue = p.revenueToday,
                wages = p.wagesToday,
                fees = p.feesToday,
                // what is left of the day's costs once the wages and fees are out: the running costs
                facility = Math.Max(0, p.costsToday - p.wagesToday - p.feesToday),
                penalties = p.penaltiesToday,
                net = p.revenueToday - p.costsToday - p.penaltiesToday,
                rewards = JsMath.Round(money.rewards),
                purchases = JsMath.Round(money.purchases),
                sales = JsMath.Round(money.sales),
                loans = JsMath.Round(money.loans),
                since = money.since,
                risk = risk ?? new PenaltyRisk(),
            };
            // the real books move the cash apart from the profit (Config/Business): the gap, booked as it happened
            if (Business.On(s) && s.economy.biz != null) o.timing = JsMath.Round(s.economy.biz.timing);
            o.cashChange = o.net + o.rewards - o.purchases + o.sales + o.loans + o.timing;
            o.margin = o.revenue > 0 ? JsMath.Round(o.net / o.revenue * 100) : (double?)null;
            Item(o, "Revenue", o.revenue, Tone.good);
            Item(o, "Staff wages", -o.wages, Tone.bad);
            Item(o, "Facility, equipment & energy", -o.facility, Tone.bad);
            Item(o, "Fees, repairs & training", -o.fees, o.fees != 0 ? Tone.bad : (Tone?)null);
            Item(o, "Penalties, claims & detention", -o.penalties, o.penalties != 0 ? Tone.bad : (Tone?)null);
            Add(o, FinanceRow.subtotal, "Net today", o.net, Format.FmtMoney(o.net, true), o.net >= 0 ? Tone.good : Tone.bad, NET_TIP);
            Add(o, FinanceRow.ratio, "Margin", 0, MarginText(o.margin), null, MARGIN_TIP);
            if (o.rewards != 0 || o.purchases != 0 || o.sales != 0 || o.loans != 0 || o.timing != 0 || o.since != null)
            {
                Item(o, "Rewards: goals & daily target", o.rewards, o.rewards != 0 ? Tone.good : (Tone?)null, REWARDS_TIP);
                Item(o, "Purchases: upgrades & growth", -o.purchases, o.purchases != 0 ? Tone.bad : (Tone?)null, PURCHASES_TIP);
                // only on a day that has them: a forklift sold back, the rescue loan paid in or repaid
                if (o.sales != 0) Item(o, "Sales: forklifts sold back", o.sales, Tone.good, SALES_TIP);
                if (o.loans != 0) Item(o, o.loans > 0 ? "Rescue loan from the bank" : "Rescue loan repaid", o.loans, o.loans > 0 ? Tone.warn : Tone.bad, LOAN_TIP);
                if (o.timing != 0) Item(o, "Cash timing: invoices, payroll & rent", o.timing, o.timing > 0 ? Tone.good : Tone.warn, TIMING_TIP);
                Add(o, FinanceRow.total, "Cash change today", o.cashChange, Format.FmtMoney(o.cashChange, true), o.cashChange >= 0 ? Tone.good : Tone.bad, CASH_TIP);
            }
            if (o.risk.count > 0) Add(o, FinanceRow.risk, "Penalties at risk", -o.risk.amount, Format.FmtMoney(-o.risk.amount), Tone.warn, null);
            if (o.since != null) o.notes.Add($"Rewards and purchases booked today before {Format.ClockString(o.since.Value)} may be missing: the ledger keeps only its newest {LEDGER_CAP} lines, and some of today's earlier ones dropped out before they could be counted.");
            if (o.risk.count > 0) o.notes.Add(RiskNote(o.risk));
            if (sites > 1) o.notes.Add($"Cash is the company's, shared by every site. These figures are {Sites.SiteDef(s.siteId).@short}'s alone, so the cash also moves with the other sites' days.");
            return o;
        }

        /// <summary>The caption under the Recent transactions list.</summary>
        public static string LedgerNote() => $"Newest first. The ledger keeps only its last {LEDGER_CAP} lines and drops older ones.";

        static void Add(FinanceToday o, FinanceRow row, string label, double amount, string value, Tone? tone, string tip) =>
            o.lines.Add(new FinanceLine { row = row, label = label, amount = amount, value = value, tone = tone, tip = tip });

        static void Item(FinanceToday o, string label, double amount, Tone? tone, string tip = null) =>
            Add(o, FinanceRow.item, label, amount, Format.FmtMoney(amount, amount > 0), tone, tip);

        static string MarginText(double? m) => m == null ? "—" : $"{(m.Value < 0 ? "−" : "")}{Format.FmtPct(Math.Abs(m.Value), 0)}";

        static string RiskNote(PenaltyRisk r)
        {
            bool one = r.count == 1;
            string past = r.certain == 0 ? "" : r.certain == r.count ? " (past saving)" : $" ({r.certain} past saving)";
            return $"{Format.Plural(r.count, "shipment")} running late{past}: {(one ? "its late penalty" : "their late penalties")} if {(one ? "it finishes" : "they finish")} in full{(r.disputed ? ", less what your accountants dispute" : "")}. Charged on delivery, so not in the figures above yet.";
        }
    }

    /// <summary>
    /// Each site's purchases and rewards today, kept as their ledger lines arrive (the HUD looks every frame, as it does for
    /// PenaltyTally). Neither has a day total of its own, and the ledger keeps only its newest 80 lines (a few game hours at a
    /// busy site), so what is new since the last look is whatever comes after the last line seen, found by reference from the
    /// end (by time, should it have been trimmed away). A line counts in its clock day (Format.DayOf): purchases and rewards
    /// are booked between ticks or after the day has rolled over, never in the midnight tick before it. A site seen for the
    /// first time (a career loaded, a site opened, a state replaced) is seeded from the ledger's lines of its day; when the
    /// ledger is full and may have dropped some of today's, or dropped lines between two looks, <see cref="MoneyDay.since"/>
    /// says from when the count is sure.
    /// </summary>
    public sealed class MoneyTally
    {
        sealed class SiteMoney
        {
            public GameState state;
            public List<LedgerEntry> ledger;
            /// <summary>The newest line at the last look, and its time then.</summary>
            public LedgerEntry last;
            public double lastT = double.NegativeInfinity;
            /// <summary>The day the sums are for.</summary>
            public int day;
            public double purchases;
            public double sales;
            public double rewards;
            public double loans;
            /// <summary>Lines of that day before this time may have dropped out of the ledger unseen.</summary>
            public double? since;
        }

        readonly Dictionary<string, SiteMoney> sites = new Dictionary<string, SiteMoney>();

        /// <summary>Forget every site (another career on screen).</summary>
        public void Clear() => sites.Clear();

        /// <summary>Count what is new in a site's ledger since the last look; a site not seen before (or a new state for it) is seeded.</summary>
        public void Watch(GameState s)
        {
            var ledger = s?.economy?.ledger;
            if (ledger == null || s.siteId == null) return;
            if (!sites.TryGetValue(s.siteId, out var w) || !ReferenceEquals(w.state, s))
            {
                Seed(s);
                return;
            }
            int n = ledger.Count;
            var newest = n > 0 ? ledger[n - 1] : null;
            bool sameList = ReferenceEquals(ledger, w.ledger);
            if (sameList && ReferenceEquals(newest, w.last)) return;
            int from = 0;
            bool byTime = false;
            if (w.last != null)
            {
                int i = -1;
                if (sameList)
                {
                    i = n - 1;
                    while (i >= 0 && !ReferenceEquals(ledger[i], w.last)) i--;
                }
                if (i >= 0) from = i + 1;
                else byTime = true;
            }
            for (int j = from; j < n; j++)
            {
                var x = ledger[j];
                if (x == null || (byTime && !(x.t > w.lastT))) continue;
                Count(w, x);
            }
            // nothing seen to carry on from, and a full ledger: lines may have been trimmed before this look saw them
            if (from == 0 && n >= FinanceViews.LEDGER_CAP && ledger[0] != null) Unseen(w, ledger[0].t);
            w.ledger = ledger;
            w.last = newest;
            if (newest != null) w.lastT = newest.t;
        }

        /// <summary>A site's purchases and rewards on its current day (looked at first, so it is never behind).</summary>
        public MoneyDay Today(GameState s)
        {
            Watch(s);
            if (s?.siteId == null || !sites.TryGetValue(s.siteId, out var w) || !ReferenceEquals(w.state, s) || w.day != s.day) return new MoneyDay();
            return new MoneyDay { purchases = w.purchases, sales = w.sales, rewards = w.rewards, loans = w.loans, since = w.since };
        }

        void Seed(GameState s)
        {
            var ledger = s.economy.ledger;
            var w = new SiteMoney { state = s, ledger = ledger, day = s.day };
            sites[s.siteId] = w;
            int n = ledger.Count;
            for (int j = 0; j < n; j++)
                if (ledger[j] != null) Count(w, ledger[j]);
            // a full ledger may have dropped lines of today before its oldest
            if (n >= FinanceViews.LEDGER_CAP && ledger[0] != null) Unseen(w, ledger[0].t);
            w.last = n > 0 ? ledger[n - 1] : null;
            if (w.last != null) w.lastT = w.last.t;
        }

        static void Count(SiteMoney w, LedgerEntry x)
        {
            bool purchase = x.kind == LedgerKind.purchase, loan = x.kind == LedgerKind.loan;
            if (!purchase && !loan && !FinanceViews.IsReward(x)) return;
            int day = Format.DayOf(x.t);
            if (day < w.day) return;
            if (day > w.day) Roll(w, day);
            // a purchase is booked as money out (negative), a forklift sold back as a purchase with the money coming in, a
            // reward as money in, and the rescue loan signed as it moved the cash
            if (loan) w.loans += x.amount;
            else if (purchase && x.amount > 0) w.sales += x.amount;
            else if (purchase) w.purchases -= x.amount;
            else w.rewards += x.amount;
        }

        static void Unseen(SiteMoney w, double t)
        {
            int day = Format.DayOf(t);
            if (day < w.day) return;
            if (day > w.day) Roll(w, day);
            w.since = w.since == null ? t : Math.Max(w.since.Value, t);
        }

        static void Roll(SiteMoney w, int day)
        {
            w.day = day;
            w.purchases = 0;
            w.sales = 0;
            w.rewards = 0;
            w.loans = 0;
            w.since = null;
        }
    }
}
