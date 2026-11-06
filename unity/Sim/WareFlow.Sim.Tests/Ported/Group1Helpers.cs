using System;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;
using Xunit.Sdk;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// What the ported tests of this group need besides the shared harness: node's <c>assert</c> with its messages
    /// (xUnit's Assert.Equal takes none), the original's <c>JSON.parse(JSON.stringify(x))</c> round trip of a save, and
    /// the save system's own reading of a traffic record (private in the C# port, as it is internal to the original's
    /// save system but exported for its tests).
    /// </summary>
    public static class Group1Helpers
    {
        /// <summary><c>assert.ok(value, message)</c>.</summary>
        public static void Ok(bool value, string message = null)
        {
            if (!value) throw new XunitException(message ?? "expected a truthy value");
        }

        /// <summary><c>assert.equal(actual, expected, message)</c> (strict: the same value).</summary>
        public static void Eq<T>(T actual, T expected, string message = null)
        {
            if (!Equals(actual, expected)) throw new XunitException($"{message ?? "not equal"}: expected {Show(expected)}, got {Show(actual)}");
        }

        /// <summary><c>assert.notEqual(actual, expected, message)</c>.</summary>
        public static void NotEq<T>(T actual, T expected, string message = null)
        {
            if (Equals(actual, expected)) throw new XunitException($"{message ?? "equal"}: both {Show(actual)}");
        }

        /// <summary><c>assert.equal</c> on two numbers, as JavaScript compares them (an int and a double of the same value are equal).</summary>
        public static void Num(double actual, double expected, string message = null)
        {
            if (!(actual == expected)) throw new XunitException($"{message ?? "not equal"}: expected {Js.S(expected)}, got {Js.S(actual)}");
        }

        /// <summary><c>assert.match(text, re, message)</c>.</summary>
        public static void Match(string text, string pattern, string message = null)
        {
            if (text == null || !Regex.IsMatch(text, pattern)) throw new XunitException($"{message ?? "no match"}: {Show(text)} does not match /{pattern}/");
        }

        /// <summary><c>assert.doesNotMatch(text, re, message)</c>.</summary>
        public static void NoMatch(string text, string pattern, string message = null)
        {
            if (text != null && Regex.IsMatch(text, pattern)) throw new XunitException($"{message ?? "a match"}: {Show(text)} matches /{pattern}/");
        }

        /// <summary><c>assert.deepEqual(actual, expected, message)</c> over the game's JSON of both.</summary>
        public static void Deep(object actual, object expected, string message = null)
        {
            string a = Harness.Stringify(actual);
            string e = Harness.Stringify(expected);
            if (a != e) throw new XunitException($"{message ?? "not deep-equal"}:\n  expected {e}\n  got      {a}");
        }

        static string Show(object x) => x == null ? "null" : x is string s ? $"'{s}'" : x is double d ? Js.S(d) : x.ToString();

        /// <summary><c>JSON.parse(JSON.stringify(makeSaveFile(state, DEFAULT_SETTINGS, others)))</c>: a save as the JSON a file holds.</summary>
        public static JObject SaveJson(GameState state, params GameState[] others)
        {
            var file = SaveSystem.MakeSaveFile(state, DefaultSettings(), others);
            return JObject.Parse(SaveSystem.Serialize(file));
        }

        /// <summary>
        /// The settings a save is made with in the tests (the original's DEFAULT_SETTINGS): the simulation carries them
        /// through untouched (the game's settings, and their sanitising, live in the Unity game assembly), so any record
        /// does; this one says which.
        /// </summary>
        public static JToken DefaultSettings() => new JObject { ["defaults"] = true };

        /// <summary><c>restoreSave(JSON.parse(JSON.stringify(file)))</c>.</summary>
        public static LoadResult Restore(JToken file) => SaveSystem.RestoreSave(file.DeepClone());

        static readonly MethodInfo readTraffic = typeof(SaveSystem).GetMethod("ReadTraffic", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("SaveSystem.ReadTraffic is gone");

        /// <summary>The original's <c>readTraffic(raw)</c> (systems/trafficMeter): the save system's reading of a traffic record.</summary>
        public static TrafficRecord ReadTraffic(JToken raw) => (TrafficRecord)readTraffic.Invoke(null, new object[] { raw });
    }
}
