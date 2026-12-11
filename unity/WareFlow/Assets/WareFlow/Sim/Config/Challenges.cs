using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    /// <summary>What a challenge is scored on.</summary>
    public enum ChallengeMeasure
    {
        /// <summary>The company's reputation (the best it reaches).</summary>
        reputation,
        /// <summary>Shipments completed on time since the challenge began, every site together.</summary>
        onTime,
        /// <summary>Operating profit since the challenge began, every site together: revenue less running costs, wages, fees and penalties (ChallengeSystem.Measure).</summary>
        profit,
        /// <summary>The best grade an audit of the challenge's scheme earns in it (round 5): D 1, C 2, B 3, A 4, AA 5; 0 before, or for a fail.</summary>
        grade,
    }

    public sealed class ChallengeDef
    {
        public string id;
        public string title;
        /// <summary>One line for the list.</summary>
        public string blurb;
        /// <summary>The situation and what to aim for, a few sentences (the challenge's card and its first notice).</summary>
        public string briefing;
        /// <summary>The site it is played at (Config/Sites id), from 08:00 on `day`.</summary>
        public string site;
        public int day = 1;
        /// <summary>The company's cash, reputation and network level when it begins.</summary>
        public double cash;
        public double reputation;
        public int level;
        /// <summary>How hard it plays (null: Standard).</summary>
        public Difficulty? difficulty;
        /// <summary>Upgrades the site already has.</summary>
        public UpgradeId[] upgrades = new UpgradeId[0];
        /// <summary>Game days it runs (from 08:00 on `day` to 08:00 that many days later).</summary>
        public int days;
        public ChallengeMeasure measure;
        /// <summary>The figure each star asks for, the first star's first.</summary>
        public double[] stars;
        /// <summary>Stars earned across every challenge that it takes to open this one.</summary>
        public int unlock;
        /// <summary>
        /// Round 5: certificates the site already holds (Config/Accreditation ids), an audit of this scheme booked for the
        /// morning after the start, and a specialist client already signed (Systems/ChallengeFeatures.Prepare).
        /// </summary>
        public string[] certs = new string[0];
        public string audit;
        public string sign;
        /// <summary>
        /// Round 7 (Systems/ChallengeFeatures7): every running client's share of express orders from the start (null: as
        /// offered), and the share of the free stock left in storage at the start (null: all of it).
        /// </summary>
        public double? express;
        public double? stock;
        /// <summary>
        /// Round 8 (Systems/ChallengeFeatures8): spot work switched on from the start, and the share of the general rack
        /// positions full of the running clients' stock at the start (null: as the site opens).
        /// </summary>
        public bool spot;
        public double? fill;    }

    /// <summary>
    /// Challenges (round 3, new game elements): short careers that start in a set situation, with three stars to earn
    /// against a clock, as the challenge modes of other management games do. Each is played in its own save, away from
    /// the career slots; the stars a computer has earned open the harder ones. A challenge career earns no goals, daily
    /// targets, achievements or league results (they belong to ordinary careers), and the research programme is open in
    /// it as everywhere. The thresholds were set from the headless players' results (`wareflow-sim challenge`, seeds
    /// 20481, 7 and 99, 2026-11-10): one star, as a rule, for the autopilot left to itself; two for the career check's
    /// player; three asks for more than that player's best run (see briefs/elements-3/README.md for the figures). The
    /// three of round 5 were set the same way (seeds 20481, 7, 99 and 1; briefs/features-5/README.md); Audit day is
    /// scored on the grade its audit earns, on the first day of peak season. Round 7's four the same way: the two for
    /// the national stage (seeds 20481, 7, 99 and 1; briefs/progression-7/README.md), and the two for round 7's
    /// gameplay choices, with a third player that also makes them (`--player=grow7`): three stars there ask for more
    /// than the career check's player alone reached, which that player reaches with them (briefs/gameplay-7/README.md). Round 8's
    /// two the same way, the third player making round 8's choices (`--player=grow8`; briefs/gameplay-8/README.md).
    /// </summary>
    public static class Challenges
    {
        public static readonly List<ChallengeDef> ALL = new List<ChallengeDef>
        {
            new ChallengeDef
            {
                id = "turnaround", title = "The turnaround", site = "southfield", cash = 6000, reputation = 45, level = 1, days = 3,
                blurb = "Win back a depot's good name in three days.",
                briefing = "Southfield's last manager left in a hurry: clients are angry, the bank is nervous and the company's reputation is down to 45. Win it back with work done on time, and stay out of the red.",
                measure = ChallengeMeasure.reputation, stars = new double[] { 85, 91, 95 }, unlock = 0,
            },
            new ChallengeDef
            {
                id = "make-it-pay", title = "Make it pay", site = "southfield", cash = 12000, reputation = 72, level = 1, days = 3,
                blurb = "Turn the small hub into a money-maker.",
                briefing = "The owners want to see a profit from Southfield's small parcel hub before they put more money in. Sign clients the docks can serve and keep the costs down: the stars go on the operating profit (revenue less wages, running costs and penalties) at its best in three days.",
                measure = ChallengeMeasure.profit, stars = new double[] { 2000, 4500, 7500 }, unlock = 0,
            },
            new ChallengeDef
            {
                id = "peak-rush", title = "Peak rush", site = "riverside", day = 12, cash = 30000, reputation = 76, level = 2, days = 4,
                blurb = "Riverside on the eve of peak season.",
                briefing = "It is the day before peak season at Riverside Hub: the carriers are booking extra trucks and every pallet pays more. Get as many shipments out on time as you can in the first days of the rush.",
                measure = ChallengeMeasure.onTime, stars = new double[] { 150, 280, 390 }, unlock = 2,
            },
            // round 5: the accreditations (Config/Accreditation)
            new ChallengeDef
            {
                id = "audit-day", title = "Audit day", site = "riverside", day = 12, cash = 30000, reputation = 76, level = 2, days = 2,
                certs = new[] { "iso9001" }, audit = "brcgs",
                blurb = "A food safety audit in the middle of peak season.",
                briefing = "Riverside Hub wants food clients, and the BRCGS auditor arrives tomorrow at 08:00 for eight hours, with peak season starting today and the carriers booking extra trucks. Today is yours to get ready: keep people clear of the forklifts, keep the racks from overflowing and keep the work on time while the auditor watches. Stars for passing at grade D, B and AA.",
                measure = ChallengeMeasure.grade, stars = new double[] { 1, 3, 5 }, unlock = 3,
            },
            new ChallengeDef
            {
                id = "cold-start", title = "Cold start", site = "eastport", cash = 25000, reputation = 75, level = 3, days = 4,
                blurb = "A cold-chain distribution centre, from its first morning.",
                briefing = "Eastport Cold Chain opens today with its cold room and two clients. Grow it into a business: sign the right clients, keep the frozen loads moving and make a profit in four days.",
                measure = ChallengeMeasure.profit, stars = new double[] { 20000, 50000, 80000 }, unlock = 4,
            },
            new ChallengeDef
            {
                id = "shoestring", title = "On a shoestring", site = "southfield", cash = 2500, reputation = 62, level = 1, days = 4, difficulty = Difficulty.demanding,
                blurb = "Demanding clients, an empty account.",
                briefing = "Southfield on demanding terms, with $2,500 in the bank and no help coming. Every penalty bites and the credit line is close: keep the trucks moving and build up the cash.",
                measure = ChallengeMeasure.profit, stars = new double[] { 2000, 6000, 11000 }, unlock = 6,
            },
            new ChallengeDef
            {
                id = "pharma", title = "The pharma contract", site = "eastport", cash = 25000, reputation = 78, level = 3, days = 4,
                certs = new[] { "iso9001", "gdp" }, sign = "Meridian Pharma",
                blurb = "Frozen vaccines that must never sit out of the freezer.",
                briefing = "Eastport has just earned its GDP certificate, and Meridian Pharma has signed: frozen vaccines at 30% over the usual rates, as long as no pallet sits out of the freezer past its limit. Build the business around them and make a profit in four days.",
                measure = ChallengeMeasure.profit, stars = new double[] { 25000, 50000, 85000 }, unlock = 7,
            },
            new ChallengeDef
            {
                id = "the-big-one", title = "The big one", site = "regional", cash = 40000, reputation = 82, level = 4, days = 3,
                blurb = "The Regional Distribution Center at full tilt.",
                briefing = "The company has taken over the Regional Distribution Center: six docks, a big fleet and major clients waiting. Show the trade what it can do, with as many shipments on time as three days allow.",
                measure = ChallengeMeasure.onTime, stars = new double[] { 90, 200, 260 }, unlock = 9,
            },
            new ChallengeDef
            {
                id = "dangerous-goods", title = "Dangerous goods", site = "regional", cash = 40000, reputation = 82, level = 4, days = 3,
                upgrades = new[] { UpgradeId.safetyTraining }, certs = new[] { "adr" }, sign = "Voltcell Energy",
                blurb = "Lithium batteries under ADR, and no accidents.",
                briefing = "The Regional Distribution Center holds its ADR approval and Voltcell Energy has moved its lithium batteries in. Move as much as you can on time in three days, safely: an accident with dangerous goods on site costs far more than a late load.",
                measure = ChallengeMeasure.onTime, stars = new double[] { 90, 200, 275 }, unlock = 12,
            },
            // round 7, in unlock order: the gameplay feature enhancements (Config/Gameplay7; unlocks 13 and 15) and the
            // national stage (Config/Levels: the contracts above major, at the Regional Distribution Center; 14 and 17)
            new ChallengeDef
            {
                id = "express-lane", title = "The express lane", site = "riverside", day = 3, cash = 25000, reputation = 76, level = 2, days = 3, express = 0.45,
                blurb = "Nearly half the orders are express.",
                briefing = "Riverside Hub's clients have moved their same-day work here: nearly half of every client's orders are express, with tighter windows and better pay. Keep a door for them, ring a customer for more time when a load will miss its time, and get as many shipments out on time as three days allow.",
                measure = ChallengeMeasure.onTime, stars = new double[] { 120, 300, 380 }, unlock = 13,
            },
            new ChallengeDef
            {
                id = "national-account", title = "National account", site = "regional", cash = 50000, reputation = 84, level = 5, days = 3,
                blurb = "The first national contracts, and the money in them.",
                briefing = "The company has reached the national stage: the Regional Distribution Center is yours, and national clients are calling with contracts bigger and better paid than major ones, on tighter windows. Sign the ones the docks can carry and make the most of them: the stars go on the operating profit in three days.",
                measure = ChallengeMeasure.profit, stars = new double[] { 20000, 60000, 100000 }, unlock = 14,
            },
            new ChallengeDef
            {
                id = "empty-shelves", title = "Empty shelves", site = "eastport", day = 2, cash = 25000, reputation = 70, level = 3, days = 3, stock = 0.3,
                blurb = "A stock count gone wrong: two thirds of the stock is not there.",
                briefing = "Eastport's stock take has found two thirds of the stock missing, and the clients' orders keep coming. Set reorder levels before the shelves run dry, have short orders followed by back orders, and win back the company's good name: the stars go on its reputation at its best in three days.",
                measure = ChallengeMeasure.reputation, stars = new double[] { 80, 92, 97 }, unlock = 15,
            },
            new ChallengeDef
            {
                // played at FLAGSHIP_LEVEL: level 8 until audit 2.10 (ECON-L9)
                id = "flagship", title = "The flagship", site = "regional", cash = 80000, reputation = 88, level = 9, days = 3,
                upgrades = new[] { UpgradeId.buyForklift, UpgradeId.buyForklift },
                blurb = "Flagship clients, nine in ten on time or they walk.",
                briefing = "An industry champion at last: flagship clients send artics by the dozen and expect nine loads in ten on time. Two more forklifts have come for it. Move as many shipments on time as three days allow without losing a flagship client.",
                measure = ChallengeMeasure.onTime, stars = new double[] { 90, 170, 210 }, unlock = 17,
            },
            // round 8, the gameplay feature enhancements (Config/Gameplay8; 19 and 21)
            new ChallengeDef
            {
                id = "spot-market", title = "Spot market", site = "southfield", day = 2, cash = 8000, reputation = 70, level = 1, days = 3, spot = true,
                blurb = "Two clients and spare room: sell it as spot work.",
                briefing = "Southfield has two clients and doors and racks to spare, and the phones are ringing with one-off work: urgent orders, loads in and out the same day, stock to keep for a day or two. Spot work is on. Take the jobs the site can do well, mind the night work that pays more, and make the most of it: the stars go on the operating profit in three days.",
                measure = ChallengeMeasure.profit, stars = new double[] { 2000, 5000, 10000 }, unlock = 19,
            },
            new ChallengeDef
            {
                id = "full-house", title = "Full house", site = "riverside", day = 3, cash = 25000, reputation = 76, level = 2, days = 3, fill = 0.95,
                blurb = "The racks are full and the deliveries keep coming.",
                briefing = "Riverside Hub's clients have stocked up for a promotion: the racks are all but full, and the deliveries keep coming. Make room before the yard backs up: send the slow movers to the overflow store and call them back when the orders want them. The stars go on the shipments out on time in three days.",
                measure = ChallengeMeasure.onTime, stars = new double[] { 120, 300, 350 }, unlock = 21,
            },        };

        static readonly Dictionary<string, ChallengeDef> BY_ID = Index();

        static Dictionary<string, ChallengeDef> Index()
        {
            var o = new Dictionary<string, ChallengeDef>();
            foreach (var c in ALL) o[c.id] = c;
            return o;
        }

        public static ChallengeDef ById(string id) => id != null && BY_ID.TryGetValue(id, out var d) ? d : null;

        /// <summary>The stars a value earns (0-3).</summary>
        public static int StarsFor(ChallengeDef d, double value)
        {
            int n = 0;
            foreach (var t in d.stars)
                if (value >= t - 1e-9) n++;
            return n;
        }

        /// <summary>What the challenge asks for, as a target: "reputation 80", "300 shipments on time", "$24,000 profit".</summary>
        public static string Target(ChallengeDef d, double t) =>
            d.measure == ChallengeMeasure.grade ? $"grade {GradeName(t)}" :
            d.measure == ChallengeMeasure.reputation ? $"reputation {Js.S(t)}" : d.measure == ChallengeMeasure.onTime ? $"{Format.FmtInt(t)} shipments on time" : $"{Format.FmtMoney(t)} profit";

        /// <summary>The grade measure's figure as its grade: 5 "AA", 4 "A", 3 "B", 2 "C", 1 "D" (round 5).</summary>
        public static string GradeName(double v)
        {
            int n = (int)System.Math.Round(v);
            return n >= 5 ? "AA" : n == 4 ? "A" : n == 3 ? "B" : n == 2 ? "C" : n == 1 ? "D" : "none";
        }

        /// <summary>A grade ("AA" … "D") as the grade measure's figure; 0 for none or a fail.</summary>
        public static double GradeValue(string grade) => grade == "AA" ? 5 : grade == "A" ? 4 : grade == "B" ? 3 : grade == "C" ? 2 : grade == "D" ? 1 : 0;

        /// <summary>The three stars' targets together: "reputation 60, 70 and 80", "220, 300 and 380 shipments on time", "$6,000, $14,000 and $24,000 profit".</summary>
        public static string StarsText(ChallengeDef d)
        {
            string F(double t) => d.measure == ChallengeMeasure.grade ? GradeName(t) : d.measure == ChallengeMeasure.profit ? Format.FmtMoney(t) : d.measure == ChallengeMeasure.onTime ? Format.FmtInt(t) : Js.S(t);
            string list = $"{F(d.stars[0])}, {F(d.stars[1])} and {F(d.stars[2])}";
            if (d.measure == ChallengeMeasure.grade) return $"grade {list}";
            return d.measure == ChallengeMeasure.reputation ? $"reputation {list}" : d.measure == ChallengeMeasure.onTime ? $"{list} shipments on time" : $"{list} profit";
        }

        /// <summary>The same text with a capital first letter, to open a sentence.</summary>
        public static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>A value of the challenge's measure in words: "reputation 72", "214 shipments on time", "$9,850 profit".</summary>
        public static string Value(ChallengeDef d, double v) =>
            d.measure == ChallengeMeasure.grade ? (v < 1 ? "no grade yet" : $"grade {GradeName(v)}") :
            d.measure == ChallengeMeasure.reputation ? $"reputation {Js.S(System.Math.Floor(v))}" : d.measure == ChallengeMeasure.onTime ? $"{Format.FmtInt(v)} shipments on time" : $"{Format.FmtMoney(v)} profit";
    }
}
