using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    /// <summary>
    /// What one of the board's monthly targets asks for (Config/Board). Kept by name in saves: new kinds go at the end.
    /// </summary>
    public enum BoardKind
    {
        /// <summary>Complete this many shipments in the month, every site together.</summary>
        shipments,
        /// <summary>Make this net result in the month (revenue less costs and penalties), every site together.</summary>
        profit,
        /// <summary>Earn this much XP from shipments in the month.</summary>
        xp,
        /// <summary>Keep this share of the month's shipments on time, with at least `min` of them (judged at the month's end).</summary>
        onTime,
        /// <summary>Raise the company's reputation to this figure at some point in the month.</summary>
        reputation,
        /// <summary>Keep penalties, claims and detention to this share of the month's revenue, with at least `min` shipments (judged at the month's end).</summary>
        clean,
        /// <summary>No accident at any site all month (judged at the month's end).</summary>
        safety,
        /// <summary>Sign this many new clients in the month.</summary>
        sign,
        /// <summary>Meet the daily target on this many days of the month.</summary>
        dailies,
        /// <summary>Finish a research project in the month.</summary>
        research,
        /// <summary>Buy this many upgrades in the month (growing a building or opening a site counts as one).</summary>
        invest,
    }

    /// <summary>
    /// The board's monthly targets (round 8, levels and progression): between the daily target (a day) and the peak
    /// season (a year), a month's worth of aims set by the company's owners, on the site calendar the trade league keeps
    /// (League.MONTH_DAYS, seven game days). From the career's second month (day 8) the board meets as each month begins
    /// and sets three targets, one of each sort: the volume of the work (shipments, profit or XP, in turn), its service (on
    /// time, reputation, clean books or safety) and the company's growth (new clients, daily targets, research or
    /// investment). Each is sized from the month before, so it asks a little more than the company did; each pays cash and
    /// XP the moment it is met (the ones about keeping something up all month, at the month's end), and all three in one
    /// month bring the board's bonus on top. The board's verdict on each month is kept, and good months in a row make a run.
    /// Nothing is drawn from the game's random stream: the sorts rotate with the month and the career's seed. A challenge
    /// career has no board, and nothing is set before day 8, so the first month of every career plays exactly as before.
    /// </summary>
    public static class Board
    {
        /// <summary>The calendar month (League.MonthOf, 0 the first) the board first sets targets for: the second, days 8 to 14.</summary>
        public const int FIRST_MONTH = 1;

        /// <summary>
        /// Each target asks this much more than the month before did. Set from `wareflow-sim career` (six careers, 23 game
        /// days, 2026-11-14): at a tenth more the players met 11 of 36 targets and never all three; a company near its
        /// capacity grows a few per cent a month, and two of the misses were within 2%.
        /// </summary>
        public const double GROW = 1.05;
        /// <summary>Count targets are never below these (a whole month's worth).</summary>
        public const double MIN_SHIPMENTS = 40;
        public const double MIN_XP = 1500;
        /// <summary>A profit target after a month that made no profit: back in profit by this much.</summary>
        public const double PROFIT_FLOOR = 2500;
        /// <summary>The on-time share asked: the last month's and this much more, between ON_TIME_MIN and ON_TIME_MAX.</summary>
        public const double ON_TIME_STEP = 0.02;
        public const double ON_TIME_MIN = 0.8;
        public const double ON_TIME_MAX = 0.97;
        /// <summary>The on-time and clean targets count only with at least this share of the last month's shipments.</summary>
        public const double MIN_SHARE = 0.6;
        /// <summary>
        /// The clean target: penalties, claims and detention cut to CLEAN_CUT of last month's share of revenue (to the
        /// nearest half per cent), between CLEAN_MIN and CLEAN_MAX; CLEAN_SHARE after a month without revenue. A busy
        /// player's penalties ran at 4% to 18% of revenue in the careers, so a fixed 3% was never met.
        /// </summary>
        public const double CLEAN_SHARE = 0.03;
        public const double CLEAN_CUT = 0.8;
        public const double CLEAN_MIN = 0.02;
        public const double CLEAN_MAX = 0.15;
        /// <summary>
        /// The safety target: at most this share of last month's accidents (rounded down), so none after a month with one
        /// or none. A busy site had 8 to 45 accidents a month in the careers, and a month without one was never met.
        /// </summary>
        public const double SAFETY_CUT = 0.75;
        /// <summary>The reputation target: this many points above the month's opening figure, and never above REPUTATION_CAP.</summary>
        public const double REPUTATION_STEP = 3;
        public const double REPUTATION_CAP = 99;
        /// <summary>The daily targets asked for in a whole month.</summary>
        public const int DAILIES = 5;
        /// <summary>New clients asked for: one, two from network level TWO_CLIENTS_LEVEL.</summary>
        public const int TWO_CLIENTS_LEVEL = 4;
        /// <summary>Upgrades asked for by the investment target.</summary>
        public const int INVEST = 2;

        /// <summary>Each target pays this share of the last month's revenue (rounded to $250, at least REWARD_MIN) and this share of its XP (at least XP_REWARD_MIN).</summary>
        public const double REWARD_SHARE = 0.015;
        public const double REWARD_MIN = 1000;
        public const double XP_REWARD_SHARE = 0.03;
        public const double XP_REWARD_MIN = 150;

        /// <summary>Months of verdicts kept.</summary>
        public const int HISTORY = 12;
        /// <summary>Good months in a row (all three met) for the "board's favourite" achievement.</summary>
        public const int FAVOURITE_RUN = 4;

        /// <summary>The sim time a game day begins (midnight).</summary>
        public static double DayStart(int day) => (day - 1) * Balance.DAY_SIM_SECONDS - Balance.SHIFT_START_HOUR * 3600 / Balance.GAME_SECONDS_PER_SIM_SECOND;

        /// <summary>The three sorts of target, each month one of each: the work's volume, its service and the company's growth.</summary>
        public static readonly BoardKind[] VOLUME = { BoardKind.shipments, BoardKind.profit, BoardKind.xp };
        public static readonly BoardKind[] SERVICE = { BoardKind.onTime, BoardKind.reputation, BoardKind.clean, BoardKind.safety };
        public static readonly BoardKind[] GROWTH = { BoardKind.sign, BoardKind.dailies, BoardKind.research, BoardKind.invest };

        /// <summary>Targets met in a month (0 to 3) as the board's verdict.</summary>
        public static readonly string[] VERDICTS = { "Disappointed", "Concerned", "Pleased", "Delighted" };

        public static string Verdict(int met) => VERDICTS[Math.Max(0, Math.Min(VERDICTS.Length - 1, met))];

        /// <summary>Kinds judged only once the month is over (they ask for something kept up all month).</summary>
        public static bool AtMonthEnd(BoardKind k) => k == BoardKind.onTime || k == BoardKind.clean || k == BoardKind.safety;

        /// <summary>A target's short name, for the card and the record ("Shipments", "On time").</summary>
        public static readonly Dictionary<BoardKind, string> KIND_NAME = new Dictionary<BoardKind, string>
        {
            [BoardKind.shipments] = "Shipments", [BoardKind.profit] = "Profit", [BoardKind.xp] = "Experience",
            [BoardKind.onTime] = "On time", [BoardKind.reputation] = "Reputation", [BoardKind.clean] = "Clean books", [BoardKind.safety] = "Safety",
            [BoardKind.sign] = "New business", [BoardKind.dailies] = "Daily targets", [BoardKind.research] = "Research", [BoardKind.invest] = "Investment",
        };

        static string Pct(double x) => $"{Js.S(JsMath.Round(x * 100))}%";
        static string PctHalf(double x) => $"{Js.S(JsMath.Round(x * 1000) / 10)}%";

        /// <summary>What the target asks for, as its title: "Complete 240 shipments", "Keep 94% of shipments on time".</summary>
        public static string Title(BoardTarget t)
        {
            switch (t.kind)
            {
                case BoardKind.shipments: return $"Complete {Format.FmtInt(t.target)} shipments";
                case BoardKind.profit: return $"Make {Format.FmtMoney(t.target)} net";
                case BoardKind.xp: return $"Earn {Format.FmtInt(t.target)} XP";
                case BoardKind.onTime: return $"Keep {Pct(t.target)} of shipments on time";
                case BoardKind.reputation: return $"Raise reputation to {Js.S(t.target)}";
                case BoardKind.clean: return $"Keep penalties under {PctHalf(t.target)} of revenue";
                case BoardKind.safety: return t.target <= 0 ? "A month without an accident" : $"No more than {Js.S(t.target)} accident{(t.target == 1 ? "" : "s")}";
                case BoardKind.sign: return t.target == 1 ? "Sign a new client" : $"Sign {Js.S(t.target)} new clients";
                case BoardKind.dailies: return $"Meet {Js.S(t.target)} daily targets";
                case BoardKind.research: return "Finish a research project";
                case BoardKind.invest: return t.target == 1 ? "Buy an upgrade" : $"Buy {Js.S(t.target)} upgrades";
            }
            return t.kind.ToString();
        }

        /// <summary>How to get there, in a sentence.</summary>
        public static string Detail(BoardTarget t)
        {
            string min = t.min != null ? $", over at least {Format.FmtInt(t.min.Value)} shipments" : "";
            switch (t.kind)
            {
                case BoardKind.shipments: return "Every delivery and order completed this month counts, at every site.";
                case BoardKind.profit: return "Revenue less wages, running costs and penalties this month, every site together.";
                case BoardKind.xp: return "XP from this month's shipments: on time earns four times what late does.";
                case BoardKind.onTime: return $"Judged when the month is over{min}.";
                case BoardKind.reputation: return "On-time work and happy clients raise it; it counts the moment it gets there.";
                case BoardKind.clean: return $"Penalties, claims and detention, judged when the month is over{min}.";
                case BoardKind.safety: return "Accidents at every site, judged when the month is over: pedestrian barriers, safety training and the Safety first perk help.";
                case BoardKind.sign: return "Any client signed this month at any site, from the Contracts tab.";
                case BoardKind.dailies: return "Each day's target met this month counts towards it.";
                case BoardKind.research: return "Finish a project this month, whenever it was started (Company tab).";
                case BoardKind.invest: return "Upgrades bought this month, at any site; growing a building or opening a site counts as one.";
            }
            return "";
        }
    }
}
