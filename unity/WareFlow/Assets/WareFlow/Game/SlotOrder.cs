using System;
using System.Collections.Generic;
using System.Globalization;

namespace WareFlow.Game
{
    /// <summary>
    /// Which saved career is the latest, for the title screen's Continue: by the moment each was saved (the save's
    /// savedAt, an ISO time as the original's toISOString writes it), compared as times and not as text, so a career
    /// saved on New Year's Day comes after one saved the night before. No Unity in here, so the tests run it.
    /// </summary>
    public static class SlotOrder
    {
        /// <summary>When a save was written, from its savedAt (a time without a zone is taken as UTC); null when it is missing or not a time.</summary>
        public static DateTimeOffset? SavedAt(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return null;
            return DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : (DateTimeOffset?)null;
        }

        /// <summary>
        /// Of the items `counts` takes, the one saved last, the items given in slot order: on a tie the first keeps it (the
        /// lower slot), and one whose time cannot be read comes after any with a time. Null when none counts.
        /// </summary>
        public static T Latest<T>(IEnumerable<T> items, Func<T, bool> counts, Func<T, string> savedAt) where T : class
        {
            T best = null;
            DateTimeOffset? bestAt = null;
            foreach (var item in items)
            {
                if (!counts(item)) continue;
                var at = SavedAt(savedAt(item));
                if (best == null || (at != null && (bestAt == null || at.Value > bestAt.Value)))
                {
                    best = item;
                    bestAt = at;
                }
            }
            return best;
        }
    }
}
