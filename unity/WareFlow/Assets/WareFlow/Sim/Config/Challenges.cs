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
    }

    /// <summary>
    /// Challenges (round 3, new game elements): short careers that start in a set situation, with three stars to earn
    /// against a clock, as the challenge modes of other management games do. Each is played in its own save, away from
    /// the career slots; the stars a computer has earned open the harder ones. A challenge career earns no goals, daily
    /// targets, achievements or league results (they belong to ordinary careers), and the research programme is open in
    /// it as everywhere. The thresholds were set from the headless players' results (`wareflow-sim challenge`, seeds
    /// 20481, 7 and 99, 2026-11-10): one star, as a rule, for the autopilot left to itself; two for the career check's
    /// player; three asks for more than that player's best run (see briefs/elements-3/README.md for the figures).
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
                id = "the-big-one", title = "The big one", site = "regional", cash = 40000, reputation = 82, level = 4, days = 3,
                blurb = "The Regional Distribution Center at full tilt.",
                briefing = "The company has taken over the Regional Distribution Center: six docks, a big fleet and major clients waiting. Show the trade what it can do, with as many shipments on time as three days allow.",
                measure = ChallengeMeasure.onTime, stars = new double[] { 90, 200, 260 }, unlock = 9,
            },
        };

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
            d.measure == ChallengeMeasure.reputation ? $"reputation {Js.S(t)}" : d.measure == ChallengeMeasure.onTime ? $"{Format.FmtInt(t)} shipments on time" : $"{Format.FmtMoney(t)} profit";

        /// <summary>The three stars' targets together: "reputation 60, 70 and 80", "220, 300 and 380 shipments on time", "$6,000, $14,000 and $24,000 profit".</summary>
        public static string StarsText(ChallengeDef d)
        {
            string F(double t) => d.measure == ChallengeMeasure.profit ? Format.FmtMoney(t) : d.measure == ChallengeMeasure.onTime ? Format.FmtInt(t) : Js.S(t);
            string list = $"{F(d.stars[0])}, {F(d.stars[1])} and {F(d.stars[2])}";
            return d.measure == ChallengeMeasure.reputation ? $"reputation {list}" : d.measure == ChallengeMeasure.onTime ? $"{list} shipments on time" : $"{list} profit";
        }

        /// <summary>The same text with a capital first letter, to open a sentence.</summary>
        public static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>A value of the challenge's measure in words: "reputation 72", "214 shipments on time", "$9,850 profit".</summary>
        public static string Value(ChallengeDef d, double v) =>
            d.measure == ChallengeMeasure.reputation ? $"reputation {Js.S(System.Math.Floor(v))}" : d.measure == ChallengeMeasure.onTime ? $"{Format.FmtInt(v)} shipments on time" : $"{Format.FmtMoney(v)} profit";
    }
}
