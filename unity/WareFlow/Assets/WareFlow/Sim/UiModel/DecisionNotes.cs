using System.Collections.Generic;

namespace WareFlow.Sim.UiModel
{
    /// <summary>
    /// The decision notes the Upgrades tab makes (the original uiStore's `decisions` and `noteDecision`): each upgrade
    /// bought, with what the capacity forecast expected it to ease, for the next day report's look at it
    /// (DayReports.AfterAction). The last twelve, kept for the session and never saved.
    /// </summary>
    public sealed class DecisionNotes
    {
        /// <summary>Notes kept (`[...u.decisions, n].slice(-12)`).</summary>
        public const int KEEP = 12;

        readonly List<DecisionNote> notes = new List<DecisionNote>();

        /// <summary>The notes, oldest first.</summary>
        public IList<DecisionNote> All => notes;

        public void Note(DecisionNote n)
        {
            notes.Add(n);
            if (notes.Count > KEEP) notes.RemoveRange(0, notes.Count - KEEP);
        }
    }
}
