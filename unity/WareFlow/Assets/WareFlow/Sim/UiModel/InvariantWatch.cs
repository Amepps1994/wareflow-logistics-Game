using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;

namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// The bookkeeping checks in the game, for the developer tools' debug panel: <see cref="Invariants.CheckInvariants"/>
    /// on every open site once <see cref="INTERVAL"/> seconds of the caller's real-time clock have passed (Due, then Check:
    /// so while paused too, and never more often however fast the game runs), between ticks and only reading, so the game
    /// plays exactly as it does without them. Keeps the latest check's problems (the first <see cref="SHOWN"/>, each with
    /// its site's code when more than one site is open), how many checks found any, and the first problem since
    /// <see cref="Reset"/> with its site, day and clock, so one that comes and goes between two looks is not lost. A check
    /// that cannot read a state says so in <see cref="Error"/> and never throws. Held by the HUD (HudDebug); nothing of it
    /// is saved.
    /// </summary>
    public sealed class InvariantWatch
    {
        /// <summary>Real seconds from one check to the next.</summary>
        public const double INTERVAL = 3;
        /// <summary>Problems listed from the latest check; the rest are counted.</summary>
        public const int SHOWN = 5;

        readonly List<string> lines = new List<string>();
        double nextAt = double.NegativeInfinity;
        bool failedBefore;

        /// <summary>Checks run since Reset.</summary>
        public int Checks { get; private set; }
        /// <summary>Problems the latest check found, on every site together.</summary>
        public int Count { get; private set; }
        /// <summary>Checks since Reset that found any problem.</summary>
        public int Faulty { get; private set; }
        /// <summary>The latest check's problems, the first SHOWN of them ("WH-02: …" with several sites open).</summary>
        public IReadOnlyList<string> Lines => lines;
        /// <summary>The first problem since Reset with where and when ("WH-01 day 2 14:20: …"), or null.</summary>
        public string First { get; private set; }
        /// <summary>The latest check could not read a site ("WH-01: NullReferenceException: …"), or null.</summary>
        public string Error { get; private set; }

        /// <summary>A check is due at `now` (seconds of real time).</summary>
        public bool Due(double now) => now >= nextAt;

        /// <summary>The next check is due at `at`: double.NegativeInfinity for the next look (a debug tool just run), later to hold a result on show.</summary>
        public void CheckAt(double at) => nextAt = at;

        /// <summary>
        /// Check every state (the network's sites, in order) now; the next is due INTERVAL later. Returns a line for the log
        /// the first time since Reset that a check finds a problem or cannot read a state, else null.
        /// </summary>
        public string Check(IReadOnlyList<GameState> states, double now)
        {
            nextAt = now + INTERVAL;
            Checks++;
            Count = 0;
            Error = null;
            lines.Clear();
            string news = null;
            bool several = states.Count > 1;
            for (int i = 0; i < states.Count; i++)
            {
                var s = states[i];
                string code = Sites.SiteDef(s?.siteId).code;
                List<string> bad;
                try
                {
                    bad = Invariants.CheckInvariants(s);
                }
                catch (Exception e)
                {
                    // a state the checks cannot read is itself a finding, never a broken HUD
                    string why = $"{code}: {e.GetType().Name}: {e.Message}";
                    Error = Error == null ? why : $"{Error}; {why}";
                    if (!failedBefore)
                    {
                        failedBefore = true;
                        news ??= $"the check failed: {why}";
                    }
                    continue;
                }
                Count += bad.Count;
                foreach (var b in bad)
                {
                    if (First == null)
                    {
                        First = $"{code} day {Js.S(s.day)} {Format.ClockString(s.time)}: {b}";
                        news ??= First;
                    }
                    if (lines.Count < SHOWN) lines.Add(several ? $"{code}: {b}" : b);
                }
            }
            if (Count > 0) Faulty++;
            return news;
        }

        /// <summary>One line for the panel: "all in order", "3 problems", "in order now; 2 of 40 checks found problems", "the check failed".</summary>
        public string Summary =>
            Checks == 0 ? "not checked yet"
            : Error != null ? "the check failed"
            : Count > 0 ? $"{Js.S(Count)} problem{(Count == 1 ? "" : "s")}"
            : Faulty > 0 ? $"in order now; {Js.S(Faulty)} of {Js.S(Checks)} checks found problems"
            : "all in order";

        /// <summary>The lines under it: why a check failed, the problems listed, how many more, and the first seen ("" when none).</summary>
        public string Detail
        {
            get
            {
                var o = new List<string>();
                if (Error != null) o.Add($"the check failed: {Error}");
                o.AddRange(lines);
                if (Count > lines.Count) o.Add($"and {Js.S(Count - lines.Count)} more");
                if (First != null) o.Add($"first seen {First}");
                return string.Join("\n", o);
            }
        }

        /// <summary>Start afresh (another career or network on screen): nothing found yet, a check due at once.</summary>
        public void Reset()
        {
            lines.Clear();
            nextAt = double.NegativeInfinity;
            failedBefore = false;
            Checks = 0;
            Count = 0;
            Faulty = 0;
            First = null;
            Error = null;
        }
    }
}
