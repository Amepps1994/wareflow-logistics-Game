using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    /// <summary>What an auditor looks at during an audit (Systems/AccreditationSystem).</summary>
    public enum AuditCheck
    {
        /// <summary>The share of shipments on time in the audit window (with the day before's records when the window saw too few).</summary>
        onTime,
        /// <summary>Orders that went on time but not in full or not undamaged.</summary>
        perfect,
        /// <summary>An accident between a person and a forklift.</summary>
        accidents,
        /// <summary>Near misses between people on foot and forklifts.</summary>
        nearMisses,
        /// <summary>A frozen pallet out of the cold chain too long.</summary>
        cold,
        /// <summary>Stock written off or found missing at a recount.</summary>
        shrink,
        /// <summary>The general racks over-full: pallets in the aisles, no room to work safely.</summary>
        full,
    }

    /// <summary>One accreditation scheme: who it is for, what it asks before an audit, what the auditor checks and what it opens.</summary>
    public sealed class SchemeDef
    {
        public string id;
        /// <summary>Its full name ("BRCGS Storage & Distribution") and the short one used in lists ("BRCGS").</summary>
        public string title;
        public string @short;
        /// <summary>What it is, in a sentence or two (the Company tab's card).</summary>
        public string blurb;
        /// <summary>Network level that opens it.</summary>
        public int level;
        /// <summary>The certification body's fee for each audit (first or renewal), paid when it is booked.</summary>
        public double fee;
        /// <summary>Another scheme the site must hold first (ISO 9001 under the food and medicines standards), or null.</summary>
        public string needsScheme;
        /// <summary>A research project the company must have finished first (TAPA asks for gate cameras), or null.</summary>
        public string needsResearch;
        /// <summary>The site needs a cold room (GDP), a hazard cage (ADR) and safety training for its crews (ADR).</summary>
        public bool needsColdRoom;
        public bool needsHazard;
        public bool needsTraining;
        /// <summary>Clients' lines of business (Data/Clients categories) whose offers at a certified site pay `premium` more.</summary>
        public string[] industries;
        public double premium;
        /// <summary>The specialist client (Data/Clients) that only offers work to a site holding it.</summary>
        public string client;
        /// <summary>What the auditor checks, and which of those findings are major for this scheme.</summary>
        public AuditCheck[] checks;
        public AuditCheck[] strict = new AuditCheck[0];
        /// <summary>What the auditor looks hardest at, in words ("the cold chain, damaged stock and housekeeping").</summary>
        public string focus;
        /// <summary>The industries it opens, in words, for its card ("food clients").</summary>
        public string industryWords;
    }

    /// <summary>
    /// Accreditations (round 5, new features): the certificates real warehouses hold to win work in particular trades, each
    /// earned site by site in an audit. A site books an audit (announced for the next morning, or unannounced on one of the
    /// next few days), the certification body's auditor spends a working day on the floor and grades what they see, and a
    /// pass is a certificate for six months of the site calendar. A certified site gets offers from the scheme's own
    /// specialist client and better pay from the trades that value it. Modelled on the real schemes: BRCGS grades AA to D
    /// on its count of non-conformities, with "+" for an unannounced audit and a certificate for a year (six months after a
    /// D); ISO 9001, TAPA FSR, GDP and ADR are pass or fail in life, graded here the same way so a better audit counts for
    /// more. Nothing changes for a site that never books one: no offer, price or random draw moves.
    /// </summary>
    public static class Accreditation
    {
        /// <summary>Game hours an auditor spends on site, and the hour an announced audit starts (the morning after it is booked).</summary>
        public const double AUDIT_HOURS = 8;
        public const double START_HOUR = 8;
        /// <summary>A booking before this hour is audited the same morning; later, the next.</summary>
        public const double SAME_DAY_BEFORE = 6;
        /// <summary>
        /// Game hours before an announced auditor arrives that the site is told to get ready (18:00 the evening before an
        /// 08:00 audit): from then until the auditor leaves, new clients, forklifts and building work only add traffic and
        /// work under their eyes (audit 2.10: the growing players kept signing and buying through Audit day).
        /// </summary>
        public const double EVE_HOURS = 14;
        /// <summary>An unannounced auditor comes on one of the next UNANNOUNCED_DAYS days, arriving between these hours.</summary>
        public const int UNANNOUNCED_DAYS = 3;
        public const int UNANNOUNCED_EARLIEST = 7;
        public const int UNANNOUNCED_LATEST = 10;

        /// <summary>Shipments the auditor wants to see to judge the service; with fewer in the window, the day before's records are read too.</summary>
        public const int MIN_SAMPLE = 6;
        /// <summary>On time at or above GOOD is clean; a minor finding down to MINOR, two down to MAJOR, a major one below it.</summary>
        public const double ON_TIME_GOOD = 0.95;
        public const double ON_TIME_MINOR = 0.90;
        public const double ON_TIME_MAJOR = 0.80;
        /// <summary>Orders on time but short or damaged: a minor finding for every this many, at most PERFECT_CAP of them.</summary>
        public const int PERFECT_PER = 2;
        public const int PERFECT_CAP = 3;
        /// <summary>Near misses: a minor finding for every this many (one each where the scheme is strict on them), at most NEAR_MISS_CAP.</summary>
        public const int NEAR_MISS_PER = 2;
        public const int NEAR_MISS_CAP = 4;
        /// <summary>Most findings for cold-chain breaches and stock losses in one audit.</summary>
        public const int COLD_CAP = 3;
        public const int SHRINK_CAP = 2;
        /// <summary>The general racks this full at one of the auditor's looks is a housekeeping finding (once).</summary>
        public const double FULL_SHARE = 0.97;

        /// <summary>A major finding counts as this many minor ones; three majors fail an audit outright.</summary>
        public const int MAJOR_POINTS = 4;
        public const int FAIL_MAJORS = 3;

        /// <summary>The grades, best first, with the most points each allows (a minor finding is a point); past the last, the audit fails.</summary>
        public static readonly (string grade, int points)[] GRADES = { ("AA", 1), ("A", 3), ("B", 5), ("C", 8), ("D", 11) };

        /// <summary>A certificate runs this many game days (six months of the site calendar; three after a D).</summary>
        public const int VALID_DAYS = 42;
        public const int VALID_DAYS_D = 21;
        /// <summary>A renewal audit can be booked this many days before the certificate ends; the warning comes WARN_DAYS before.</summary>
        public const int RENEW_FROM_DAYS = 7;
        public const int WARN_DAYS = 3;
        /// <summary>Days to wait before booking again after a failed audit.</summary>
        public const int RETRY_DAYS = 2;

        /// <summary>Reputation a certificate brings when it is granted: AA, then A and B; one more for an unannounced audit passed.</summary>
        public const double REP_AA = 2;
        public const double REP_AB = 1;
        public const double REP_UNANNOUNCED = 1;

        /// <summary>A specialist client's rates over the usual ones (they pay for the certificate and the care it stands for).</summary>
        public const double SPECIALIST_PAY = 1.3;

        /// <summary>Finished audits kept in the record.</summary>
        public const int KEEP_HISTORY = 16;

        public static readonly List<SchemeDef> SCHEMES = new List<SchemeDef>
        {
            new SchemeDef
            {
                id = "iso9001", title = "ISO 9001 quality management", @short = "ISO 9001", level = 1, fee = 4000,
                blurb = "A quality management system: written procedures, records and checks, so every order goes out the same way. Most contract logistics clients ask for it, and the food and medicines standards build on it.",
                industries = new[] { "Retail", "Hardware", "Industrial", "Construction", "Packaging" }, premium = 0.04, industryWords = "retail, hardware, industrial, construction and packaging clients",
                client = "Castlegate Motors",
                checks = new[] { AuditCheck.onTime, AuditCheck.perfect, AuditCheck.accidents, AuditCheck.shrink, AuditCheck.full },
                focus = "orders on time and in full, the stock records and the racks' housekeeping",
            },
            new SchemeDef
            {
                id = "brcgs", title = "BRCGS Storage & Distribution", @short = "BRCGS", level = 2, fee = 6500, needsScheme = "iso9001",
                blurb = "The food trade's standard for storage and distribution: temperature records, clean and tidy racking, damaged stock kept away from orders. Supermarkets and food makers ask for it.",
                industries = new[] { "Grocery", "Frozen food", "Food service" }, premium = 0.06, industryWords = "grocery, frozen food and food service clients",
                client = "Crestwood Confectionery",
                checks = new[] { AuditCheck.onTime, AuditCheck.perfect, AuditCheck.cold, AuditCheck.accidents, AuditCheck.nearMisses, AuditCheck.full },
                strict = new[] { AuditCheck.cold },
                focus = "the cold chain, damaged stock and housekeeping",
            },
            new SchemeDef
            {
                id = "tapa", title = "TAPA FSR facility security", @short = "TAPA", level = 2, fee = 7500, needsResearch = "gate-cameras",
                blurb = "The Transported Asset Protection Association's security standard for sites that hold high-value goods: cameras at the gate, controlled doors and no unexplained stock losses.",
                industries = new[] { "Electronics" }, premium = 0.06, industryWords = "electronics clients",
                client = "Apex Mobile",
                checks = new[] { AuditCheck.onTime, AuditCheck.shrink, AuditCheck.perfect, AuditCheck.accidents },
                strict = new[] { AuditCheck.shrink },
                focus = "stock losses, the gate and damaged loads",
            },
            new SchemeDef
            {
                id = "gdp", title = "GDP for medicines", @short = "GDP", level = 3, fee = 9000, needsScheme = "iso9001", needsColdRoom = true,
                blurb = "Good Distribution Practice, the regulator's rules for storing and moving medicines: a mapped, monitored cold room, a responsible person and a record for every batch. Drug makers will not use a site without it.",
                industries = new[] { "Healthcare" }, premium = 0.08, industryWords = "healthcare clients",
                client = "Meridian Pharma",
                checks = new[] { AuditCheck.onTime, AuditCheck.cold, AuditCheck.perfect, AuditCheck.accidents },
                strict = new[] { AuditCheck.cold },
                focus = "the cold chain above all, then damaged and late loads",
            },
            new SchemeDef
            {
                id = "adr", title = "ADR dangerous goods approval", @short = "ADR", level = 4, fee = 8000, needsHazard = true, needsTraining = true,
                blurb = "Approval to store and load dangerous goods under ADR: a hazard cage, a dangerous goods safety adviser, trained crews and a clean safety record. Chemical and battery makers need it.",
                industries = new[] { "Chemicals" }, premium = 0.08, industryWords = "chemicals clients",
                client = "Voltcell Energy",
                checks = new[] { AuditCheck.accidents, AuditCheck.nearMisses, AuditCheck.onTime, AuditCheck.full },
                strict = new[] { AuditCheck.nearMisses },
                focus = "safety: accidents and near misses on the floor",
            },
        };

        static readonly Dictionary<string, SchemeDef> BY_ID = Index();

        static Dictionary<string, SchemeDef> Index()
        {
            var o = new Dictionary<string, SchemeDef>();
            foreach (var d in SCHEMES) o[d.id] = d;
            return o;
        }

        /// <summary>The scheme with this id, or null.</summary>
        public static SchemeDef ById(string id) => id != null && BY_ID.TryGetValue(id, out var d) ? d : null;

        /// <summary>The scheme whose specialist client this is, or null for every other client.</summary>
        public static SchemeDef OfClient(string client)
        {
            if (client == null) return null;
            foreach (var d in SCHEMES)
                if (d.client == client) return d;
            return null;
        }

        /// <summary>The products only the specialist clients bring (their main lines), which no level-up lists among the goods it opens.</summary>
        public static readonly HashSet<string> SPECIALIST_SKUS = new HashSet<string> { "AUT-P", "CNF-S", "PHN-X", "VAC-F", "BAT-L" };

        /// <summary>The grade a count of findings earns, or null when it fails (FAIL_MAJORS majors, or more points than D allows).</summary>
        public static string GradeFor(int majors, int minors)
        {
            if (majors >= FAIL_MAJORS) return null;
            int points = majors * MAJOR_POINTS + minors;
            foreach (var (grade, max) in GRADES)
                if (points <= max) return grade;
            return null;
        }

        /// <summary>Game days a certificate at this grade runs.</summary>
        public static int ValidDays(string grade) => grade == "D" ? VALID_DAYS_D : VALID_DAYS;

        /// <summary>Reputation granted with a certificate at this grade.</summary>
        public static double RepFor(string grade, bool unannounced) =>
            (grade == "AA" ? REP_AA : grade == "A" || grade == "B" ? REP_AB : 0) + (unannounced && grade != null ? REP_UNANNOUNCED : 0);

        /// <summary>The grade as the certificate shows it: "AA", or "AA+" from an unannounced audit.</summary>
        public static string GradeText(string grade, bool unannounced) => grade == null ? "Not certified" : unannounced ? grade + "+" : grade;
    }
}
