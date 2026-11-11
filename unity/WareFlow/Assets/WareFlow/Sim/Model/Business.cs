using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // The real business (round 4): a career can be run as a contract-logistics firm keeps its books. Work is invoiced and
    // paid for later on the client's terms, the bank lends against the invoices, the building's costs come as rent, rates,
    // insurance and bills, payroll goes out at midnight, pay and prices rise every April, and people leave and are
    // recruited. Everything here is missing on a classic career (Progress.business is null), so a classic career, every
    // test scenario and every save from before plays and saves exactly as it did.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class Progress
    {
        /// <summary>The real business (Config/Business): set at New game or when the player switches a career over; missing on a classic career.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public BusinessState business;
    }

    /// <summary>A client's credit rating (Config/Business CREDIT): A pays on time, B now and then late, C often late and may fail.</summary>
    public enum CreditRating { A, B, C }

    /// <summary>Where an invoice is: today's work still being added up (draft), sent and awaiting payment, paid, or written off.</summary>
    public enum InvoiceStatus { draft, open, paid, bad }

    /// <summary>
    /// The lines of the profit and loss account (BusinessViews): revenue, what the clients take off it, the costs by kind,
    /// and below the line the investment (capex). Saves name them by their words, so new lines go at the end.
    /// </summary>
    public enum BizLine
    {
        /// <summary>Revenue: per-pallet handling (in and out), the contracts' fixed daily charges, and the rest (collections' handling fees).</summary>
        handling, fixedFees, otherRevenue,
        /// <summary>Taken off revenue: service credits for late work, damage claims, and carriers' detention.</summary>
        credits, claims, detention,
        /// <summary>People: the site's own floor staff, agency temps, the office, and recruitment.</summary>
        floorWages, agencyWages, officeWages, recruitment, onCosts,
        /// <summary>The building and equipment.</summary>
        rent, rates, insurance, utilities, upkeep, systems, leases, energy,
        /// <summary>One-off fees (repairs, training, courses, reorders), anything else (forklift hire), bad debts and the bank's interest.</summary>
        fees, otherCosts, badDebts, interest,
        /// <summary>Investment: upgrades, growth, conveyors, research and new sites (kept out of the profit, written off over a year as depreciation).</summary>
        capex,
        /// <summary>Round 5 (Config/StockControl): the clients' stock losses over the shrinkage allowance (off their invoices), and corporation tax (below the operating profit).</summary>
        shrinkage, tax,
    }

    /// <summary>The company's business record (Config/Business): indices, invoices, the monthly accounts and the clients' troubles.</summary>
    public sealed partial class BusinessState
    {
        /// <summary>The career's seed when the books were opened: the clients' credit ratings and every roll are hashed from it.</summary>
        public int seed;
        /// <summary>The game day the real books began.</summary>
        public int since;
        /// <summary>The local market's pay and the company's price list, against where the books began (1 = as then).</summary>
        public double wageIndex = 1;
        public double priceIndex = 1;
        /// <summary>The career year (Peak.YearOf) of the last April pay review; -1 before the first.</summary>
        public int reviewYear = -1;
        /// <summary>Unpaid and today's invoices, oldest first (paid and written-off ones are dropped after a while).</summary>
        public List<Invoice> invoices = new List<Invoice>();
        public int invoiceSeq = 1000;
        /// <summary>The monthly accounts, oldest first (the last thirteen career months).</summary>
        public List<MonthBook> months = new List<MonthBook>();
        /// <summary>The last game day whose company-wide close (interest, the pay review, clients' troubles) has run.</summary>
        public int companyDay;
        /// <summary>Clients in trouble or gone under, by name (CREDIT.troubleDays before they fail).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, ClientCredit> clients;
        /// <summary>Clients put on stop for not paying: no work booked until they pay up; missing while none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<string> onStop;
        /// <summary>Vacancies run short instead of being covered by agency temps (Staff tab); missing while agency covers them.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? noAgencyCover;
        /// <summary>Interest accrued on the overdraft and not yet booked (dollars), and the tick it was last accrued in.</summary>
        public double interestAcc;
        public long interestTick = -1;
        /// <summary>The bank's limit as last worked out, and the tick (Business.CreditLimit): never saved.</summary>
        [JsonIgnore] public long limitTick = -1;
        [JsonIgnore] public double limit;
    }

    /// <summary>One invoice: a site's charges to one client for one day's work, less the service credits and claims against it.</summary>
    public sealed class Invoice
    {
        /// <summary>INV-1001…</summary>
        public string id;
        public string site;
        public string client;
        /// <summary>The game day of the work it bills.</summary>
        public int day;
        public InvoiceStatus status;
        /// <summary>What it charges (handling and fixed charges), and what comes off: service credits (capped) and damage claims.</summary>
        public double amount;
        public double credits;
        public double claims;
        /// <summary>Service credits the cap waived when it was issued.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? waived;
        /// <summary>Sim times: issued (the midnight after the work), due (the client's terms), and when it is to be paid (null: not paying).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? issuedAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? dueAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? payAt;
        /// <summary>Sim time it was paid or written off.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? settledAt;
        /// <summary>What the warehouse lien on a failed client's stock brings back (an invoice of its own, paid by the administrators).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? recovery;

        /// <summary>What the client owes on it: the charges less the credits and claims (negative is a credit note).</summary>
        [JsonIgnore] public double Net => amount - credits - claims;
    }

    /// <summary>A client's money troubles: when they began, and when it went under (Config/Business CREDIT).</summary>
    public sealed class ClientCredit
    {
        /// <summary>Sim time it stopped paying; it fails CREDIT.troubleDays later.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? troubleAt;
        /// <summary>Sim time it went into administration, what it owed then and what the lien brings back.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? failedAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? owed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? recovered;
    }

    /// <summary>One career month's accounts, summed over every site as each day closes.</summary>
    public sealed class MonthBook
    {
        /// <summary>Career month, from 0 (League.MonthOf).</summary>
        public int month;
        /// <summary>Days closed into it.</summary>
        public int days;
        public Dictionary<BizLine, double> lines = new Dictionary<BizLine, double>();
        /// <summary>Each client's month so far, as its work is billed (not only at the day's close): for its share of the costs.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, ClientMonth> clients;
    }

    /// <summary>One client's month: what it was billed, what came off for credits and claims, and the pallets handled for it.</summary>
    public sealed class ClientMonth
    {
        public double billed;
        public double credits;
        public int pallets;
    }

    /// <summary>
    /// A site's real-business counters for the day (missing on a classic career): what the day's revenue and costs were
    /// made of, the cash timing (cash moved less profit booked, so Finances can say what the day did to the cash), and
    /// what is owed at midnight.
    /// </summary>
    public sealed class BizDay
    {
        public int day;
        public Dictionary<BizLine, double> lines = new Dictionary<BizLine, double>();
        /// <summary>Today's cash movements less what the day's profit counts (receipts in, prepaid rent out, invoiced work not yet paid...).</summary>
        public double timing;
        /// <summary>Wages and the day's bills (utilities, upkeep, systems, leases, interest) booked today and paid at midnight.</summary>
        public double wagesOwed;
        public double billsOwed;
        /// <summary>Running accruals not yet booked (fractions of a dollar): overheads by line, and each contract's fixed charge.</summary>
        public Dictionary<BizLine, double> acc = new Dictionary<BizLine, double>();
        public Dictionary<string, double> fixedAcc = new Dictionary<string, double>();
        /// <summary>Wages of agency temps and of the office so far today (fractional; the rest of the wage bill is the floor's).</summary>
        public double agencyWages;
        public double officeWages;
        /// <summary>The month the site's rent, rates and insurance are paid up to (career month, from 0), and what the month's insurance cost.</summary>
        public int paidMonth = -1;
        public double insuranceMonth;
    }

    public sealed partial class Economy
    {
        /// <summary>The real business's day counters at this site (Config/Business); missing on a classic career.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public BizDay biz;
    }

    /// <summary>A post being recruited for (Config/Business RECRUIT): the shift and role, and when the new hire starts.</summary>
    public sealed class Vacancy
    {
        public ShiftId shift;
        public StaffRole role;
        public double readyAt;
    }

    public sealed partial class Staffing
    {
        /// <summary>Posts being recruited for (the real business); missing while none.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<Vacancy> vacancies;
    }

    public sealed partial class StaffMember
    {
        /// <summary>They have resigned (the real business's turnover): they leave once home after this sim time. Missing otherwise.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? leavesAt;
    }

    public sealed partial class ContractOffer
    {
        /// <summary>
        /// A renewal the client put out to tender (the real business): the cut a rival quoted, which the renewal matches;
        /// missing on every other offer.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? rivalCut;
    }

    public sealed partial class ContractTerms
    {
        /// <summary>The fixed daily charge of a contract priced the real way (fixed plus per pallet); missing on a per-pallet one.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? fixedPerDay;
        /// <summary>The company's price index the terms were priced at (indexation at renewal); missing on terms priced the classic way.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? index;
    }
}
