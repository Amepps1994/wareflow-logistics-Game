using System.Collections.Generic;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The one store of decision notes the game keeps (Sim/UiModel/DecisionNotes, GameRunner.Decisions): the Upgrades
    /// tab notes a purchase there with the session on screen, and the next day's report reads it back through
    /// DayReports.AfterAction with the same session, so a note never carries into another career or a loaded game.
    /// </summary>
    public class DecisionNotesTests
    {
        static DayRecord Rec(int day, double dockMinutes, int shipments, int late) => new DayRecord
        {
            day = day,
            revenue = 1000,
            costs = 500,
            penalties = 0,
            shipments = shipments,
            late = late,
            delays = new Dictionary<DelayCause, double> { [DelayCause.dock] = dockMinutes * SIM_SECONDS_PER_GAME_MINUTE },
            xp = 0,
        };

        static DecisionNote Note(int session, int day) => new DecisionNote
        {
            session = session,
            siteId = "southfield",
            upgrade = UpgradeId.extraDock,
            name = "Additional loading dock",
            day = day,
            expects = new List<GoalViews.LimitChange> { new GoalViews.LimitChange { id = CapacityId.docks, a = 92, b = 74 } },
        };

        [Fact(DisplayName = "an upgrade noted in the decision store reaches the next day's report in its own session only")]
        public void AnUpgradeNotedInTheDecisionStoreReachesTheNextDaysReportInItsOwnSessionOnly()
        {
            var h = Create();
            Quiet(h.s);
            h.s.economy.days.AddRange(new[] { Rec(4, 130, 30, 5), Rec(5, 90, 31, 3), Rec(6, 40, 33, 1) });
            var states = new List<GameState> { h.s };
            var store = new DecisionNotes();
            // bought on day 5 in the second game put on screen
            store.Note(Note(2, 5));
            var lines = DayReports.AfterAction(states, store.All, 2, 6);
            Assert.Single(lines);
            Assert.StartsWith("Additional loading dock (day 5) was expected to ease doors (92% → about 74% at the rush).", lines[0]);
            // a new career or a loaded game is another session: the note is not news there
            Assert.Empty(DayReports.AfterAction(states, store.All, 3, 6));
        }

        [Fact(DisplayName = "the decision store keeps the last twelve notes, oldest first")]
        public void TheDecisionStoreKeepsTheLastTwelveNotesOldestFirst()
        {
            var store = new DecisionNotes();
            for (int day = 1; day <= DecisionNotes.KEEP + 1; day++) store.Note(Note(1, day));
            Assert.Equal(DecisionNotes.KEEP, store.All.Count);
            Assert.Equal(2, store.All[0].day);
            Assert.Equal(DecisionNotes.KEEP + 1, store.All[store.All.Count - 1].day);
        }
    }
}
