using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Yard30
{
    /// <summary>
    /// 3.0, YARD-LOCK3: the yard's right of way (YardRightOfWay). Up to 2.10 two trucks held by each other for 9 s passed
    /// through each other; three each in the way of both others passed into each other in turn and stood for good (Make it
    /// pay, the growing player, seed 3, day 3 from 11:00). Both 2.10 candidates made the pass wider; they were reverted.
    /// 3.0 has trucks give way and back up instead, and never drive into another. These play the audit's saved run.
    /// </summary>
    public class YardRightOfWayTests
    {
        const string DOCK2 = "TRK-2941"; // outbound, pulling past Dock 2 to back on
        const string NORTH = "TRK-2929"; // inbound, heading round to the north door
        const string DOCK1 = "TRK-2937"; // leaving Dock 1

        sealed class Watch
        {
            readonly Dictionary<string, double> ghostUntil = new Dictionary<string, double>();
            public readonly List<string> passes = new List<string>();
            public double deepest = double.PositiveInfinity;
            public string deepestPair;

            public Watch(GameState s)
            {
                foreach (var t in s.trucks.Values) ghostUntil[t.id] = t.ghostUntil;
            }

            public void Look(GameState s, bool bodies)
            {
                var all = s.trucks.Values.Where(t => t.spawned && t.pts.Count > 1).ToList();
                foreach (var t in all)
                {
                    ghostUntil.TryGetValue(t.id, out double was);
                    if (t.ghostUntil > was + 1e-9) passes.Add($"{t.id} through {t.ghostOf} at {Format.ClockString(s.time)}");
                    ghostUntil[t.id] = t.ghostUntil;
                }
                if (!bodies) return;
                for (int i = 0; i < all.Count; i++)
                    for (int j = i + 1; j < all.Count; j++)
                    {
                        double gap = Gap(all[i], all[j]);
                        if (gap < deepest) { deepest = gap; deepestPair = $"{all[i].id} & {all[j].id} at {Format.ClockString(s.time)}"; }
                    }
            }
        }

        /// <summary>The space between two trucks' bodies, as rectangles square at the bumpers (m): below 0 they overlap.</summary>
        static double Gap(Truck a, Truck b) => YardRightOfWay.Gap(a, b);

        static (Simulation sim, Watch watch) Play(string fixture, double simSeconds, bool bodies, Func<GameState, bool> until = null)
        {
            var res = SaveSystem.RestoreSave(Fixture.Load(fixture));
            Assert.NotNull(res.state);
            var sim = new Simulation(res.state);
            var w = new Watch(sim.state);
            int ticks = (int)(simSeconds / TICK);
            for (int i = 0; i < ticks; i++)
            {
                sim.Tick();
                if (i % 60 == 0) sim.effects.Clear();
                w.Look(sim.state, bodies);
                if (until != null && until(sim.state)) break;
            }
            return (sim, w);
        }

        [Fact(DisplayName = "the three trucks of the 2.10 yard lock meet but never lock: they give way, none passes through another, none drives into another")]
        public void TheLockNeverForms()
        {
            // the run at 10:43, six game minutes before the three meet; to 11:13
            var (sim, w) = Play("saves/v2.10.0-yard-pre-lock.json", 180, true);
            var s = sim.state;
            var dock2 = s.trucks[DOCK2];
            Assert.True(dock2 == null || dock2.status != TruckStatus.movingToDock, $"{DOCK2} has reached Dock 2 ({dock2?.status}, {dock2?.note})");
            var north = s.trucks[NORTH];
            Assert.True(north == null || north.status != TruckStatus.movingToDock || north.motion.s > 100, $"{NORTH} is round at the north doors ({north?.status}, {north?.note})");
            Assert.True(w.passes.Count == 0, "no truck passes through another: " + string.Join("; ", w.passes));
            // the body check keeps 5 cm between bodies (a slide along a side may close that, never past touching)
            Assert.True(w.deepest > -0.01, $"no truck drives into another ({w.deepest:0.00} m: {w.deepestPair})");
        }

        [Fact(DisplayName = "the 2.10 yard lock, already formed, is undone by backing up, not by passing through")]
        public void TheFormedLockIsUndoneByBackingUp()
        {
            // the run at 10:49 as 2.10 played it: the three already in each other's way
            bool backed = false;
            var (sim, w) = Play("saves/v2.10.0-yard-lock.json", 180, false, s =>
            {
                backed |= s.trucks.Values.Any(t => t.backTo != null);
                return false;
            });
            var s = sim.state;
            var dock2 = s.trucks[DOCK2];
            Assert.True(dock2 == null || dock2.status != TruckStatus.movingToDock, $"{DOCK2} has reached Dock 2 ({dock2?.status}, {dock2?.note})");
            var north = s.trucks[NORTH];
            Assert.True(north == null || north.status != TruckStatus.movingToDock || north.motion.s > 20, $"{NORTH} has moved on round to its door ({north?.status}, {north?.note})");
            int stuck = s.trucks.Values.Count(t => t.spawned && t.speed < 0.05 && t.blockedBy != null && t.status != TruckStatus.waitingAtGate);
            Assert.True(stuck <= 1, $"{stuck} trucks stand blocked");
            Assert.True(backed, "a truck backed up to let the others by");
            Assert.True(w.passes.Count == 0, "no truck passes through another: " + string.Join("; ", w.passes));
        }

        [Fact(DisplayName = "a second 2.10 lock, found on an unseen seed: two trucks leaving the docks in each other's way get out, without passing through anything")]
        public void TheUnseenDockLaneLockClears()
        {
            // Peak rush with the round 7 player, seed 9001, saved by 2.10.0 at day 15 00:00. In 2.10.0, at 00:11, TRK-6203
            // and TRK-6204, both leaving, stop in each other's way in the dock lane and stand there for good (played on from
            // this save, still there at 02:00); staging fills, the gate jams behind them and the run goes bankrupt
            var (sim, w) = Play("saves/v2.10.0-yard-lock-pr9001.json", 360, true);
            var s = sim.state;
            foreach (var id in new[] { "TRK-6203", "TRK-6204" })
            {
                var t = s.trucks[id];
                Assert.True(t == null, $"{id} has left the site ({t?.status}, {t?.note}, held by {t?.blockedBy})");
            }
            Assert.True(w.passes.Count == 0, "no truck passes through another: " + string.Join("; ", w.passes));
            Assert.True(w.deepest > -0.01, $"no truck drives into another ({w.deepest:0.00} m: {w.deepestPair})");
        }

        [Fact(DisplayName = "a lock a back-up cannot undo still ends: the truck chosen to back up with a truck right behind it is not chosen again and again")]
        public void ALockNoBackUpUndoesStillEnds()
        {
            // A long career on an earlier 3.0 build (seed 20481, the hybrid player, day 7 04:00): TRK-3468 in the gate lane
            // and TRK-3480 in the turn behind it each held by the other since day 5 01:30, 33 trucks queued on the road.
            // TRK-3468 had been chosen to back up for TRK-3480, which stood right behind it, so each back-up gave up at once
            // and started the lock's clock over every 3 s.
            const string LANE = "TRK-3468", TURN = "TRK-3480";
            var (sim, w) = Play("saves/yard30-gate-backup-loop.json", 180, false);
            var s = sim.state;
            var lane = s.trucks[LANE];
            var turn = s.trucks[TURN];
            Assert.True(lane == null || lane.status != TruckStatus.approaching, $"{LANE} has got through the gate ({lane?.status}, {lane?.note})");
            Assert.True(turn == null || turn.status != TruckStatus.approaching, $"{TURN} has got through the gate ({turn?.status}, {turn?.note})");
            Assert.True(w.passes.Count == 0, "no truck passes through another: " + string.Join("; ", w.passes));
        }

        [Fact(DisplayName = "a save in the middle of a back-up plays on exactly as the game would have without it")]
        public void ABackUpPlaysOnTheSameAfterAReload()
        {
            var (sim, _) = Play("saves/v2.10.0-yard-lock.json", 180, false, s => s.trucks.Values.Any(t => t.backTo != null && t.backSince != null && s.time - t.backSince > 0.5));
            var s = sim.state;
            var backing = s.trucks.Values.FirstOrDefault(t => t.backTo != null);
            Assert.True(backing != null, "the set-up: a truck is backing up");
            Assert.True(!backing.motion.reverse && Helpers.IsReversing(backing), "a truck backing up shows as reversing (lamps, alarm, mirrors), though its route runs forwards");
            string text = SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new JObject()));
            var again = new Simulation(SaveSystem.RestoreSave(text).state);
            Assert.Equal(backing.backTo, again.state.trucks[backing.id].backTo);
            Assert.Equal(backing.backFor, again.state.trucks[backing.id].backFor);
            for (int i = 0; i < (int)(120 / TICK); i++)
            {
                sim.Tick();
                again.Tick();
                if (i % 60 == 0) { sim.effects.Clear(); again.effects.Clear(); }
            }
            string Strip(string json) => System.Text.RegularExpressions.Regex.Replace(json, "\"savedAt\":\"[^\"]*\",?", "");
            Assert.Equal(Strip(SaveSystem.Serialize(SaveSystem.MakeSaveFile(sim.state, new JObject()))), Strip(SaveSystem.Serialize(SaveSystem.MakeSaveFile(again.state, new JObject()))));
        }
    }
}
