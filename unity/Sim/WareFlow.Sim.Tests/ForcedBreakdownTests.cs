using System;
using System.Collections.Generic;
using System.Globalization;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The debug tools' breakdown of a named forklift (DebugCommands.BreakDownForklift, which the batch pictures use for
    /// the breakdown card): two games played alike, one broken down by the random event steered onto the forklift (as
    /// BreakdownRecoveryTests steers it), the other by the command. Apart from the draw the event makes to pick it and the
    /// debug mark the command leaves, the two games are the same, then and as they play on.
    /// </summary>
    public class ForcedBreakdownTests
    {
        static bool Empty(string x) => string.IsNullOrEmpty(x);

        static List<Forklift> Breakable(GameState s) => s.forklifts.Values.Filter(f => EventSystem.CanBreakDown(s, f));

        /// <summary>The random breakdown event, steered onto this forklift (the game's random stream wound on to a pick of it).</summary>
        static GameEvent RandomBreakdown(SimHarness h, Forklift f)
        {
            var s = h.s;
            var fl = Breakable(s);
            int at = fl.IndexOf(f);
            Assert.True(at >= 0 && fl.Count >= 2, $"the event can pick {f.id} ({fl.Count} to pick from)");
            for (int k = 0; k < 64; k++)
            {
                int rng = s.rng;
                if ((int)Math.Floor(Rng.NextRandom(s) * fl.Count) == at)
                {
                    s.rng = rng;
                    break;
                }
            }
            var ev = EventSystem.TriggerEvent(h.Ctx(), EventKind.forkliftBreakdown);
            Assert.True(ev != null && ev.data.forkliftId == f.id, $"the breakdown lands on {f.id}");
            return ev;
        }

        /// <summary>The sounds and other effects waiting for the view, in words.</summary>
        static string Effects(SimHarness h) =>
            string.Join("|", h.sim.effects.Map(e => e is SoundEffect se ? string.Format(CultureInfo.InvariantCulture, "{0}@{1},{2}", se.id, se.x, se.z) : e.GetType().Name));

        /// <summary>
        /// A game brought to the moment of the breakdown, the same way each time: FL-01 sent to pick up a pallet still
        /// inside TRK-2481 at its door ("pick-up"), or the first forklift on an automatic job with its forks empty ("automatic").
        /// </summary>
        static Forklift Setup(SimHarness h, string kase)
        {
            Quiet(h.s);
            if (kase == "pick-up")
            {
                var t = h.s.trucks["TRK-2481"];
                Assert.True(h.Run(300, () => t.status == TruckStatus.unloading), $"TRK-2481 unloading at its door ({t.status})");
                Assert.True(h.Run(240, () => Breakable(h.s).Count == h.s.forklifts.Count), "every forklift free of pallets at once");
                var p = t.cargo.Map(id => h.s.pallets[id]).FindFirst(x => Empty(x.taskId) || h.s.tasks[x.taskId]?.status == TaskStatus.pending);
                Assert.True(p != null, "a pallet aboard waiting for its unload");
                var fl = h.s.forklifts["FL-01"];
                var r = h.cmd.ForkliftPickUp(fl.id, p.id);
                Assert.True(r.ok, r.message);
                h.Run(0.5);
                return fl;
            }
            Forklift f = null;
            Assert.True(h.Run(300, () =>
            {
                f = h.s.forklifts.Values.FindFirst(x => !Empty(x.taskId) && h.s.tasks[x.taskId]?.manual == false && EventSystem.CanBreakDown(h.s, x));
                return f != null && Breakable(h.s).Count >= 2;
            }), "a forklift on an automatic job with its forks empty");
            return f;
        }

        public static IEnumerable<object[]> Cases()
        {
            yield return new object[] { "pick-up" };
            yield return new object[] { "automatic" };
        }

        [Theory(DisplayName = "the debug breakdown of a named forklift does to it exactly what the random breakdown event does when it picks it")]
        [MemberData(nameof(Cases))]
        public void TheDebugBreakdownOfANamedForkliftDoesWhatTheRandomEventDoes(string kase)
        {
            var a = Create();
            var b = Create();
            var fa = Setup(a, kase);
            var fb = Setup(b, kase);
            Assert.Equal(fa.id, fb.id);
            Assert.Equal(Fingerprint(a.s), Fingerprint(b.s));
            string job = fa.taskId;

            var evA = RandomBreakdown(a, fa);
            var r = b.cmd.Debug.BreakDownForklift(fb.id);
            Assert.True(r.ok, r.message);
            var evB = b.s.events.FindFirst(e => !e.resolved && e.data.forkliftId == fb.id);
            Assert.NotNull(evB);
            Assert.Equal(Fingerprint(evA), Fingerprint(evB));
            if (kase == "pick-up")
            {
                Assert.True(b.s.tasks[job] == null && !fb.manual, "the pick-up order is over");
                Assert.Contains("Its order for ", evB.message);
            }
            else Assert.Equal(TaskStatus.pending, b.s.tasks[job].status);
            Assert.True(fb.brokenUntil > b.s.time, "broken down");
            Assert.Equal(Effects(a), Effects(b));
            // the command is a debug tool: the career is marked
            Assert.True(b.s.progress.devToolsUsed);
            Assert.False(a.s.progress.devToolsUsed);

            // the rest is the same game: the event's pick drew from the random stream, the command drew nothing
            b.s.progress.devToolsUsed = a.s.progress.devToolsUsed;
            b.s.rng = a.s.rng;
            Assert.Equal(Fingerprint(a.s), Fingerprint(b.s));
            Assert.True(a.cmd.ResolveEvent(evA.id, "wait").ok);
            Assert.True(b.cmd.ResolveEvent(evB.id, "wait").ok);
            a.Run(120);
            b.Run(120);
            Assert.Equal(Fingerprint(a.s), Fingerprint(b.s));
            Assert.Empty(Invariants.CheckInvariants(b.s));
        }

        [Fact(DisplayName = "the debug breakdown refuses a forklift the event never picks, and changes nothing")]
        public void TheDebugBreakdownRefusesAForkliftTheEventNeverPicks()
        {
            var h = Create();
            Quiet(h.s);
            Forklift laden = null;
            Assert.True(h.Run(600, () => (laden = h.s.forklifts.Values.FindFirst(f => !Empty(f.carried))) != null), "a forklift carrying a pallet");
            string before = Fingerprint(h.s);
            var r = h.cmd.Debug.BreakDownForklift(laden.id);
            Assert.False(r.ok);
            Assert.Contains("carrying", r.message);
            Assert.False(h.cmd.Debug.BreakDownForklift("FL-99").ok);
            Assert.False(h.cmd.Debug.BreakDownForklift(null).ok);
            Assert.Equal(before, Fingerprint(h.s));

            // one broken down already
            var free = h.s.forklifts.Values.FindFirst(f => EventSystem.CanBreakDown(h.s, f));
            Assert.NotNull(free);
            Assert.True(h.cmd.Debug.BreakDownForklift(free.id).ok);
            int events = h.s.events.Count;
            var again = h.cmd.Debug.BreakDownForklift(free.id);
            Assert.False(again.ok);
            Assert.Contains("broken down already", again.message);
            Assert.Equal(events, h.s.events.Count);
        }
    }
}
