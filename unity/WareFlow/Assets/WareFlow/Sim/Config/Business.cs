using System;
using WareFlow.Sim.Data;

namespace WareFlow.Sim.Config
{
    /// <summary>
    /// The real business (round 4, "make the business side as real as possible"): what a contract-logistics firm's books
    /// look like, scaled to the game's money and its calendar (a game week is a month, so a year is 84 game days). Each
    /// figure says what it stands for in a real firm. Sources are in briefs/business-4/README.md. Units: dollars, game days and
    /// hours, shares (0..1).
    ///
    /// A career with the real business: work is invoiced each midnight and paid on the client's terms, a day or three
    /// later, by clients rated A, B or C for credit; the bank lends against the invoices not yet due; contracts are priced
    /// with a fixed daily charge plus a rate per pallet; the building's cost comes as rent and rates and insurance paid a
    /// month ahead and as bills paid daily; payroll goes out at midnight; pay and prices rise each April; people resign and
    /// are recruited, with agency temps covering the gap. A classic career has none of it.
    /// </summary>
    public static class Business
    {
        /// <summary>Game days in a year of the career's calendar (twelve months of a game week each).</summary>
        public const double YEAR_DAYS = 84;

        /// <summary>The career keeps the real books.</summary>
        public static bool On(GameState s) => s?.progress?.business != null;

        /// <summary>A forklift's own running cost a game hour here: the real books' lease (FACILITY.leasePerHour) or the classic figure for the site's size (Warehouse.ForkliftPerHour).</summary>
        public static double ForkliftPerHour(GameState s) => On(s) ? FACILITY.leasePerHour : Warehouse.ForkliftPerHour(s);

        /// <summary>The building's running cost a game hour at `size` as the upgrade cards give it: the classic figure (Warehouse.SIZES), or the one the real books are scaled from (FACILITY.perHour).</summary>
        public static double BuildingPerHour(GameState s, int size) => On(s) ? FACILITY.perHour[Math.Max(0, Math.Min(FACILITY.perHour.Length - 1, size - 1))] : Warehouse.SizeDef(size).facilityPerHour;

        /// <summary>
        /// Clients' credit (credit ratings, payment and failure). Real firms check a client's credit before signing: an
        /// A-rated client pays to the day, a B now and then a little late, a C (a small or stretched business) often late,
        /// and a C is the one that goes into administration owing money. Riskier work pays a little better.
        /// </summary>
        public static class CREDIT
        {
            /// <summary>Shares of the clients rated A and B (the rest are C).</summary>
            public const double shareA = 0.5;
            public const double shareB = 0.35;
            /// <summary>The chance an invoice is paid late, by rating, and by up to how many days.</summary>
            public static readonly double[] lateChance = { 0.05, 0.25, 0.5 };
            public static readonly int[] lateDays = { 1, 1, 2 };
            /// <summary>Accountants chase what is owed: each one (by strength) takes this share off the chance of a late payment, down to `chaseFloor` of it.</summary>
            public const double chase = 0.3;
            public const double chaseFloor = 0.35;
            /// <summary>
            /// The chance a day that a client in business with the company runs into trouble, by rating: about one B client
            /// in eight and one C client in two a year. In trouble it stops paying, and `troubleDays` later it fails.
            /// </summary>
            public static readonly double[] troublePerDay = { 0, 0.0015, 0.009 };
            public const double troubleDays = 2;
            /// <summary>
            /// The warehouse lien: a warehouse may hold a client's goods for what it is owed and sell them. When a client
            /// fails, the lien on its stock brings back this share of the debt a day later; the rest is a bad debt.
            /// </summary>
            public const double lienRecovery = 0.45;
            /// <summary>Game days a failed client is gone (in administration, then under new owners).</summary>
            public const double awayDays = 21;
            /// <summary>What a client's offers pay for its rating: C-rated work pays a twentieth more for the risk.</summary>
            public static readonly double[] pay = { 1, 1, 1.05 };
            /// <summary>An account put on stop for not paying is booked no work until it has paid what is overdue.</summary>
            public const string stopNote = "On stop: no new work until it pays what is overdue.";
        }

        /// <summary>
        /// Payment terms: game days from the invoice (issued the midnight after the work) to the day it is due. Real 3PL
        /// clients pay 30 to 60 days from the invoice; in the game's calendar a month is a game week, so this is the same
        /// month or so, rounded to whole days. The big bulk shippers impose the longest terms.
        /// </summary>
        public static class TERMS
        {
            public const int express = 1;
            public const int steady = 2;
            public const int bulk = 3;
            /// <summary>One-off loads booked outside a contract pay on a day's terms.</summary>
            public const int spot = 1;
            /// <summary>The hours of the due day payments come in.</summary>
            public const double payFrom = 9;
            public const double payTo = 16;
        }

        /// <summary>
        /// How contracts are priced: a fixed daily charge for the space, systems and management the client's work ties up,
        /// and a rate per pallet in and out for the labour (the "fixed plus variable" or hybrid model most contract
        /// logistics firms use: the fixed part covers the warehouse, equipment and technology, the variable part the
        /// labour). At the forecast volume it pays what the per-pallet rate alone would.
        /// </summary>
        public static class PRICING
        {
            /// <summary>The share of a contract's expected daily value charged as its fixed daily charge (the per-pallet rates lose as much).</summary>
            public const double fixedShare = 0.25;
            /// <summary>
            /// The real market's rates against the classic game's: contract logistics is won on price in tenders, so the work pays
            /// a fifth less than the classic rates (a seller's market). With the costs below, a well-run site makes something
            /// like a quarter of its revenue before interest and depreciation, a sloppy one nothing; real firms make about 7%,
            /// but they do not have an incident card every half hour.
            /// </summary>
            public const double market = 0.8;
            /// <summary>Service credits on one invoice (a day's work for one client) are capped at this share of its charges, as real SLAs cap them.</summary>
            public const double creditCap = 0.25;
        }

        /// <summary>
        /// Re-tendering: at the end of a term many clients put their work out to tender, and a rival's lower quote sets the
        /// price of the renewal (real 3PL contracts are re-bid at renewal; procurement teams use the rival's price to
        /// negotiate). The bulk shippers most often, the express clients least; the cut a rival quotes is 2-6%.
        /// </summary>
        public static class RETENDER
        {
            public const double bulk = 0.6;
            public const double steady = 0.3;
            public const double express = 0.15;
            public const double cutLow = 0.02;
            public const double cutHigh = 0.06;
        }

        /// <summary>
        /// The bank: an overdraft of the classic credit line, and invoice finance on top (a real firm's bank advances most of
        /// the value of the invoices that are not yet overdue). Interest on the overdrawn balance, booked daily.
        /// </summary>
        public static class BANK
        {
            /// <summary>Share of the open invoices not yet overdue the bank advances.</summary>
            public const double advance = 0.8;
            /// <summary>Interest a year on an overdrawn balance (base rate plus the bank's margin).</summary>
            public const double rate = 0.12;
        }

        /// <summary>
        /// What running a building costs, as shares of the classic figure for its size (FACILITY.perHour: Warehouse.SIZES
        /// facilityPerHour as it was until audit 2.10), FACILITY.scale times over: rent (about half, as for a leased
        /// warehouse), business rates (property tax), insurance, utilities, upkeep (maintenance, cleaning and security) and
        /// systems (the warehouse management system and IT). Rent, rates and insurance are paid a month ahead; the rest daily, as direct debits.
        /// </summary>
        public static class FACILITY
        {
            /// <summary>
            /// The real building's cost against the classic figure for its size: the classic running cost is a peppercorn (a
            /// couple of percent of a site's revenue); a leased warehouse's rent, rates and bills come to nearer a tenth.
            /// </summary>
            public const double scale = 4;
            public const double rent = 0.46;
            public const double rates = 0.12;
            public const double insurance = 0.07;
            public const double utilities = 0.18;
            public const double upkeep = 0.09;
            public const double systems = 0.08;

            /// <summary>Heating and lighting by calendar month (January first): dearer in winter, cheaper in summer; an average month is 1.</summary>
            public static readonly double[] utilitiesMonth = Normalise(new[] { 1.3, 1.25, 1.1, 0.95, 0.85, 0.8, 0.8, 0.8, 0.9, 1.0, 1.15, 1.3 });

            /// <summary>Insurers price on the claims record: each accident in the last `accidentDays` adds this much to the next month's premium, up to `accidentMax`.</summary>
            public const double accidentLoad = 0.25;
            public const double accidentMax = 1.0;
            public const int accidentDays = 14;
            /// <summary>Risk controls the insurer credits: guard rails and walkways, and safety training, each this much off.</summary>
            public const double controlDiscount = 0.1;

            /// <summary>
            /// The classic running cost a game hour the real building's lines are scaled from: by size (small unit, warehouse,
            /// distribution centre) and for a site from before sizes. Audit 2.10 raised the classic figures (Warehouse.SIZES
            /// facilityPerHour) to weigh on a big network's books; the real business already pays a real building's rent,
            /// rates and bills (`scale`), so it keeps the figures it was set from.
            /// </summary>
            public static readonly double[] perHour = { 16, 27, 38 };
            public const double legacyPerHour = 27;

            /// <summary>The classic figure a game hour that a site's real building costs are scaled from (FACILITY.perHour).</summary>
            public static double PerHour(ISizedSite s) => s.Building != null ? perHour[Math.Max(0, Math.Min(perHour.Length - 1, s.Building.size - 1))] : legacyPerHour;

            /// <summary>
            /// Each forklift's full-service lease, paid daily: the classic per-forklift running cost until 2.10. It does not
            /// follow the classic figure's rise in audit 2.10 (Warehouse.SIZES forkliftPerHour, up to $30), for the same reason as
            /// the building: the real books' costs were set as a real firm's, and the real business was the leaner of the two.
            /// </summary>
            public const double leasePerHour = 14;

            static double[] Normalise(double[] xs)
            {
                double sum = 0;
                foreach (var x in xs) sum += x;
                var o = new double[xs.Length];
                for (int i = 0; i < xs.Length; i++) o[i] = xs[i] * xs.Length / sum;
                return o;
            }
        }

        /// <summary>
        /// The April pay review: the market rate for warehouse work rises (real warehouse pay has risen 3.5 to 5.5% a year),
        /// and the company's price list follows the costs (6 parts wages to 4 of general inflation), so new contracts and
        /// renewals are priced up while the running ones keep their rates until they renew.
        /// </summary>
        public static class REVIEW
        {
            /// <summary>Calendar month of the review (April, 0-based).</summary>
            public const int month = 3;
            public const double wageLow = 0.035;
            public const double wageHigh = 0.055;
            public const double inflationLow = 0.02;
            public const double inflationHigh = 0.04;
            public const double wageWeight = 0.6;
        }

        /// <summary>
        /// Staff turnover: warehouses lose about two in five people a year (US warehouse turnover is put at 35 to 49%). Pay
        /// against the market, welfare, the night shift and how settled someone is move it. A resignation runs to the end
        /// of their next shift. Not in a career's first days.
        /// </summary>
        public static class TURNOVER
        {
            public const double perYear = 0.4;
            public const int firstDay = 3;
            public const double payBelow = 1.8;
            public const double payAbove = 0.6;
            /// <summary>Welfare below MORALE.poor, and at MORALE.good or above.</summary>
            public const double welfarePoor = 1.4;
            public const double welfareGood = 0.8;
            public const double night = 1.25;
            /// <summary>By skill: rookies leave most (new starters often go in their first weeks), Experts least.</summary>
            public static readonly double[] skill = { 1.25, 0.9, 0.6 };
            /// <summary>The most anyone's chance a day can be.</summary>
            public const double maxPerDay = 0.05;
        }

        /// <summary>
        /// Employer's on-costs on the company's own staff: payroll taxes, pension contributions and holiday pay, about a fifth
        /// on top of the wage (US employers' burden is put at 18 to 35%). An agency temp's rate includes them already.
        /// </summary>
        public static class PAYROLL
        {
            public const double onCosts = 0.22;
        }

        /// <summary>
        /// Recruitment: a post is advertised, interviewed for and filled (real warehouses take one to three weeks and spend a
        /// few thousand dollars a hire; here, in the compressed calendar, hours and a fee). Agency temps cover a floor post
        /// meanwhile at the agency's rate (Peak.crewPremium, the 25 to 40% a staffing agency marks a temp up); an office desk
        /// stays empty until its hire starts.
        /// </summary>
        public static class RECRUIT
        {
            public const double floorHours = 16;
            public const double officeHours = 24;
            /// <summary>The fee for a hire (advertising, the agency's placement fee, checks and induction), paid when the new hire starts.</summary>
            public const double floorFee = 600;
            public const double officeFee = 1500;
            /// <summary>An operations manager in the office runs recruitment quicker: this share off the lead time.</summary>
            public const double managerCut = 0.25;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Hashes: every roll is a hash of the business's seed and what it is about, never the game's random stream
        // -------------------------------------------------------------------------------------------------------------

        /// <summary>A number in [0, 1) from the seed and any words: the same each time it is asked.</summary>
        public static double Roll(int seed, string what)
        {
            int h = seed;
            unchecked
            {
                foreach (char ch in what ?? "") h = h * 31 + ch;
                return People.PersonHash(seed ^ 0x3c6ef372, h) / 4294967296.0;
            }
        }

        /// <summary>A client's credit rating: fixed for the career, hashed from the business's seed and its name.</summary>
        public static CreditRating Rating(int seed, string client)
        {
            double r = Roll(seed, "rating:" + client);
            return r < CREDIT.shareA ? CreditRating.A : r < CREDIT.shareA + CREDIT.shareB ? CreditRating.B : CreditRating.C;
        }

        public static CreditRating Rating(GameState s, string client) => Rating(s.progress.business?.seed ?? s.seed, client);

        /// <summary>A client's payment terms in game days, by how it works (Data/Clients style); a one-off load's are TERMS.spot.</summary>
        public static int TermsDays(string client)
        {
            var def = Clients.ClientDef(client);
            if (def == null) return TERMS.spot;
            return def.style == ClientStyle.express ? TERMS.express : def.style == ClientStyle.bulk ? TERMS.bulk : TERMS.steady;
        }

        /// <summary>What a rating means, in a few words for an offer or the debtors list.</summary>
        public static string RatingWords(CreditRating r) =>
            r == CreditRating.A ? "pays on time" : r == CreditRating.B ? "sometimes pays late" : "often pays late; may fail";

        /// <summary>The market wage and the price list against when the books began (1 on a classic career).</summary>
        public static double WageIndex(GameState s) => s?.progress?.business?.wageIndex ?? 1;
        public static double PriceIndex(GameState s) => s?.progress?.business?.priceIndex ?? 1;
    }
}
