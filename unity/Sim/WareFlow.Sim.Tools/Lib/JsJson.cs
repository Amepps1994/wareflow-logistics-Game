using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WareFlow.Sim.Tools
{
    /// <summary>
    /// JSON as the original scripts write it with JSON.stringify: numbers as JavaScript prints them (686, not 686.0),
    /// strings escaped as JSON.stringify escapes them, nulls kept, and (for the trace) a canonical form with each object's
    /// keys in order and its null members dropped, the same text the TypeScript dump (Dump/trace-dump.ts) hashes.
    /// </summary>
    public static class JsJson
    {
        static readonly JsonSerializer serializer = JsonSerializer.Create(Json.Settings);

        /// <summary>A C# value as the JSON the TypeScript side writes for it (the game's own serializer settings).</summary>
        public static JToken From(object value) => value == null ? JValue.CreateNull() : value is JToken t ? t : JToken.FromObject(value, serializer);

        /// <summary>`JSON.stringify(s)` for a string.</summary>
        public static string Str(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else if (char.IsHighSurrogate(c) && (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else if (char.IsLowSurrogate(c) && (i == 0 || !char.IsHighSurrogate(s[i - 1]))) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        static bool IsNullish(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null || t.Type == JTokenType.Undefined) return true;
            if (t.Type == JTokenType.String && ((JValue)t).Value == null) return true;
            if (t.Type == JTokenType.Float)
            {
                double d = (double)t;
                return double.IsNaN(d) || double.IsInfinity(d);
            }
            return false;
        }

        static string Num(JToken t)
        {
            if (t.Type == JTokenType.Integer)
            {
                var v = ((JValue)t).Value;
                return v is System.Numerics.BigInteger b ? b.ToString(CultureInfo.InvariantCulture) : Js.S((double)Convert.ToInt64(v, CultureInfo.InvariantCulture));
            }
            double d = (double)t;
            return double.IsNaN(d) || double.IsInfinity(d) ? "null" : Js.S(d);
        }

        /// <summary>The canonical text of a JSON value: keys in order, null members dropped, numbers as JavaScript prints them.</summary>
        public static string Canon(JToken t)
        {
            var sb = new StringBuilder();
            Canon(t, sb, false);
            return sb.ToString();
        }

        /// <summary>JSON with every object's keys in order and null members kept (as the suite's digest writes it).</summary>
        public static string Sorted(JToken t)
        {
            var sb = new StringBuilder();
            Canon(t, sb, true);
            return sb.ToString();
        }

        static void Canon(JToken t, StringBuilder sb, bool keepNull)
        {
            if (IsNullish(t))
            {
                sb.Append("null");
                return;
            }
            switch (t.Type)
            {
                case JTokenType.Integer:
                case JTokenType.Float:
                    sb.Append(Num(t));
                    return;
                case JTokenType.Boolean:
                    sb.Append((bool)t ? "true" : "false");
                    return;
                case JTokenType.String:
                    sb.Append(Str((string)t));
                    return;
                case JTokenType.Array:
                {
                    sb.Append('[');
                    bool first = true;
                    foreach (var x in (JArray)t)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Canon(x, sb, keepNull);
                    }
                    sb.Append(']');
                    return;
                }
                case JTokenType.Object:
                {
                    var keys = new List<string>();
                    var o = (JObject)t;
                    foreach (var p in o.Properties()) if (p.Value.Type != JTokenType.Undefined && (keepNull || !IsNullish(p.Value))) keys.Add(p.Name);
                    keys.Sort(string.CompareOrdinal);
                    sb.Append('{');
                    for (int i = 0; i < keys.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(Str(keys[i])).Append(':');
                        Canon(o[keys[i]], sb, keepNull);
                    }
                    sb.Append('}');
                    return;
                }
                default:
                    sb.Append(Str(t.ToString()));
                    return;
            }
        }

        /// <summary>SHA-256 of the text's UTF-8, its first 16 hex digits (as the dump's `hash`).</summary>
        public static string Hash(string text)
        {
            var h = SHA256.HashData(Encoding.UTF8.GetBytes(text));
            var sb = new StringBuilder(16);
            for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        /// <summary>`JSON.stringify(value)` (indent 0) or `JSON.stringify(value, null, indent)`.</summary>
        public static string Stringify(object value, int indent = 0)
        {
            var sb = new StringBuilder();
            Write(From(value), sb, indent, 0);
            return sb.ToString();
        }

        static void Newline(StringBuilder sb, int indent, int depth)
        {
            if (indent <= 0) return;
            sb.Append('\n').Append(' ', indent * depth);
        }

        static void Write(JToken t, StringBuilder sb, int indent, int depth)
        {
            if (t == null || t.Type == JTokenType.Null || t.Type == JTokenType.Undefined || (t.Type == JTokenType.String && ((JValue)t).Value == null))
            {
                sb.Append("null");
                return;
            }
            switch (t.Type)
            {
                case JTokenType.Integer:
                case JTokenType.Float:
                    sb.Append(Num(t));
                    return;
                case JTokenType.Boolean:
                    sb.Append((bool)t ? "true" : "false");
                    return;
                case JTokenType.String:
                    sb.Append(Str((string)t));
                    return;
                case JTokenType.Array:
                {
                    var a = (JArray)t;
                    if (a.Count == 0)
                    {
                        sb.Append("[]");
                        return;
                    }
                    sb.Append('[');
                    for (int i = 0; i < a.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        Newline(sb, indent, depth + 1);
                        Write(a[i], sb, indent, depth + 1);
                    }
                    Newline(sb, indent, depth);
                    sb.Append(']');
                    return;
                }
                case JTokenType.Object:
                {
                    var o = (JObject)t;
                    bool any = false;
                    sb.Append('{');
                    foreach (var p in o.Properties())
                    {
                        if (p.Value.Type == JTokenType.Undefined) continue;
                        if (any) sb.Append(',');
                        any = true;
                        Newline(sb, indent, depth + 1);
                        sb.Append(Str(p.Name)).Append(indent > 0 ? ": " : ":");
                        Write(p.Value, sb, indent, depth + 1);
                    }
                    if (any) Newline(sb, indent, depth);
                    sb.Append('}');
                    return;
                }
                default:
                    sb.Append(Str(t.ToString()));
                    return;
            }
        }

        /// <summary>Parse JSON text keeping numbers as doubles (as the game's own loader does).</summary>
        public static JToken Parse(string text)
        {
            using var reader = new JsonTextReader(new System.IO.StringReader(text)) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None };
            return JToken.ReadFrom(reader);
        }
    }
}
