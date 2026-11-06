using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Save;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// What the ported saves, conveyor, hub, slotting, delays, logistics, peak, lane-wait and peaks tests share beyond
    /// Harness.cs: a save as the JSON the original's <c>JSON.parse(JSON.stringify(makeSaveFile(...)))</c> gives, the
    /// player's settings it carries, and the digest the peaks suite compares two runs by.
    /// </summary>
    public static class Group4Helpers
    {
        /// <summary>
        /// The original's DEFAULT_SETTINGS as a save carries them. The simulation passes the player's settings through a
        /// save without reading them (the Unity game keeps its own, Game/GameSettings.cs), so an empty record stands in.
        /// </summary>
        public static JObject DefaultSettings() => new JObject();

        /// <summary><c>JSON.parse(text)</c>: numbers as doubles, dates left as the strings they are.</summary>
        public static JToken Parse(string text)
        {
            using var reader = new JsonTextReader(new StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
            return JToken.ReadFrom(reader);
        }

        /// <summary><c>JSON.stringify(value)</c> of a JSON value (compact).</summary>
        public static string Text(JToken value) => value.ToString(Formatting.None);

        /// <summary><c>JSON.parse(JSON.stringify(makeSaveFile(state, settings, others)))</c>.</summary>
        public static JObject SaveJson(GameState state, JToken settings = null, IEnumerable<GameState> others = null) =>
            (JObject)Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(state, settings ?? DefaultSettings(), others)));

        /// <summary>The records of a JSON map (<c>Object.values(map)</c>), skipping entries that are not objects.</summary>
        public static List<JObject> Values(JToken map)
        {
            var o = new List<JObject>();
            if (map is JObject m) foreach (var p in m.Properties()) if (p.Value is JObject v) o.Add(v);
            return o;
        }

        /// <summary>
        /// scripts/lib/peakMeter.ts's <c>digest(net)</c>: the network's sites as a save of the site on screen (with the others)
        /// reads them back, written with every object's keys in order, for comparing two runs. A load drops references a
        /// running game keeps but never uses again (the pallet ids of an order delivered and gone), so both runs are read
        /// through the same normalisation.
        /// </summary>
        public static string Digest(Network net)
        {
            var home = net.Active.state;
            var others = net.States.Filter(x => x != home);
            var loaded = SaveSystem.RestoreSave(SaveJson(home, DefaultSettings(), others));
            if (loaded == null) throw new System.InvalidOperationException("the save did not load");
            var all = new JArray { Fixture.ToJson(loaded.state) };
            foreach (var o in loaded.others) all.Add(Fixture.ToJson(o));
            return Harness.Stringify(SortKeys(all));
        }

        /// <summary>A JSON value with every object's keys sorted (by UTF-16 code units, as JavaScript's &lt; compares strings).</summary>
        static JToken SortKeys(JToken t)
        {
            switch (t)
            {
                case JObject o:
                {
                    var keys = new List<string>();
                    foreach (var p in o.Properties()) keys.Add(p.Name);
                    keys.SortOrdinal();
                    var n = new JObject();
                    foreach (var k in keys) n[k] = SortKeys(o[k]);
                    return n;
                }
                case JArray a:
                {
                    var n = new JArray();
                    foreach (var x in a) n.Add(SortKeys(x));
                    return n;
                }
                default:
                    return t.DeepClone();
            }
        }

        /// <summary>
        /// scripts/lib/peakMeter.ts's <c>firstDiff(a, b)</c>: the first difference between two serialised states, as a path
        /// and the two values (keys walked in sorted order), or null when they are the same.
        /// </summary>
        public static string FirstDiff(JToken a, JToken b, string path = "")
        {
            if (JToken.DeepEquals(a, b)) return null;
            if (a == null || b == null || a.Type != b.Type || !(a is JObject || a is JArray))
            {
                string Show(JToken x)
                {
                    string s = x == null ? "undefined" : Harness.Stringify(x);
                    return s.Length > 80 ? s.Substring(0, 80) : s;
                }
                return $"{(path.Length > 0 ? path : "(root)")}: {Show(a)} vs {Show(b)}";
            }
            var keys = new List<string>();
            if (a is JObject oa)
            {
                var ob = (JObject)b;
                var seen = new HashSet<string>();
                foreach (var p in oa.Properties()) if (seen.Add(p.Name)) keys.Add(p.Name);
                foreach (var p in ob.Properties()) if (seen.Add(p.Name)) keys.Add(p.Name);
                keys.SortOrdinal();
                foreach (var k in keys)
                {
                    var d = FirstDiff(oa[k], ob[k], $"{path}.{k}");
                    if (d != null) return d;
                }
                return null;
            }
            var xa = (JArray)a;
            var xb = (JArray)b;
            int len = System.Math.Max(xa.Count, xb.Count);
            for (int i = 0; i < len; i++) keys.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
            keys.SortOrdinal();
            foreach (var k in keys)
            {
                int i = int.Parse(k, System.Globalization.CultureInfo.InvariantCulture);
                var d = FirstDiff(i < xa.Count ? xa[i] : null, i < xb.Count ? xb[i] : null, $"{path}.{k}");
                if (d != null) return d;
            }
            return null;
        }
    }
}
