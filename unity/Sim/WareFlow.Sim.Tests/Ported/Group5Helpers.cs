using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// Small helpers the ported tests of this group share, for what the TypeScript tests write inline: a save as the
    /// player's file holds it (<c>JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS)))</c>), the opening of a new
    /// site the way the tests open Regional, and <c>assert.deepEqual</c> against a JSON literal.
    /// </summary>
    public static class Group5Helpers
    {
        /// <summary>
        /// <c>JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS)))</c>: the save file as plain JSON, to edit before
        /// loading. The C# simulation passes the settings through without reading them, so an empty object stands in for
        /// the game's defaults.
        /// </summary>
        public static JObject SaveJson(GameState s) => (JObject)Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new JObject())));

        /// <summary><c>restoreSave(JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))))</c>.</summary>
        public static LoadResult SaveAndLoad(GameState s) => SaveSystem.RestoreSave(SaveJson(s));

        /// <summary><c>JSON.parse(text)</c>, numbers as doubles as JavaScript reads them.</summary>
        public static JToken Parse(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
            return JToken.ReadFrom(reader);
        }

        /// <summary>
        /// <c>createSiteState(siteId, { seed, time: 0, tick: 0, day: 1, cash, reputation: 80, progress: { ...base.progress, level } })</c>
        /// with <c>base = createInitialState({ tutorial: false, seed })</c>.
        /// </summary>
        public static GameState OpenSite(string siteId, int seed, double cash, int level)
        {
            var b = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = seed });
            // { ...base.progress, level }: a copy of the opening career's progress (base is not used again, so a deep copy reads the same)
            var progress = Json.Parse<Progress>(Json.Stringify(b.progress));
            progress.level = level;
            return InitialState.CreateSiteState(siteId, new SiteOpening { seed = seed, time = 0, tick = 0, day = 1, cash = cash, reputation = 80, progress = progress });
        }

        /// <summary>
        /// <c>assert.deepEqual(actual, expected)</c> for a value the game writes as JSON: the same members with the same
        /// values, in any order (a member the C# leaves out as null is missing, as an undefined one is in the original).
        /// </summary>
        public static void DeepEqual(string expectedJson, object actual, string message = null)
        {
            var want = Parse(expectedJson);
            var got = Fixture.ToJson(actual);
            if (!JToken.DeepEquals(want, got))
                throw new Xunit.Sdk.XunitException($"{message ?? "deepEqual"}: expected {want.ToString(Formatting.None)}, got {got.ToString(Formatting.None)}");
        }
    }
}
