using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// What node:assert/strict gives the ported tests of this group that Xunit's Assert does not say the same way:
    /// deepEqual on game values (compared as the JSON the game writes, a missing member the same as null), match and
    /// doesNotMatch with a JavaScript regular expression, and ok with its message.
    /// </summary>
    public static class Group3Helpers
    {
        /// <summary><c>assert.ok(cond, message)</c>.</summary>
        public static void Ok(bool cond, string message = null) => Assert.True(cond, message);

        /// <summary><c>assert.deepEqual(actual, expected, message)</c> on game values, through the JSON each writes.</summary>
        public static void DeepEqual(object actual, object expected, string message = null)
        {
            var d = Fixture.Diff(Fixture.ToJson(expected), Fixture.ToJson(actual), 20);
            if (d.Count > 0) throw new XunitException($"{message ?? "not deep-equal"}:\n  " + string.Join("\n  ", d));
        }

        /// <summary>Whether two game values write the same JSON (deepEqual, as a test rather than an assertion).</summary>
        public static bool SameJson(object a, object b) => Fixture.Diff(Fixture.ToJson(a), Fixture.ToJson(b), 1).Count == 0;

        /// <summary><c>assert.notDeepEqual</c>-free check that a list of ids or numbers is what it should be, in order.</summary>
        public static void Seq<T>(IList<T> actual, params T[] expected) => DeepEqual(actual, expected);

        /// <summary>A JavaScript regular expression's source as .NET reads it (the two agree on what these tests use; ECMAScript mode is not used because it refuses lookbehind and \p).</summary>
        static Regex Rx(string pattern) => new Regex(pattern, RegexOptions.CultureInvariant);

        /// <summary><c>assert.match(text, /pattern/, message)</c>.</summary>
        public static void Match(string text, string pattern, string message = null)
        {
            if (text == null) throw new XunitException($"{message ?? "assert.match"}: the input is null, not a string to match /{pattern}/");
            if (!Rx(pattern).IsMatch(text)) throw new XunitException($"{message ?? "assert.match"}: \"{text}\" does not match /{pattern}/");
        }

        /// <summary><c>assert.doesNotMatch(text, /pattern/, message)</c>.</summary>
        public static void NoMatch(string text, string pattern, string message = null)
        {
            if (text == null) throw new XunitException($"{message ?? "assert.doesNotMatch"}: the input is null");
            if (Rx(pattern).IsMatch(text)) throw new XunitException($"{message ?? "assert.doesNotMatch"}: \"{text}\" matches /{pattern}/");
        }

        /// <summary><c>/pattern/.test(text)</c>.</summary>
        public static bool Test(string pattern, string text) => text != null && Rx(pattern).IsMatch(text);

        /// <summary>A regular expression that matches <paramref name="s"/> literally (for patterns built from ids and names).</summary>
        public static string Esc(string s) => Regex.Escape(s);

        /// <summary><c>JSON.parse(JSON.stringify(x))</c> of a game value: the JSON the game writes, as a mutable tree.</summary>
        public static JObject Clone(object value) => (JObject)Parse(Harness.Stringify(value));

        /// <summary><c>JSON.parse(text)</c>: numbers as doubles, no strings read as dates.</summary>
        public static JToken Parse(string text)
        {
            using var reader = new Newtonsoft.Json.JsonTextReader(new System.IO.StringReader(text)) { FloatParseHandling = Newtonsoft.Json.FloatParseHandling.Double, DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
            return JToken.ReadFrom(reader);
        }

        /// <summary><c>structuredClone(x)</c> of a game value: a deep copy through the game's JSON.</summary>
        public static T Copy<T>(T value) => Fixture.ToJson(value).ToObject<T>(Newtonsoft.Json.JsonSerializer.Create(Json.Settings));

        /// <summary>
        /// The original's DEFAULT_SETTINGS (save/saveSystem.ts) as the JSON a save carries them in; the simulation only
        /// passes them through. pauseInBackground is false, as under Node, outside the desktop app.
        /// </summary>
        public static JObject DefaultSettings() => JObject.Parse(
            "{\"labels\":\"smart\",\"cutaway\":\"auto\",\"sound\":true,\"volume\":0.5,\"devTools\":false,\"reducedMotion\":false,\"edgePan\":false," +
            "\"ambience\":true,\"dayReport\":true,\"goalsCollapsed\":false,\"pauseForDecisions\":false,\"graphics\":\"high\",\"upscaler\":\"auto\"," +
            "\"renderScale\":100,\"sharpness\":0.5,\"lowLatency\":\"auto\",\"dayNight\":true,\"weather\":true,\"frameCap\":0,\"showFps\":false," +
            "\"pauseInBackground\":false,\"updateCheck\":true,\"autoUpdate\":true,\"uiScale\":\"standard\",\"vestPalette\":\"standard\",\"keybinds\":{}}");

        /// <summary><c>JSON.parse(JSON.stringify(makeSaveFile(state, DEFAULT_SETTINGS, others)))</c>: a save as a mutable tree.</summary>
        public static JObject SaveFileJson(GameState state, IEnumerable<GameState> others = null) => Clone(Save.SaveSystem.MakeSaveFile(state, DefaultSettings(), others));

        /// <summary><c>Object.values(o)</c> of a JSON object's members that are objects.</summary>
        public static List<JObject> Records(JToken map)
        {
            var o = new List<JObject>();
            if (map is JObject m) foreach (var p in m.Properties()) if (p.Value is JObject v) o.Add(v);
            return o;
        }

        /// <summary><c>Math.abs(a - b) &lt; eps</c>, with the values in the message.</summary>
        public static void Near(double actual, double expected, double eps, string message = null) =>
            Assert.True(Math.Abs(actual - expected) < eps, $"{message ?? "not near"}: {actual:R} vs {expected:R} (within {eps:R})");
    }
}
