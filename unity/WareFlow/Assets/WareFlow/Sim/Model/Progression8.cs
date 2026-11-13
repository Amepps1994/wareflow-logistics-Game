using System.Collections.Generic;
using Newtonsoft.Json;
using WareFlow.Sim.Config;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // Round 8, levels and progression: the board's weekly targets (Config/Board), the goals chapter for the national stage
    // (Config/Goals NATION) and the hall of fame's stars past the top level (Config/Levels). Every field is missing until
    // what it keeps first happens (the board's first week is week 2, the chapter opens at network level 5, the first star
    // past level 10), so a save from before loads and plays as it did, and a career short of them saves as before.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class Progress
    {
        /// <summary>The board's week in hand and its record of weeks gone (Config/Board); missing until the first week is set.</summary>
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

    /// <summary>The board's record: the week in hand and the verdicts on the weeks before it.</summary>
    public sealed class BoardState
    {
        /// <summary>The week in hand (null between a week's end and the next being set).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public BoardWeek week;
        /// <summary>The last Board.HISTORY weeks judged, oldest first.</summary>
        public List<BoardResult> history = new List<BoardResult>();
        /// <summary>Weeks judged, good weeks (all three met), the good weeks in a row now and the longest run.</summary>
        public int weeks;
        public int good;
        public int run;
        public int best;
        /// <summary>Targets met over the career, and what they and the bonuses paid.</summary>
        public int met;
        public double paid;
        public double xpPaid;
    }

    /// <summary>One week of the board's: its days, its three targets, its rewards and the figures it started from.</summary>
    public sealed class BoardWeek
    {
        public int week;
        public int fromDay;
        public int toDay;
        /// <summary>Set part-way through the week (a save from before the board): its count targets were cut to the days left.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? late;
        public List<BoardTarget> targets = new List<BoardTarget>();
        /// <summary>The board's bonus for all three, in cash and XP.</summary>
        public double bonus;
        public double bonusXp;
        /// <summary>Where the week started: sim time, research projects finished, upgrade levels, expansions and sites, accidents, and reputation.</summary>
        public double at;
        public int researchAt;
        public int investAt;
        public int accidentsAt;
        public double repAt;
        /// <summary>The best reputation seen in the week, and daily targets met in it (Network.CheckDaily).</summary>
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

    /// <summary>The board's verdict on a week gone: which targets it set and how many were met.</summary>
    public sealed class BoardResult
    {
        public int week;
        public int met;
        public List<BoardKind> kinds = new List<BoardKind>();
        public List<bool> hits = new List<bool>();
        public double paid;
    }
}
