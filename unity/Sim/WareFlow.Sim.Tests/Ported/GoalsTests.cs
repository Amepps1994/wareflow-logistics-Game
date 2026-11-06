using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Goals;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/goals.test.ts: the career goals, their rewards, the goals card and how goals survive a save.</summary>
    public class GoalsTests
    {
        /// <summary>A new career: the small unit.</summary>
        static Network Fresh() => new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true }) });

        static Dictionary<string, GoalRow> ById(List<GoalRow> rows)
        {
            var o = new Dictionary<string, GoalRow>();
            foreach (var r in rows) o[r.id] = r;
            return o;
        }

        /// <summary>A day's record: $10,000 in, $6,000 out, 30 shipments, none late, unless told otherwise.</summary>
        static DayRecord Rec(int day, double revenue = 10000, double costs = 6000, int shipments = 30, int late = 0) =>
            new DayRecord { day = day, revenue = revenue, costs = costs, penalties = 0, shipments = shipments, late = late, delays = new Dictionary<DelayCause, double>() };

        const string SIGN_FIRST = "Counts once you sign a client (Contracts tab).";
        const string PAYS_ON_SIGN = "Pays out once you sign a client (Contracts tab).";

        /// <summary>A client the player signed at `signedAt` (on the books as ended, with `shipments` done for it).</summary>
        static Contract SignedClient(GameState s, double signedAt, int shipments = 0)
        {
            // { ...Object.values(s.contracts.active)[0], id, starter: false, status: 'ended', signedAt, shipments, record: [] }
            var c = Json.Parse<Contract>(Json.Stringify(s.contracts.active.Values[0]));
            c.id = $"CT-{900 + s.contracts.past.Count}";
            c.starter = false;
            c.status = ContractStatus.ended;
            c.signedAt = signedAt;
            c.shipments = shipments;
            c.record = new List<bool>();
            s.contracts.past.Insert(0, c);
            return c;
        }

        static GoalsView View(Network n) => GoalViews.View(n.States, n.progress);

        static GoalFacts Facts(params GameState[] states) => GoalFactsOf(states, states[0].progress);

        static Dictionary<UpgradeId, int> WithForklift(Dictionary<UpgradeId, int> u) => new Dictionary<UpgradeId, int>(u) { [UpgradeId.buyForklift] = 1 };

        [Fact(DisplayName = "a new career starts with no goals done and the first ones to aim for")]
        public void ANewCareerStartsWithNoGoalsDoneAndTheFirstOnesToAimFor()
        {
            var n = Fresh();
            Assert.Equal(new List<string>(), n.progress.goals);
            var v = View(n);
            Assert.Equal(0, v.done);
            Assert.Equal(GOALS.Count, v.total);
            Assert.Equal(new List<string> { "sign", "upgrade", "by-demand" }, v.next.Map(g => g.id));
            Assert.Equal("Find your feet", v.chapter);
            Assert.True(new HashSet<string>(GOALS.Map(g => g.id)).Count == GOALS.Count, "goal ids are unique");
            var rows = ById(v.rows);
            Assert.True(rows["sign"].state == GoalState.available, "a yes-or-no goal is available until done");
            Assert.True(rows["ship-10"].state == GoalState.locked, "the shipments that count are a new client’s");
            Assert.Equal(SIGN_FIRST, rows["ship-10"].reason);
            Assert.True(rows["clients-5"].state == GoalState.active, "the two starter clients already count");
            Assert.Equal(GoalState.locked, rows["second-site"].state);
            Assert.True(v.rows.All(r => (r.state == GoalState.locked) == (r.reason != null)), "only a locked goal carries a reason");
        }

        [Fact(DisplayName = "a goal pays its reward once, into the company cash, with a notice")]
        public void AGoalPaysItsRewardOnceIntoTheCompanyCashWithANotice()
        {
            var n = Fresh();
            var s = n.Active.state;
            n.CheckGoals();
            double before = s.economy.cash;
            s.slotting.strategy = SlottingStrategy.demand;
            n.CheckGoals();
            Assert.Contains("by-demand", n.progress.goals);
            Assert.Equal(before + GOAL_BY_ID["by-demand"].reward, s.economy.cash);
            Assert.Equal("Goal complete: Store by demand", s.notifications[0].title);
            Assert.Equal(NotificationLink.goals, s.notifications[0].link);
            Assert.True(n.Active.effects.Any(e => e is ToastEffect t && t.title == "Goal complete: Store by demand"));
            Assert.Equal("Goal: Store by demand", s.economy.ledger.Last().label);
            n.CheckGoals();
            n.CheckGoals();
            Assert.True(s.economy.cash == before + 500, "paid only once, however often the goals are checked");
            Assert.True(n.progress.goals.Count(id => id == "by-demand") == 1, "recorded once");
            Assert.True(s.economy.ledger.Count(e => e.label == "Goal: Store by demand") == 1, "one ledger line");
            // the reward survives the next tick's settle-and-spread to every site
            n.Tick();
            Assert.True(Math.Abs(s.economy.cash - (before + 500)) < 200, $"cash after a tick {Js.S(s.economy.cash)}");
        }

        [Fact(DisplayName = "goals met together pay each reward, and only the last notice names what comes next")]
        public void GoalsMetTogetherPayEachRewardAndOnlyTheLastNoticeNamesWhatComesNext()
        {
            var n = Fresh();
            var s = n.Active.state;
            n.CheckGoals();
            double before = s.economy.cash;
            int Sounds() => n.Active.effects.Count(e => e is SoundEffect x && x.id == SoundId.success);
            int soundsBefore = Sounds();
            s.slotting.strategy = SlottingStrategy.demand;
            s.upgrades = WithForklift(s.upgrades);
            n.CheckGoals();
            Assert.True(n.progress.goals.Contains("upgrade") && n.progress.goals.Contains("by-demand"));
            Assert.Equal(before + 1000 + 500, s.economy.cash);
            var last = s.notifications[0];
            var first = s.notifications[1];
            Assert.Equal("Goal complete: Buy an upgrade", first.title);
            Assert.True(!first.body.Contains("Next"), first.body);
            Assert.Equal("Goal complete: Store by demand", last.title);
            Assert.Matches(new Regex(@"Next: Sign a new client\."), last.body);
            Assert.True(Sounds() - soundsBefore == 1, "one chime for the pair");
        }

        [Fact(DisplayName = "the network checks goals as it runs")]
        public void TheNetworkChecksGoalsAsItRuns()
        {
            var n = Fresh();
            n.Active.state.slotting.strategy = SlottingStrategy.demand;
            for (int i = 0; i < 40; i++) n.Tick();
            Assert.Contains("by-demand", n.progress.goals);
        }

        [Fact(DisplayName = "goals wait for the guided first shift to end")]
        public void GoalsWaitForTheGuidedFirstShiftToEnd()
        {
            var n = new Network(new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = true, seed = 5, unit = true }) });
            var s = n.Active.state;
            double cash = s.economy.cash;
            s.slotting.strategy = SlottingStrategy.demand;
            n.CheckGoals();
            Assert.Empty(n.progress.goals);
            Assert.Equal(cash, s.economy.cash);
            s.tutorial.active = false;
            n.CheckGoals();
            Assert.Contains("by-demand", n.progress.goals);
            Assert.Equal(cash + 500, s.economy.cash);
        }

        [Fact(DisplayName = "a career from before goals keeps what it has done without a burst of rewards")]
        public void ACareerFromBeforeGoalsKeepsWhatItHasDoneWithoutABurstOfRewards()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 7 });
            st.progress = new Progress { level = 2, xp = Levels.LEVELS[1].xp + 10, shipmentsCompleted = 40, devToolsUsed = false };
            st.slotting.strategy = SlottingStrategy.demand;
            SignedClient(st, 0, 12);
            double cash = st.economy.cash;
            var n = new Network(new List<GameState> { st });
            foreach (var id in new[] { "sign", "ship-10", "by-demand", "level-2" }) Assert.True(n.progress.goals.Contains(id), id);
            Assert.DoesNotContain("upgrade", n.progress.goals);
            n.CheckGoals();
            Assert.True(n.Active.state.economy.cash == cash, "nothing paid for goals met before");
            // and the goals list does not claim that money was earned
            var v = View(n);
            Assert.Equal(0, v.earned);
            Assert.Equal(n.progress.goals.Count, v.carried);
            Assert.True(v.rows.Filter(r => r.done).All(r => r.carried), "each carried row says it paid nothing");
            Assert.True(v.rows.Filter(r => r.carried).All(r => r.state == GoalState.done && r.reason == null), "a carried goal is done, with no reason to show");
            n.Active.state.slotting.strategy = SlottingStrategy.nearest;
            n.progress.shipmentsCompleted = 40;
            n.Active.state.upgrades = WithForklift(n.Active.state.upgrades);
            n.CheckGoals();
            Assert.Contains("upgrade", n.progress.goals);
            Assert.True(View(n).earned == GOAL_BY_ID["upgrade"].reward, "a goal met after loading counts as earned");
            Assert.DoesNotContain("upgrade", n.progress.goalsCarried);
            Assert.True(View(n).rows.Find(r => r.id == "upgrade").carried == false, "a goal paid after loading shows its reward");
        }

        [Fact(DisplayName = "a reward reaches every site at once, so a site switch before the next tick keeps it")]
        public void ARewardReachesEverySiteAtOnceSoASiteSwitchBeforeTheNextTickKeepsIt()
        {
            var n = Fresh();
            n.Active.state.economy.cash = 200000;
            n.Spread(n.Active.state);
            n.progress.level = 2;
            Assert.True(n.OpenSite("riverside").ok);
            n.SwitchTo("southfield");
            n.CheckGoals();
            double cash = n.Active.state.economy.cash;
            n.Active.state.slotting.strategy = SlottingStrategy.demand;
            n.CheckGoals();
            foreach (var st in n.States) Assert.True(st.economy.cash == cash + 500, st.siteId);
            // switching and acting at the other site copies its cash everywhere: the reward must already be in it
            n.SwitchTo("riverside");
            n.Spread(n.Active.state);
            Assert.Equal(cash + 500, n.Active.state.economy.cash);
        }

        [Fact(DisplayName = "goals done are kept in the save")]
        public void GoalsDoneAreKeptInTheSave()
        {
            var n = Fresh();
            n.progress.goals.Add("ship-10");
            n.progress.goals.Add("upgrade");
            var res = Group5Helpers.SaveAndLoad(n.Active.state);
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var back = new Network(states);
            Assert.Equal(new List<string> { "ship-10", "upgrade" }, back.progress.goals);
        }

        [Fact(DisplayName = "a day’s profit adds up every site’s day; the on-time day is one site’s; both count from the first client signed")]
        public void ADaysProfitAddsUpEverySitesDayTheOnTimeDayIsOneSitesBothCountFromTheFirstClientSigned()
        {
            var a = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 1 });
            var b = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 2 });
            b.siteId = "riverside";
            a.economy.days = new List<DayRecord> { Rec(1, revenue: 30000), Rec(2, late: 1), Rec(3) };
            // day 3 at the new site went badly: the company's day 3 is 50 of 60 on time
            b.economy.days = new List<DayRecord> { Rec(1, revenue: 16000), Rec(2, shipments: 5, late: 3), Rec(3, late: 10) };
            var f = Facts(a, b);
            // day 1: (30000 − 6000) + (16000 − 6000)
            Assert.Equal(34000, f.bestDayNet);
            Assert.True(GoalStatus(GOAL_BY_ID["big-day"], f).done);
            Assert.True(f.bestSignedDayNet == null, "no client signed: no day counts for a day in profit");
            Assert.True(f.bestOnTimeDay == null, "nor for the on-time day");
            foreach (var id in new[] { "profit-day", "on-time-day" }) Assert.True(!GoalStatus(GOAL_BY_ID[id], f).done, id);
            // a client signed on day 3: days 1 and 2 no longer count, and Southfield's own day 3 is all on time
            SignedClient(a, 2 * DAY_SIM_SECONDS);
            f = Facts(a, b);
            Assert.Equal(4000 + 4000, f.bestSignedDayNet);
            Assert.True(f.bestOnTimeDay == 1, "one site’s day, not the company’s 50 of 60");
            foreach (var id in new[] { "profit-day", "on-time-day" }) Assert.True(GoalStatus(GOAL_BY_ID[id], f).done, id);
            a.economy.days = new List<DayRecord> { Rec(3, shipments: ON_TIME_DAY_MIN - 1) };
            Assert.True(Facts(a).bestOnTimeDay == null, "too few shipments to count");
        }

        [Fact(DisplayName = "a client signed late in the day does not make that day count for the day goals")]
        public void AClientSignedLateInTheDayDoesNotMakeThatDayCountForTheDayGoals()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 4 });
            // the opening clients' day 1 was good, day 2 (after the signing) was not
            st.economy.days = new List<DayRecord> { Rec(1, shipments: 40), Rec(2, revenue: 5000, shipments: 40, late: 10) };
            // Sim time of a clock time on day 1.
            double At(double hour) => (hour - SHIFT_START_HOUR) * 60 * SIM_SECONDS_PER_GAME_MINUTE;
            var c = SignedClient(st, At(23.75));
            var f = Facts(st);
            Assert.True(f.bestSignedDayNet == -1000, "signed at 23:45: day 1 does not count, day 2 does");
            Assert.Equal(0.75, f.bestOnTimeDay);
            foreach (var id in new[] { "profit-day", "on-time-day" }) Assert.True(!GoalStatus(GOAL_BY_ID[id], f).done, id);
            c.signedAt = At(24 - SIGNED_DAY_HOURS + 0.05);
            Assert.True(Facts(st).bestSignedDayNet == -1000, "signed at 16:03: still too late");
            // signed with eight hours of the day to run, the day counts
            c.signedAt = At(24 - SIGNED_DAY_HOURS - 0.05);
            f = Facts(st);
            Assert.Equal(4000, f.bestSignedDayNet);
            Assert.Equal(1, f.bestOnTimeDay);
            foreach (var id in new[] { "profit-day", "on-time-day" })
            {
                Assert.True(GoalStatus(GOAL_BY_ID[id], f).done, id);
                Assert.True(Regex.IsMatch(GOAL_BY_ID[id].detail, @"on the day you sign your first client \(by 16:00\) or any day after\.$"), id);
            }
        }

        [Fact(DisplayName = "goals the opening clients would meet on their own wait for a client of your own")]
        public void GoalsTheOpeningClientsWouldMeetOnTheirOwnWaitForAClientOfYourOwn()
        {
            var n = Fresh();
            var s = n.Active.state;
            // a passive first day: shipments, level 2, a good name, a profitable day, all on time
            n.progress.shipmentsCompleted = 40;
            n.progress.level = 2;
            n.progress.xp = Levels.LEVELS[1].xp + 10;
            s.reputation = 99;
            s.economy.days = new List<DayRecord> { Rec(1, shipments: 40) };
            s.time = DAY_SIM_SECONDS;
            n.CheckGoals();
            var passive = new[] { "ship-10", "profit-day", "level-2", "rep-90", "on-time-day" };
            foreach (var id in passive) Assert.True(!n.progress.goals.Contains(id), $"{id} needs a decision");
            var v = View(n);
            var rows = ById(v.rows);
            // nothing counts towards these before a client of your own: locked
            foreach (var id in new[] { "ship-10", "profit-day", "on-time-day" })
            {
                Assert.True(rows[id].state == GoalState.locked, id);
                Assert.True(rows[id].reason == SIGN_FIRST, id);
                Assert.True(rows[id].note == null, id);
                Assert.True(!rows[id].detail.Contains("Counts once"), $"{id}: the reason is not repeated in the detail");
            }
            // XP and reputation count from the start, as for level 4: active with their progress, only the reward waits
            foreach (var id in new[] { "level-2", "rep-90" })
            {
                Assert.True(rows[id].state == GoalState.active, id);
                Assert.True(rows[id].reason == null, id);
                Assert.True(rows[id].note == PAYS_ON_SIGN, id);
                Assert.True(!rows[id].detail.Contains("Pays out"), $"{id}: the note is not repeated in the detail");
            }
            Assert.True(rows["rep-90"].progress == "90 / 90", "the progress still shows");
            Assert.Equal(GoalState.active, rows["level-4"].state);
            Assert.Null(rows["level-4"].note);
            Assert.True(!v.next.Any(r => r.id == "level-2" || r.id == "rep-90"), "the card still leads with what can be done now");
            // the player signs a client on day 2: what is already true counts now, the days from today on
            Assert.True(new GameCommands(n.Active).Debug.ContractOffer().ok);
            Assert.True(new GameCommands(n.Active).AcceptOffer(s.contracts.offers.Last().id).ok);
            n.CheckGoals();
            foreach (var id in new[] { "sign", "level-2", "rep-90" }) Assert.True(n.progress.goals.Contains(id), id);
            foreach (var id in new[] { "ship-10", "profit-day", "on-time-day" }) Assert.True(!n.progress.goals.Contains(id), id);
            v = View(n);
            rows = ById(v.rows);
            Assert.True(v.rows.All(r => r.note == null), "nothing waits once a client is signed");
            Assert.True(rows["ship-10"].state == GoalState.available, "a new client’s shipments come next");
            Assert.Equal("0 / 10", rows["ship-10"].progress);
            Assert.Null(rows["profit-day"].reason);
            var c = s.contracts.active.Find(k => !k.starter);
            c.shipments = 10;
            s.economy.days.Add(Rec(2, shipments: 40));
            n.CheckGoals();
            foreach (var id in passive) Assert.True(n.progress.goals.Contains(id), id);
        }

        [Fact(DisplayName = "progress reads in the goal’s own units")]
        public void ProgressReadsInTheGoalsOwnUnits()
        {
            var st = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 3 });
            st.economy.days = new List<DayRecord> { Rec(1, revenue: 18400, late: 3), Rec(2, shipments: 40, late: 3) };
            SignedClient(st, 0, 4);
            var rows = ById(GoalViews.View(new List<GameState> { st }, st.progress).rows);
            Assert.Equal("4 / 10", rows["ship-10"].progress);
            Assert.Equal(0.4, rows["ship-10"].share);
            Assert.Equal("$12.4k / $30.0k", rows["big-day"].progress);
            Assert.Equal("92% / 95%", rows["on-time-day"].progress);
            Assert.True(rows["sign"].progress == "", "a yes-or-no goal has no count");
            Assert.True(TICK > 0);
        }

        [Fact(DisplayName = "a locked goal carries its reason, in the words the site menu and the Upgrades tab use")]
        public void ALockedGoalCarriesItsReasonInTheWordsTheSiteMenuAndTheUpgradesTabUse()
        {
            var n = Fresh();
            var s = n.Active.state;
            Dictionary<string, GoalRow> Rows() => ById(View(n).rows);
            var rows = Rows();
            Assert.Equal(GoalState.locked, rows["second-site"].state);
            Assert.Equal("Opens at network level 2.", rows["second-site"].reason);
            Assert.True(rows["second-site"].reason == n.OpenBlocker("riverside"), "the site menu says the same");
            Assert.True(rows["all-sites"].reason == "Opens at network level 2.", "the next site to open is the one that counts");
            Assert.True(rows["level-4"].reason == null, "a progress goal has no prerequisite");
            Assert.True(rows["upgrade"].state == GoalState.available, "an upgrade is affordable with the starting cash");
            // the level is met, the cash is not
            n.progress.level = 2;
            s.economy.cash = 17600;
            rows = Rows();
            Assert.Equal(GoalState.locked, rows["second-site"].state);
            Assert.Equal("Riverside Hub costs $30,000; $12,400 more needed.", rows["second-site"].reason);
            Assert.Equal(n.OpenBlocker("riverside"), rows["second-site"].reason);
            // too poor for any upgrade: the cheapest one is named by price
            s.economy.cash = 1000;
            rows = Rows();
            Assert.Equal(GoalState.locked, rows["upgrade"].state);
            // safety training (config/upgrades.ts) is the cheapest upgrade a site can buy
            double cheapest = GoalFactsOf(n.States, n.progress).cheapestUpgrade.Value;
            Assert.Equal(3000, cheapest);
            Assert.Equal($"The cheapest upgrade costs ${Js.Locale(cheapest)}; ${Js.Locale(cheapest - 1000)} more needed.", rows["upgrade"].reason);
            // affordable: nothing stands in the way, and one site of two counts as progress
            s.economy.cash = 40000;
            rows = Rows();
            Assert.Equal(GoalState.active, rows["second-site"].state);
            Assert.Null(rows["second-site"].reason);
            Assert.Equal(GoalState.available, rows["upgrade"].state);
            Assert.True(n.OpenSite("riverside").ok);
            rows = Rows();
            Assert.True(rows["second-site"].state == GoalState.active, "met, but not yet paid: checkGoals has not run");
            Assert.Equal("Opens at network level 3.", rows["all-sites"].reason);
            Assert.Equal("Eastport Cold Chain", GoalFactsOf(n.States, n.progress).nextSite?.name);
        }

        [Fact(DisplayName = "the card puts goals that can be worked on first and a locked one never leads while another remains")]
        public void TheCardPutsGoalsThatCanBeWorkedOnFirstAndALockedOneNeverLeadsWhileAnotherRemains()
        {
            var n = Fresh();
            var ids = GOALS.Map(g => g.id);
            List<string> Without(params string[] left) => ids.Filter(id => Array.IndexOf(left, id) < 0);
            // only a locked pair and one open goal left: the open one leads
            n.progress.goals = Without("second-site", "all-sites", "ship-2000");
            var v = View(n);
            Assert.Equal(new List<string> { "ship-2000", "second-site", "all-sites" }, v.next.Map(r => r.id));
            Assert.Equal(GoalState.available, v.next[0].state);
            Assert.True(v.chapter == "Run the network", "the chapter follows the first row on the card");
            // an earlier chapter's locked goal does not push later open goals off the top
            n.progress.goals = Without("second-site", "level-4", "big-day", "experts-10");
            v = View(n);
            Assert.Equal(new List<string> { "level-4", "big-day", "experts-10" }, v.next.Map(r => r.id));
            Assert.Equal(GoalState.locked, v.rows.Find(r => r.id == "second-site").state);
            // within a chapter, the goals already moving come first, in their own order
            n.progress.goals = Without("clients-5", "expert", "second-site");
            n.progress.level = 2;
            n.Active.state.economy.cash = 40000;
            v = View(n);
            Assert.Equal(new List<string> { "clients-5", "second-site", "expert" }, v.next.Map(r => r.id));
            Assert.Equal(new List<GoalState> { GoalState.active, GoalState.active, GoalState.available }, v.next.Map(r => r.state));
            n.progress.level = 1;
            // every open goal locked: they still show, and the card does not pretend otherwise
            n.progress.goals = Without("second-site", "all-sites");
            v = View(n);
            Assert.Equal(new List<string> { "second-site", "all-sites" }, v.next.Map(r => r.id));
            Assert.True(v.next.All(r => r.state == GoalState.locked));
            // the rule holds whatever is done, at every level and purse
            for (int level = 1; level <= 4; level++)
            {
                foreach (var cash in new double[] { 0, 5000, 100000 })
                {
                    n.progress.level = level;
                    n.Active.state.economy.cash = cash;
                    for (int k = 0; k < ids.Count; k++)
                    {
                        var goals = new List<string>();
                        for (int i = 0; i < ids.Count; i++) if ((i * 7 + k) % 3 != 0) goals.Add(ids[i]);
                        n.progress.goals = goals;
                        var w = View(n);
                        var open = w.rows.Filter(r => !r.done);
                        if (open.Any(r => r.state != GoalState.locked)) Assert.True(w.next.At(0)?.state != GoalState.locked, $"level {level}, ${Js.S(cash)}, k {k}");
                        Assert.Equal(Math.Min(3, open.Count), w.next.Count);
                    }
                }
            }
        }

        [Fact(DisplayName = "goal states are worked out from the save, not kept in it")]
        public void GoalStatesAreWorkedOutFromTheSaveNotKeptInIt()
        {
            var n = Fresh();
            n.progress.shipmentsCompleted = 3;
            var file = Group5Helpers.SaveJson(n.Active.state);
            string saved = Stringify(file["state"]["progress"]);
            Assert.True(!saved.Contains("\"state\"") && !saved.Contains("\"reason\""), saved);
            var res = SaveSystem.RestoreSave(file);
            var states = new List<GameState> { res.state };
            states.AddRange(res.others);
            var back = new Network(states);
            var rows = ById(GoalViews.View(back.States, back.progress).rows);
            Assert.Equal(GoalState.active, rows["ship-2000"].state);
            Assert.Equal("3 / 2,000", rows["ship-2000"].progress);
            Assert.Equal(GoalState.locked, rows["ship-10"].state);
            Assert.Equal(SIGN_FIRST, rows["ship-10"].reason);
            Assert.Equal(GoalState.locked, rows["second-site"].state);
            Assert.Equal("Opens at network level 2.", rows["second-site"].reason);
            // a save from before goals: the carried goals are done, the rest get their states too
            var old = Group5Helpers.SaveJson(n.Active.state);
            ((JObject)old["state"]["progress"]).Remove("goals");
            old["state"]["slotting"]["strategy"] = "demand";
            var older = SaveSystem.RestoreSave(old);
            var ostates = new List<GameState> { older.state };
            ostates.AddRange(older.others);
            var m = new Network(ostates);
            var v = GoalViews.View(m.States, m.progress);
            var r = ById(v.rows);
            Assert.Equal(GoalState.done, r["by-demand"].state);
            Assert.True(r["by-demand"].carried, "met before: counts as done without a reward");
            Assert.Equal(GoalState.active, r["ship-2000"].state);
            Assert.True(v.rows.All(x => x.state == GoalState.done || x.state == GoalState.active || x.state == GoalState.available || x.state == GoalState.locked));
        }

        [Fact(DisplayName = "a goal that names a tab names the one its control is on")]
        public void AGoalThatNamesATabNamesTheOneItsControlIsOn()
        {
            // the storage strategy moved to the Stock tab with the tabs along the top; "Store by demand" sends the player there
            Assert.Matches(new Regex("^Stock tab → Storage"), GOAL_BY_ID["by-demand"].detail);
        }

        static string Stringify(JToken t) => Harness.Stringify(t);
    }
}
