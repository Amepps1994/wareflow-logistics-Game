using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Audio;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The soundscape (Sim/Audio/Soundscape.cs) against the TypeScript game's (`audio/soundscape.ts`): four of the view
    /// tests' openings run through their first day, and at each checkpoint what the soundscape hears from the dump's
    /// listener views (the bed's levels, the voices with their gain, pitch and pan, the bed without voices and the
    /// conveyors' level) compared value for value (Fixtures/soundscape-ts.json.gz, made by Dump/soundscape-dump.ts).
    /// </summary>
    public class SoundscapeTests
    {
        const string FIXTURE = "soundscape-ts.json";

        /// <summary>
        /// The cases compared with the C# game's own recording (soundscape-cs.json: the TypeScript fixture's listener views and
        /// ticks, with what the C# game hears there), where the game plays differently on purpose: classic-77, whose trucks
        /// and forklifts are elsewhere by its later checkpoints under the reputation rule of 2.3 (SimTests.REPUTATION_RULE_CASES);
        /// classic, unit and unit-5, whose trucks are held at their doors a little longer from the first one to dock under the
        /// realistic operations pass of round 4 (the dock routine), and whose floor plays out differently from then.
        /// </summary>
        static readonly HashSet<string> CS_CASES = new HashSet<string> { "classic-77", "classic", "unit", "unit-5" };
        const string CS_FIXTURE = "soundscape-cs.json";

        public static IEnumerable<object[]> Scenarios()
        {
            foreach (var p in ((JObject)Fixture.Load(FIXTURE)).Properties()) yield return new object[] { p.Name };
        }

        static ListenerView View(JToken v) => new ListenerView
        {
            x = (double)v["x"],
            z = (double)v["z"],
            zoom = (double)v["zoom"],
            yaw = v["yaw"] != null && v["yaw"].Type != JTokenType.Null ? (double)v["yaw"] : (double?)null,
            indoor = v["indoor"] != null && v["indoor"].Type != JTokenType.Null ? (double)v["indoor"] : (double?)null,
        };

        static JObject Levels(LoopLevels lv)
        {
            var o = new JObject();
            foreach (var ch in Samples.LOOP_CHANNELS) o[ch.ToString()] = lv[ch];
            return o;
        }

        static JObject Mix(SoundscapeMix m)
        {
            var voices = new JArray();
            foreach (var v in m.voices)
                voices.Add(new JObject { ["kind"] = v.kind.ToString(), ["id"] = v.id, ["x"] = v.x, ["z"] = v.z, ["gain"] = v.gain, ["pitch"] = v.pitch, ["pan"] = v.pan });
            return new JObject { ["levels"] = Levels(m.levels), ["voices"] = voices };
        }

        [Theory]
        [MemberData(nameof(Scenarios))]
        public void MatchesTheTypeScriptGame(string name)
        {
            var shots = (JArray)Fixture.Load(CS_CASES.Contains(name) ? CS_FIXTURE : FIXTURE)[name];
            var sim = new Simulation(SimTests.Opening(name));
            int i = 0;
            int heard = 0;
            foreach (var shot in shots)
            {
                int at = (int)shot["tick"];
                while (i < at)
                {
                    sim.Tick();
                    if (i % 60 == 0) sim.DrainEffects();
                    i++;
                }
                int k = 0;
                foreach (var h in (JArray)shot["heard"])
                {
                    var view = View(h["view"]);
                    bool paused = (bool)h["paused"];
                    double rain = (double)h["rain"];
                    var expected = new JObject { ["soundscape"] = h["soundscape"], ["loopLevels"] = h["loopLevels"], ["conveyor"] = h["conveyor"] };
                    var actual = new JObject
                    {
                        ["soundscape"] = Mix(Soundscape.Of(sim.state, view, paused, rain)),
                        ["loopLevels"] = Levels(Soundscape.LoopLevels(sim.state, view, paused, rain)),
                        ["conveyor"] = Soundscape.ConveyorLevel(sim.state, view),
                    };
                    var d = Fixture.Diff(expected, actual, 20);
                    if (d.Count > 0) throw new XunitException($"{name}: the soundscape differs from {(CS_CASES.Contains(name) ? "the C# game's own recording" : "the TypeScript game")} at tick {at}, view {k}:\n  " + string.Join("\n  ", d));
                    heard += ((JArray)h["soundscape"]["voices"]).Count;
                    k++;
                }
            }
            Assert.True(heard > 50, $"only {heard} voices heard in {name}: the views miss the vehicles");
        }

        /// <summary>
        /// Records the C# game's own soundscape for the cases in <see cref="CS_CASES"/> (Fixtures/soundscape-cs.json.gz): the
        /// TypeScript fixture's snapshots with what the C# game hears from the same views at the same ticks.
        /// </summary>
        [Fact(Skip = Fixture.RECORD)]
        public void RecordTheCSharpGamesOwnSoundscapeFixture()
        {
            var o = new JObject();
            foreach (var name in CS_CASES)
            {
                var shots = (JArray)Fixture.Load(FIXTURE)[name].DeepClone();
                var sim = new Simulation(SimTests.Opening(name));
                int i = 0;
                foreach (var shot in shots)
                {
                    int at = (int)shot["tick"];
                    while (i < at)
                    {
                        sim.Tick();
                        if (i % 60 == 0) sim.DrainEffects();
                        i++;
                    }
                    foreach (var h in (JArray)shot["heard"])
                    {
                        var view = View(h["view"]);
                        bool paused = (bool)h["paused"];
                        double rain = (double)h["rain"];
                        h["soundscape"] = Mix(Soundscape.Of(sim.state, view, paused, rain));
                        h["loopLevels"] = Levels(Soundscape.LoopLevels(sim.state, view, paused, rain));
                        h["conveyor"] = Soundscape.ConveyorLevel(sim.state, view);
                    }
                }
                o[name] = shots;
            }
            Fixture.WriteRecording(CS_FIXTURE, o);
        }
    }
}
