using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// Small helpers the ported tests of this group share, for idioms of the TypeScript tests that C# has no word for:
    /// an object spread (<c>{ ...x }</c>, a shallow copy) and a save written out and parsed back
    /// (<c>JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS, others)))</c>).
    /// </summary>
    public static class Group6Helpers
    {
        static readonly MethodInfo memberwiseClone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary><c>{ ...x }</c>: a new object with the same members, the nested objects shared, as a spread makes.</summary>
        public static T ShallowCopy<T>(T x) where T : class => (T)memberwiseClone.Invoke(x, null);

        /// <summary>
        /// <c>JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS, others)))</c>: the save file as the JSON it is
        /// written as. The player's settings are the game's own (Game/), passed through untouched: an empty object here.
        /// </summary>
        public static JObject SaveJson(GameState s, IEnumerable<GameState> others = null) =>
            (JObject)Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new JObject(), others ?? new List<GameState>())));

        /// <summary><c>JSON.parse(text)</c>: numbers as doubles, strings left as strings (never read as dates).</summary>
        public static JToken Parse(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
            return JToken.ReadFrom(reader);
        }
    }
}
