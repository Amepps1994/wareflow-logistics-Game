using System;
using System.Collections.Generic;

namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// What a penalty in the ledger was for, read from the label Helpers.Penalize books it under: "Detention TRK-2501"
    /// (EconomySystem: a truck kept on site past its free time), "Late unloading SH-12" and "Late delivery SH-14" or
    /// "Damage claim SH-15" (ShipmentSystem). Anything else is other.
    /// </summary>
    public enum PenaltyKind { detention, lateUnloading, lateDelivery, damageClaim, other }

    /// <summary>One kind of penalty and what a day's came to (dollars, positive).</summary>
    public sealed class PenaltyPart
    {
        public PenaltyKind kind;
        public double amount;
    }

    /// <summary>
    /// The day report's line under its numbers that says what the day's penalties were for ("Penalties: detention $6,280
    /// · late unloading $1,000"): a day can read "Late 0, On time 100%" beside thousands in penalties, which are then
    /// detention bills and late unloading. The day records keep only the total, and the ledger only its last 80 lines,
    /// so the HUD keeps its own tally of each day's penalties as they are booked (<see cref="PenaltyTally"/>); this holds
    /// the words and the sums, with no Unity in them, so the tests run them.
    /// </summary>
    public static class PenaltyBreakdown
    {
        /// <summary>The ledger labels' openings, as Helpers.Penalize is called with them.</summary>
        static readonly (string prefix, PenaltyKind kind)[] PREFIXES =
        {
            ("Detention ", PenaltyKind.detention),
            ("Late unloading ", PenaltyKind.lateUnloading),
            ("Late delivery ", PenaltyKind.lateDelivery),
            ("Damage claim ", PenaltyKind.damageClaim),
        };

        /// <summary>The number of kinds, for a tally's array of sums.</summary>
        public const int KINDS = 5;

        /// <summary>What a penalty's ledger label says it was for (other for a label it does not know).</summary>
        public static PenaltyKind KindOf(string label)
        {
            if (string.IsNullOrEmpty(label)) return PenaltyKind.other;
            foreach (var (prefix, kind) in PREFIXES)
                if (label.StartsWith(prefix, StringComparison.Ordinal)) return kind;
            return PenaltyKind.other;
        }

        /// <summary>A kind in the line's words.</summary>
        public static string Name(PenaltyKind k) => k switch
        {
            PenaltyKind.detention => "detention",
            PenaltyKind.lateUnloading => "late unloading",
            PenaltyKind.lateDelivery => "late delivery",
            PenaltyKind.damageClaim => "damage claims",
            _ => "other",
        };

        /// <summary>
        /// The line for a day whose penalties came to <paramref name="total"/> (the day records' sum), with what the
        /// tally saw of them by kind, largest first; what it did not see (booked before the game was loaded, when only
        /// the ledger's last lines could be read) is said apart. Null when there were no penalties, when there is no
        /// tally for the day, or when the tally does not add up to the day's figure (never a line that disagrees with it).
        /// </summary>
        public static string Line(IList<PenaltyPart> parts, double total)
        {
            if (parts == null || !(total >= 0.5)) return null;
            var bits = new List<string>();
            double sum = 0;
            foreach (var p in parts)
            {
                if (!(p.amount >= 0.5)) continue;
                bits.Add($"{Name(p.kind)} {Format.FmtMoney(p.amount)}");
                sum += p.amount;
            }
            double rest = total - sum;
            if (rest < -0.5) return null;
            if (rest >= 0.5) bits.Add($"{Format.FmtMoney(rest)} {(bits.Count == 0 ? "from earlier in the day" : "earlier in the day")}, not itemised");
            return $"Penalties: {string.Join(" · ", bits)}";
        }
    }

    /// <summary>
    /// Each site's penalties by day and kind, kept as the ledger lines arrive (the HUD looks every frame). The ledger is
    /// appended to and trimmed from the front to 80 lines, so what is new since the last look is whatever comes after
    /// the last line seen, found by reference from the end (by time, should it have been trimmed away). Which day a new
    /// penalty counts in is read from the totals, not the clock: walking the new lines from the newest, each goes to the
    /// newest day whose total still has room for it (today's running total, then each closed day's record), down to the
    /// day of the last look. That is exact however the midnight tick falls (it books into the day it closes, at a time
    /// already past midnight), since every penalty is a whole number of dollars and books its line and its total
    /// together. A site seen for the first time (a career loaded, a site opened, a state replaced) is seeded from the
    /// newest ledger lines that make up today's total, which may not reach back to midnight: the line then says what it
    /// could not itemise. A look that finds nothing new allocates nothing, nor does a penalty on a day already counted.
    /// </summary>
    public sealed class PenaltyTally
    {
        sealed class SiteTally
        {
            public GameState state;
            public List<LedgerEntry> ledger;
            /// <summary>The newest line at the last look, and its time then (a running-cost line can be merged into later).</summary>
            public LedgerEntry last;
            public double lastT = double.NegativeInfinity;
            /// <summary>The site's day at the last look.</summary>
            public int day;
            /// <summary>Per day, the sums by kind (indexed by PenaltyKind).</summary>
            public readonly Dictionary<int, double[]> days = new Dictionary<int, double[]>();
        }

        readonly Dictionary<string, SiteTally> sites = new Dictionary<string, SiteTally>();
        readonly List<int> forget = new List<int>();

        /// <summary>Forget every site (another career on screen).</summary>
        public void Clear() => sites.Clear();

        /// <summary>Count what is new in a site's ledger since the last look; a site not seen before (or a new state for it) is seeded.</summary>
        public void Watch(GameState s)
        {
            var e = s?.economy;
            var ledger = e?.ledger;
            if (ledger == null || s.siteId == null) return;
            if (!sites.TryGetValue(s.siteId, out var w) || !ReferenceEquals(w.state, s))
            {
                Seed(s);
                return;
            }
            int n = ledger.Count;
            var newest = n > 0 ? ledger[n - 1] : null;
            bool sameList = ReferenceEquals(ledger, w.ledger);
            if (sameList && ReferenceEquals(newest, w.last) && s.day == w.day) return;
            // where the new lines start: after the last one seen; by time when it is gone (trimmed, or a new list)
            int from = 0;
            bool byTime = false;
            if (w.last != null)
            {
                int i = -1;
                if (sameList)
                {
                    i = n - 1;
                    while (i >= 0 && !ReferenceEquals(ledger[i], w.last)) i--;
                }
                if (i >= 0) from = i + 1;
                else byTime = true;
            }
            // newest first, each to the newest day with room for it
            int day = s.day;
            double room = e.penaltiesToday - Counted(w, day);
            for (int j = n - 1; j >= from; j--)
            {
                var x = ledger[j];
                if (x == null || x.kind != LedgerKind.penalty || (byTime && !(x.t > w.lastT))) continue;
                double amount = -x.amount;
                while (day > w.day && amount > room + 0.5)
                {
                    day--;
                    room = Recorded(e, day) - Counted(w, day);
                }
                Add(w, day, x.label, amount);
                room -= amount;
            }
            w.ledger = ledger;
            w.last = newest;
            if (newest != null) w.lastT = newest.t;
            w.day = s.day;
        }

        /// <summary>A site's tally started from the newest ledger lines that make up today's penalties (the days before are on record already).</summary>
        void Seed(GameState s)
        {
            var e = s.economy;
            var w = new SiteTally { state = s, ledger = e.ledger, day = s.day };
            sites[s.siteId] = w;
            int n = w.ledger.Count;
            double room = e.penaltiesToday;
            for (int j = n - 1; j >= 0 && room >= 0.5; j--)
            {
                var x = w.ledger[j];
                if (x == null || x.kind != LedgerKind.penalty) continue;
                double amount = -x.amount;
                // (more than is left of today's total: a line from the day before)
                if (amount > room + 0.5) break;
                Add(w, s.day, x.label, amount);
                room -= amount;
            }
            w.last = n > 0 ? w.ledger[n - 1] : null;
            if (w.last != null) w.lastT = w.last.t;
        }

        /// <summary>A closed day's penalties as recorded at midnight (0 when the record is gone: 14 are kept).</summary>
        static double Recorded(Economy e, int day)
        {
            var list = e.days;
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i] != null && list[i].day == day) return list[i].penalties;
            return 0;
        }

        static double Counted(SiteTally w, int day)
        {
            if (!w.days.TryGetValue(day, out var sums)) return 0;
            double t = 0;
            foreach (var v in sums) t += v;
            return t;
        }

        static void Add(SiteTally w, int day, string label, double amount)
        {
            if (!w.days.TryGetValue(day, out var sums))
            {
                sums = new double[PenaltyBreakdown.KINDS];
                w.days[day] = sums;
            }
            sums[(int)PenaltyBreakdown.KindOf(label)] += amount;
        }

        /// <summary>
        /// A day's penalties by kind over the given sites (the company's, as the day report sums them), largest first and
        /// in the kinds' order on a tie; kinds with nothing are left out. A site the tally has not seen adds nothing.
        /// </summary>
        public List<PenaltyPart> Day(int day, IEnumerable<GameState> states)
        {
            var total = new double[PenaltyBreakdown.KINDS];
            foreach (var s in states)
            {
                if (s?.siteId == null || !sites.TryGetValue(s.siteId, out var w) || !ReferenceEquals(w.state, s)) continue;
                if (!w.days.TryGetValue(day, out var sums)) continue;
                for (int k = 0; k < total.Length; k++) total[k] += sums[k];
            }
            var o = new List<PenaltyPart>();
            for (int k = 0; k < total.Length; k++)
            {
                if (!(total[k] > 0)) continue;
                // insertion keeps it in order: largest first, the earlier kind first on a tie
                int at = o.Count;
                while (at > 0 && o[at - 1].amount < total[k]) at--;
                o.Insert(at, new PenaltyPart { kind = (PenaltyKind)k, amount = total[k] });
            }
            return o;
        }

        /// <summary>Drop every site's sums for <paramref name="day"/> and the days before it (once the day report has its numbers).</summary>
        public void ForgetThrough(int day)
        {
            foreach (var w in sites.Values)
            {
                forget.Clear();
                foreach (var d in w.days.Keys)
                    if (d <= day) forget.Add(d);
                foreach (var d in forget) w.days.Remove(d);
            }
        }
    }
}
