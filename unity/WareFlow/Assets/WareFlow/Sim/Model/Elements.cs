using System.Collections.Generic;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    // -----------------------------------------------------------------------------------------------------------------
    // The company's long-term game (round 3, "new game elements"): the research programme, the trade league with its
    // rival firms and awards, and challenge careers. Each lives in Progress (one record for the whole company, shared by
    // every site) and is missing until it first has something to keep, so a career that never meets them saves exactly
    // as before, and a save from before them loads and plays on unchanged.
    // -----------------------------------------------------------------------------------------------------------------

    public sealed partial class Progress
    {
        /// <summary>The research programme (Config/Research): missing until the first project is started.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ResearchState research;
        /// <summary>The trade league (Config/League): missing until the first month of the career has closed.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public LeagueState league;
        /// <summary>A challenge career (Config/Challenges): set when one starts; missing on every ordinary career.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ChallengeRun challenge;
    }

    /// <summary>The research programme: projects finished, and the one in hand (one at a time for the whole company).</summary>
    public sealed class ResearchState
    {
        /// <summary>Projects finished (Research ids), in the order they finished.</summary>
        public List<string> done = new List<string>();
        /// <summary>The project in hand, the sim time it started and the sim time it is ready; missing between projects.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string current;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? startedAt;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? readyAt;
        /// <summary>What the project in hand cost (shown while it runs).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public double? paid;
    }

    /// <summary>The trade league: every month the company and its rivals were scored in, and the trophies won.</summary>
    public sealed class LeagueState
    {
        /// <summary>The last career month (0-based, Oct = 0 for a new career) that has been closed and scored.</summary>
        public int closed = -1;
        /// <summary>The division the month now running is played in (set from the network level as each month closes).</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? division;
        /// <summary>The months scored, oldest first (the last LEAGUE.keepMonths).</summary>
        public List<LeagueMonth> months = new List<LeagueMonth>();
        /// <summary>Every trophy the company has won, oldest first.</summary>
        public List<Trophy> trophies = new List<Trophy>();
    }

    /// <summary>One closed league month: the division it was played in and every firm's figures, the company's among them.</summary>
    public sealed class LeagueMonth
    {
        /// <summary>Career month (0-based) and the division (Config/League DIVISIONS index).</summary>
        public int month;
        public int division;
        /// <summary>Every firm, best score first; the company's row has `you` set.</summary>
        public List<LeagueRow> rows = new List<LeagueRow>();
        /// <summary>The company's place (1-based), or 0 when it moved too few shipments to be ranked.</summary>
        public int place;
        /// <summary>What the place paid (0 for none).</summary>
        public double prize;
    }

    public sealed class LeagueRow
    {
        public string name;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? you;
        public int shipments;
        public int late;
        public double reputation;
        public int accidents;
        /// <summary>The month's league score, 0-100 (League.Score).</summary>
        public double score;
        /// <summary>The share of its shipments on time (0-1, to three places).</summary>
        public double onTime;
        /// <summary>Its volume against the division's month (0-1, to three places: League.Volume).</summary>
        public double volume;
    }

    /// <summary>A trophy: a league month won or a quarterly award.</summary>
    public sealed class Trophy
    {
        /// <summary>"league", or an award id (Config/League AWARDS).</summary>
        public string kind;
        /// <summary>The trophy's words, e.g. "Southfield & District League, October" or "On-time award, October to December".</summary>
        public string title;
        public int month;
        public int day;
        public double prize;
    }

    /// <summary>A challenge career: which challenge, when it started and ends, and the stars it has earned so far.</summary>
    public sealed class ChallengeRun
    {
        /// <summary>Config/Challenges id.</summary>
        public string id;
        /// <summary>Sim time and day it started, and the sim time it ends.</summary>
        public double startedAt;
        public int startDay;
        public double endsAt;
        /// <summary>Company cash when it started (the profit measures count from it).</summary>
        public double startCash;
        /// <summary>Best value of the challenge's measure so far, and the stars it has earned (0-3, never taken back).</summary>
        public double best;
        public int stars;
        /// <summary>The challenge is over (its time is up, or every star is earned): the result stands and play goes on freely.</summary>
        public bool over;
    }
}
