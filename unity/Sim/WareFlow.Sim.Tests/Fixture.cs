using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// Reads the fixtures the TypeScript game dumped (Fixtures/*.json.gz, made by the scripts in unity/Sim/Dump) and
    /// compares the C# port's own values with them: numbers exactly (the port computes the same doubles), objects key by
    /// key whatever their order, a missing member the same as null.
    /// </summary>
    public static class Fixture
    {
        static readonly Dictionary<string, JToken> cache = new Dictionary<string, JToken>();

        /// <summary>A fixture by its name without the .gz ("layout-ts.json").</summary>
        public static JToken Load(string name)
        {
            lock (cache)
            {
                if (cache.TryGetValue(name, out var t)) return t;
                string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".gz");
                using var file = File.OpenRead(path);
                using var gz = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
                using var reader = new JsonTextReader(new StreamReader(gz)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
                t = JToken.ReadFrom(reader);
                cache[name] = t;
                return t;
            }
        }

        static readonly JsonSerializer serializer = JsonSerializer.Create(Json.Settings);

        /// <summary>A C# value as the JSON the TypeScript side would have written for it.</summary>
        public static JToken ToJson(object value) => value == null ? JValue.CreateNull() : JToken.FromObject(value, serializer);

        /// <summary>Differences between what TypeScript produced (`expected`) and the port (`actual`), at most `max` of them.</summary>
        public static List<string> Diff(JToken expected, JToken actual, int max = 20)
        {
            var o = new List<string>();
            Walk(expected, actual, "$", o, max);
            return o;
        }

        public static void Same(JToken expected, JToken actual, string what)
        {
            var d = Diff(expected, actual);
            if (d.Count == 0) return;
            var sb = new StringBuilder();
            sb.AppendLine($"{what}: {d.Count}{(d.Count >= 20 ? "+" : "")} difference(s) from the TypeScript game:");
            foreach (var line in d) sb.AppendLine("  " + line);
            throw new Xunit.Sdk.XunitException(sb.ToString());
        }

        public static void Same(JToken expected, object actual, string what) => Same(expected, ToJson(actual), what);

        static bool IsNullish(JToken t) => t == null || t.Type == JTokenType.Null || t.Type == JTokenType.Undefined;

        static string Show(JToken t)
        {
            if (t == null) return "(missing)";
            var s = t.ToString(Formatting.None);
            return s.Length > 120 ? s.Substring(0, 117) + "..." : s;
        }

        static void Walk(JToken e, JToken a, string path, List<string> o, int max)
        {
            if (o.Count >= max) return;
            if (IsNullish(e) && IsNullish(a)) return;
            if (IsNullish(e) || IsNullish(a))
            {
                o.Add($"{path}: expected {Show(e)}, got {Show(a)}");
                return;
            }
            bool en = e.Type == JTokenType.Integer || e.Type == JTokenType.Float;
            bool an = a.Type == JTokenType.Integer || a.Type == JTokenType.Float;
            if (en && an)
            {
                double x = (double)e;
                double y = (double)a;
                if (!(x == y || (double.IsNaN(x) && double.IsNaN(y)))) o.Add($"{path}: expected {x:R}, got {y:R} (diff {y - x:R})");
                return;
            }
            if (e.Type != a.Type)
            {
                o.Add($"{path}: expected {e.Type} {Show(e)}, got {a.Type} {Show(a)}");
                return;
            }
            switch (e)
            {
                case JObject eo:
                {
                    var ao = (JObject)a;
                    foreach (var p in eo.Properties()) Walk(p.Value, ao[p.Name], $"{path}.{p.Name}", o, max);
                    foreach (var p in ao.Properties())
                        if (!eo.ContainsKey(p.Name) && !IsNullish(p.Value)) o.Add($"{path}.{p.Name}: not in the TypeScript output, got {Show(p.Value)}");
                    return;
                }
                case JArray ea:
                {
                    var aa = (JArray)a;
                    if (ea.Count != aa.Count) o.Add($"{path}: expected {ea.Count} items, got {aa.Count}");
                    for (int i = 0; i < Math.Min(ea.Count, aa.Count); i++) Walk(ea[i], aa[i], $"{path}[{i}]", o, max);
                    return;
                }
                default:
                    if (!JToken.DeepEquals(e, a)) o.Add($"{path}: expected {Show(e)}, got {Show(a)}");
                    return;
            }
        }

        /// <summary>The keys of a JSON object, in the order it lists them.</summary>
        public static List<string> Keys(JToken obj)
        {
            var o = new List<string>();
            foreach (var p in ((JObject)obj).Properties()) o.Add(p.Name);
            return o;
        }

        public static Vec2 V2(JToken t) => new Vec2((double)t["x"], (double)t["z"]);

        public static List<Vec2> Path2(JToken t)
        {
            var o = new List<Vec2>();
            foreach (var p in (JArray)t) o.Add(V2(p));
            return o;
        }
    }
}
