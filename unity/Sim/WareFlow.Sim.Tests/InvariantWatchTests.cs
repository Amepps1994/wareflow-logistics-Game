using System.Collections.Generic;
using System.Globalization;
using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The bookkeeping checks in the game (Sim/UiModel/InvariantWatch over Sim/Simulation/Invariants, the one copy the tests,
    /// the headless tools and the debug panel share): when they run, what the panel says of a sound game and of broken
    /// copies, the first problem kept once it has gone, a check that cannot read a state, messages in any culture, and that
    /// checking a game changes nothing in it.
    /// </summary>
    public class InvariantWatchTests
    {
        static GameState Copy(GameState s) => Json.Parse<GameState>(Json.Stringify(s));

        static GameState[] One(GameState s) => new[] { s };

        [Fact(DisplayName = "the bookkeeping checks are one copy, in the simulation the game runs")]
        public void OneCopy()
        {
            Assert.Same(typeof(GameState).Assembly, typeof(Invariants).Assembly);
            Assert.DoesNotContain(typeof(InvariantWatchTests).Assembly.GetTypes(), t => t.Name == "Invariants");
        }

        [Fact(DisplayName = "the bookkeeping checks run at once, then every few seconds, and find nothing in a sound game")]
        public void RunAtOnceThenEveryFewSeconds()
        {
            var h = Create();
            h.Run(120);
            var w = new InvariantWatch();
            Assert.True(w.Due(0));
            Assert.Equal("not checked yet", w.Summary);
            Assert.Null(w.Check(One(h.s), 10));
            Assert.Equal(1, w.Checks);
            Assert.Equal(0, w.Count);
            Assert.Empty(w.Lines);
            Assert.Null(w.First);
            Assert.Null(w.Error);
            Assert.Equal("all in order", w.Summary);
            Assert.Equal("", w.Detail);
            Assert.False(w.Due(10 + InvariantWatch.INTERVAL - 0.01));
            Assert.True(w.Due(10 + InvariantWatch.INTERVAL));
            w.CheckAt(double.NegativeInfinity);
            Assert.True(w.Due(10.1), "a debug tool just run asks for a check at the next look");
        }

        [Fact(DisplayName = "a broken site's problems are listed word for word, the first is kept with where and when, and stays once the books are in order again")]
        public void ListsProblemsAndKeepsTheFirst()
        {
            var h = Create();
            h.Run(120);
            Assert.Equal(Sites.Southfield, h.s.siteId);
            var broken = Copy(h.s);
            broken.locks["test:zone"] = "FL-99";
            const string LINE = "test:zone is held by FL-99, which does not exist";
            string first = $"WH-01 day {Js.S(broken.day)} {Format.ClockString(broken.time)}: {LINE}";
            var w = new InvariantWatch();
            Assert.Equal(first, w.Check(One(broken), 0));
            Assert.Equal(1, w.Count);
            Assert.Equal(new List<string> { LINE }, new List<string>(w.Lines));
            Assert.Equal(first, w.First);
            Assert.Equal("1 problem", w.Summary);
            Assert.Equal($"{LINE}\nfirst seen {first}", w.Detail);
            // the same again is no news for the log
            Assert.Null(w.Check(One(broken), 3));
            Assert.Equal(2, w.Faulty);
            // the books in order again: the first problem stays on show
            Assert.Null(w.Check(One(h.s), 6));
            Assert.Equal(0, w.Count);
            Assert.Empty(w.Lines);
            Assert.Equal("in order now; 2 of 3 checks found problems", w.Summary);
            Assert.Equal($"first seen {first}", w.Detail);
            w.Reset();
            Assert.Equal("not checked yet", w.Summary);
            Assert.Null(w.First);
            Assert.Equal(0, w.Faulty);
            Assert.True(w.Due(-1e9));
        }

        [Fact(DisplayName = "with several sites open each problem names its site, and only the first few are listed")]
        public void SeveralSitesAndTheFirstFew()
        {
            var h = Create();
            h.Run(120);
            var home = Copy(h.s);
            var other = Copy(h.s);
            other.siteId = Sites.Riverside;
            home.locks["test:zone"] = "FL-99";
            for (int i = 0; i < 7; i++) other.locks[$"test:zone{i}"] = "FL-99";
            var w = new InvariantWatch();
            Assert.StartsWith("WH-01 day ", w.Check(new[] { home, other }, 0));
            Assert.Equal(8, w.Count);
            Assert.Equal(InvariantWatch.SHOWN, w.Lines.Count);
            Assert.Equal("WH-01: test:zone is held by FL-99, which does not exist", w.Lines[0]);
            Assert.Equal("WH-02: test:zone0 is held by FL-99, which does not exist", w.Lines[1]);
            Assert.Equal("8 problems", w.Summary);
            Assert.Contains($"and {8 - InvariantWatch.SHOWN} more", w.Detail);
        }

        [Fact(DisplayName = "a check that cannot read a site says so, once to the log, and never throws")]
        public void ACheckThatFailsSaysSo()
        {
            var h = Create();
            var torn = Copy(h.s);
            torn.slots = null;
            var w = new InvariantWatch();
            string news = w.Check(new[] { h.s, torn }, 0);
            Assert.StartsWith("the check failed: WH-01: NullReferenceException", news);
            Assert.StartsWith("WH-01: NullReferenceException", w.Error);
            Assert.Equal("the check failed", w.Summary);
            Assert.StartsWith("the check failed: WH-01: NullReferenceException", w.Detail);
            Assert.Null(w.Check(new[] { h.s, torn }, 3));
            Assert.Null(w.Check(One(h.s), 6));
            Assert.Null(w.Error);
            Assert.Equal("all in order", w.Summary);
        }

        [Fact(DisplayName = "the checks' messages read the same in any culture, as the original's do")]
        public void MessagesInAnyCulture()
        {
            var s = Copy(Create().s);
            var f = s.forklifts.Values[0];
            f.stepIndex = -1;
            var was = CultureInfo.CurrentCulture;
            try
            {
                // Swedish writes a minus sign (U+2212) where JavaScript writes a hyphen
                CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
                Assert.Equal(new List<string> { $"{f.id} is at step -1 of {Js.S(f.steps.Count)}" }, Invariants.NumberViolations(s));
            }
            finally
            {
                CultureInfo.CurrentCulture = was;
            }
        }

        [Fact(DisplayName = "checking a game changes nothing in it: it plays on exactly as one never checked")]
        public void CheckingChangesNothing()
        {
            var a = Create(start: "unit");
            var b = Create(start: "unit");
            var w = new InvariantWatch();
            for (int i = 0; i < 10; i++)
            {
                a.Run(30);
                b.Run(30);
                w.Check(One(a.s), i * InvariantWatch.INTERVAL);
            }
            Assert.Equal(Fingerprint(b.s), Fingerprint(a.s));
            Assert.Equal(10, w.Checks);
            Assert.Equal(0, w.Faulty);
        }
    }
}
