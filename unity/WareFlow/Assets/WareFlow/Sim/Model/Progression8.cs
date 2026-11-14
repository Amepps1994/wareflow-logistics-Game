using System.Collections.Generic;
using Newtonsoft.Json;
using WareFlow.Sim.Config;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 8, levels and progression: the board's monthly targets (Config/Board), the goals chapter for the national
    // stage (Config/Goals NATION) and the hall of fame's stars past the top level (Config/Levels). Every field is missing
    // until what it keeps first happens (the board's first month is the career's second, the chapter opens at network
    // level 5, the first star comes past level 10), so a save from before loads and plays as it did, and a career short
    // of them saves as before.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class Progress
    {
        /// <summary>The board's month in hand and its record of months gone (Config/Board); missing until the first month is set.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public BoardState board;
        /// <summary>
        /// The goals chapter for the national stage has opened (network level 5, Config/Goals NATION); missing before. A save
        /// from before it that is past level 5 opens it on load with the goals it has met already counted, unpaid.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? nation;
        /// <summary>Hall of fame stars already announced and paid (Levels.HallStars); missing until the first.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? hallStars;
    }

    public sealed partial class Contract
    {
        /// <summary>The size class of the offer it was signed from, kept for national (5) and flagship (6) clients only (the goals ask for them); missing on any other.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? tier;
    }

    /// <summary>The board's record: the month in hand and the verdicts on the months before it.</summary>
    public sealed class BoardState
    {
        /// <summary>The month in hand (null between a month's end and the next being set).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public BoardMonth current;
        /// <summary>The last Board.HISTORY months judged, oldest first.</summary>
        public List<BoardResult> history = new List<BoardResult>();
        /// <summary>Months judged, good months (all three met), the good months in a row now and the longest run.</summary>
        public int months;
        public int good;
        public int run;
        public int best;
        /// <summary>Targets met over the career, and what they and the bonuses paid in cash and XP.</summary>
        public int met;
        public double paid;
        public double xpPaid;
    }

    /// <summary>One month of the board's: its days, its three targets, its rewards and the figures it started from.</summary>
    public sealed class BoardMonth
    {
        /// <summary>The calendar month (League.MonthOf: 0 is the career's first), and its first and last day.</summary>
        public int month;
        public int fromDay;
        public int toDay;
        /// <summary>Set part-way through the month (a save from before the board): its count targets were cut to the days left.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? late;
        public List<BoardTarget> targets = new List<BoardTarget>();
        /// <summary>The board's bonus for all three, in cash and XP.</summary>
        public double bonus;
        public double bonusXp;
        /// <summary>Where the month started: sim time, research projects finished, upgrade levels with expansions and sites, accidents, and reputation.</summary>
        public double at;
        public int researchAt;
        public int investAt;
        public int accidentsAt;
        public double repAt;
        /// <summary>The best reputation seen in the month, and the daily targets met in it (Network.CheckDaily).</summary>
        public double repBest;
        public int dailies;
    }

    public sealed class BoardTarget
    {
        public BoardKind kind;
        public double target;
        /// <summary>The fewest shipments the on-time and clean targets count over; missing on the rest.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? min;
        /// <summary>What it pays when met.</summary>
        public double cash;
        public double xp;
        public bool met;
        /// <summary>Sim time it was met (missing until then).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? metAt;
    }

    /// <summary>The board's verdict on a month gone: the targets it set, which were met, and what it paid.</summary>
    public sealed class BoardResult
    {
        public int month;
        public int met;
        public List<BoardKind> kinds = new List<BoardKind>();
        public List<bool> hits = new List<bool>();
        /// <summary>What each target asked for, and where it stood when the month was judged (the verdict's figures).</summary>
        public List<double> targets = new List<double>();
        public List<double> values = new List<double>();
        public double paid;
    }
}
