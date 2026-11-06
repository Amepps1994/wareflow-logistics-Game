using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;
using Xunit;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// Small helpers the second group of ported tests share, for what the TypeScript tests write inline: a spread copy
    /// (<c>{ ...f, x }</c>), <c>JSON.parse</c> as V8 reads a save, and a save written and read back as the game does it.
    /// </summary>
    public static class Group2Helpers
    {
        static readonly MethodInfo memberwiseClone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary><c>{ ...x }</c>: a shallow copy (its lists and objects shared with the original, as a spread's are).</summary>
        public static T Copy<T>(T x) where T : class => (T)memberwiseClone.Invoke(x, null);

        /// <summary><c>{ ...x, ... }</c>: a shallow copy changed by <paramref name="change"/>.</summary>
        public static T Copy<T>(T x, Action<T> change) where T : class
        {
            var o = Copy(x);
            change(o);
            return o;
        }

        /// <summary><c>JSON.parse(text)</c>: numbers as doubles, dates left as the strings they are.</summary>
        public static JToken ParseJson(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
            return JToken.ReadFrom(reader);
        }

        /// <summary>
        /// <c>JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS)))</c>. The settings are the game's (the Unity
        /// assembly's GameSettings, which a save carries but the simulation never reads), so an empty object stands in.
        /// </summary>
        public static JObject SaveFile(GameState s) => (JObject)ParseJson(SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new JObject())));

        /// <summary><c>restoreSave(JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))))!</c>.</summary>
        public static LoadResult SaveAndLoad(GameState s)
        {
            var res = SaveSystem.RestoreSave(SaveFile(s));
            Assert.NotNull(res);
            return res;
        }
    }

    /// <summary>
    /// Tests that set the simulation's static hooks (ForkliftSystem.trafficTraceGhost, Network.onAchievement): the
    /// original's test files each run in a process of their own, so a hook set in one never hears another file's games.
    /// Here they run one at a time, with no other test's simulation running beside them.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class Group2StaticHooks
    {
        public const string Name = "Group 2: static simulation hooks";
    }
}
