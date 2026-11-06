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
            var shots = (JArray)Fixture.Load(FIXTURE)[name];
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
                    if (d.Count > 0) throw new XunitException($"{name}: the soundscape differs from the TypeScript game at tick {at}, view {k}:\n  " + string.Join("\n  ", d));
                    heard += ((JArray)h["soundscape"]["voices"]).Count;
                    k++;
                }
            }
            Assert.True(heard > 50, $"only {heard} voices heard in {name}: the views miss the vehicles");
        }
    }
}
