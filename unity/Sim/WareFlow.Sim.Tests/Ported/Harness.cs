using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>
    /// What tests/harness.ts's <c>harness()</c> returns (its <c>Harness</c> interface): a fresh simulation, the player's
    /// commands on it, its state, layout and a context, and <see cref="Run"/> to play it on for a while. Made by
    /// <see cref="Harness.Create(bool, int?, string)"/>.
    /// </summary>
    public sealed class SimHarness
    {
        public readonly Simulation sim;
        /// <summary>The original's <c>createCommands(sim)</c>: every call reads the simulation's current state.</summary>
        public readonly GameCommands cmd;

        public SimHarness(Simulation sim)
        {
            this.sim = sim;
            cmd = new GameCommands(sim);
        }

        /// <summary>The simulation's state (a fresh read each time, as the original's getter is).</summary>
        public GameState s => sim.state;

        /// <summary><c>getLayout(sim.state)</c>.</summary>
        public SiteLayout L() => Site.GetLayout(sim.state);

        /// <summary><c>makeContext(sim.state, sim.effects, TICK)</c>: effects go to the simulation's own list.</summary>
        public SimContext Ctx() => SimContext.Make(sim.state, sim.effects, TICK);

        /// <summary>
        /// Run up to <paramref name="seconds"/> of sim time (Math.round(seconds / TICK) ticks, the effects drained every 60
        /// ticks counted from this call); stops early, returning true, once <paramref name="until"/> holds after a tick.
        /// Without a condition it returns true; with one, whether it holds at the end.
        /// </summary>
        public bool Run(double seconds, Func<bool> until = null)
        {
            double n = JsMath.Round(seconds / TICK);
            for (int i = 0; i < n; i++)
            {
                sim.Tick();
                if (i % 60 == 0) sim.DrainEffects();
                if (until != null && until()) return true;
            }
            return until == null || until();
        }
    }

    /// <summary>
    /// The shared helpers of the TypeScript unit tests (tests/harness.ts): build a fresh simulation, run it for a while
    /// (optionally until a condition holds) and reach into its state. <c>harness(opts)</c> is <see cref="Create(bool, int?, string)"/>
    /// (a member cannot share its class's name); the rest keep their names: <see cref="ClassicUnit"/>, <see cref="Quiet"/>,
    /// <see cref="AutoResolve"/>, <see cref="FillRacks"/> and <see cref="Fingerprint(object)"/>. Ported/HarnessTests.cs checks
    /// them against the TypeScript helpers (Fixtures/harness-ts.json.gz, made by Dump/harness-dump.ts).
    /// </summary>
    public static class Harness
    {
        /// <summary>The seed every harness plays unless told otherwise.</summary>
        public const int SEED = 20481;

        /// <summary>
        /// <c>harness({ tutorial, seed, start })</c>: a new game, by default the classic building (start "classic") with no
        /// tutorial and seed 20481; start "unit" opens a new career's small unit. Name the options you set, as the original's
        /// object literal does: <c>Harness.Create(start: "unit")</c>, <c>Harness.Create(tutorial: true, seed: 11)</c>.
        /// </summary>
        public static SimHarness Create(bool tutorial = false, int? seed = null, string start = null)
        {
            if (start != null && start != "unit" && start != "classic") throw new ArgumentException($"no start called {start} (unit or classic)", nameof(start));
            return Create(new NewGameOptions { tutorial = tutorial, seed = seed, unit = start == "unit" });
        }

        /// <summary><c>harness(opts)</c> with the options as the C# game takes them (a missing seed is 20481).</summary>
        public static SimHarness Create(NewGameOptions opts)
        {
            var o = new NewGameOptions { tutorial = opts.tutorial, seed = opts.seed ?? SEED, unit = opts.unit };
            return new SimHarness(new Simulation(InitialState.CreateInitialState(o)));
        }

        /// <summary>The small unit as the classic building (createInitialState.toClassicUnit), for the tests of that building.</summary>
        public static GameState ClassicUnit(GameState s) => InitialState.ToClassicUnit(s);

        /// <summary>No random events, no new bookings from the clients and no new offers, so a test only sees what it sets up.</summary>
        public static void Quiet(GameState s)
        {
            s.scheduler.nextEventAt = 1e12;
            s.contracts.nextOfferAt = 1e12;
            foreach (var c in s.contracts.active.Values)
            {
                c.nextInAt = 1e12;
                c.nextOutAt = 1e12;
            }
        }

        /// <summary>Resolve open decision events with their default option right away.</summary>
        public static void AutoResolve(SimHarness h)
        {
            // for (const ev of h.s.events): the list as it was, read by index while it grows or shrinks
            var events = h.s.events;
            for (int i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                if (!ev.resolved) h.cmd.ResolveEvent(ev.id, ev.defaultOption);
            }
        }

        /// <summary>Put a pallet of <paramref name="sku"/> into every free general rack slot (and return them).</summary>
        public static List<Pallet> FillRacks(SimHarness h, string sku = "BX-M")
        {
            var o = new List<Pallet>();
            var L = h.L();
            foreach (var id in L.rackSlotIds)
            {
                var def = L.slots[id];
                var st = h.s.slots[id];
                if (def.zone != SlotZone.general || !string.IsNullOrEmpty(st.palletId) || !string.IsNullOrEmpty(st.reservedBy)) continue;
                var p = Factories.CreatePallet(h.s, sku, new PalletInSlot(id));
                st.palletId = p.id;
                o.Add(p);
            }
            return o;
        }

        /// <summary>
        /// A compact fingerprint of the state for determinism checks: <c>JSON.stringify(s)</c> of the state as the game's
        /// JSON writes it (see <see cref="Stringify"/>), so the same state always gives the same string and any value that
        /// differs shows. Compare it with other fingerprints made here: it is not the TypeScript game's own string for the
        /// same state, which keeps the key order its objects were built in and writes optional members as null where the
        /// C# state, in declaration order, leaves them out. Takes a state, any value the game's JSON writes, or a JToken
        /// (such as <see cref="Spread"/> makes).
        /// </summary>
        public static string Fingerprint(object s) => Stringify(s);

        /// <summary>
        /// <c>{ ...value, key: replacement, ... }</c>: the value as a JSON object with those members replaced where they stand
        /// (or added at the end), for <c>fingerprint({ ...s, traffic: emptyTraffic() })</c>. The value itself is untouched.
        /// </summary>
        public static JObject Spread(object value, params (string key, object replacement)[] members)
        {
            var o = (JObject)ToToken(value);
            foreach (var (key, replacement) in members) o[key] = ToToken(replacement);
            return o;
        }

        /// <summary><c>{ ...value, key: replacement }</c> (see the overload with several members).</summary>
        public static JObject Spread(object value, string key, object replacement) => Spread(value, (key, replacement));

        static readonly JsonSerializer serializer = JsonSerializer.Create(Json.Settings);

        /// <summary>A value as the JSON the game writes for it (a copy when it is a JToken already).</summary>
        static JToken ToToken(object value)
        {
            if (value == null) return JValue.CreateNull();
            if (value is JToken t) return t.DeepClone();
            return JToken.FromObject(value, serializer);
        }

        /// <summary>
        /// <c>JSON.stringify(value)</c> as V8 writes it: no spaces, numbers as JavaScript prints them (shortest round trip,
        /// whole numbers without a point, exponents past 1e21), NaN and the infinities as null, strings escaped as
        /// JSON.stringify escapes them, and each object's integer-like keys first in ascending order, then the rest as
        /// they were added (the order a JavaScript object keeps).
        /// </summary>
        public static string Stringify(object value)
        {
            var sb = new StringBuilder();
            Write(value is JToken t ? t : ToToken(value), sb);
            return sb.ToString();
        }

        static void Write(JToken t, StringBuilder sb)
        {
            switch (t.Type)
            {
                case JTokenType.Object:
                {
                    sb.Append('{');
                    bool first = true;
                    foreach (var p in OrderedProperties((JObject)t))
                    {
                        if (p.Value.Type == JTokenType.Undefined) continue;
                        if (!first) sb.Append(',');
                        first = false;
                        Quote(p.Name, sb);
                        sb.Append(':');
                        Write(p.Value, sb);
                    }
                    sb.Append('}');
                    return;
                }
                case JTokenType.Array:
                {
                    sb.Append('[');
                    bool first = true;
                    foreach (var x in (JArray)t)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        if (x.Type == JTokenType.Undefined) sb.Append("null");
                        else Write(x, sb);
                    }
                    sb.Append(']');
                    return;
                }
                case JTokenType.Integer:
                case JTokenType.Float:
                {
                    double d = Convert.ToDouble(((JValue)t).Value, CultureInfo.InvariantCulture);
                    sb.Append(Js.Finite(d) ? Js.S(d) : "null");
                    return;
                }
                case JTokenType.Boolean:
                    sb.Append((bool)t ? "true" : "false");
                    return;
                case JTokenType.String:
                    Quote((string)t, sb);
                    return;
                case JTokenType.Null:
                case JTokenType.Undefined:
                    sb.Append("null");
                    return;
                default:
                    Quote(Convert.ToString(((JValue)t).Value, CultureInfo.InvariantCulture), sb);
                    return;
            }
        }

        /// <summary>A JavaScript object's own keys in the order it walks them: array indices ascending, then the rest in order.</summary>
        static IEnumerable<JProperty> OrderedProperties(JObject o)
        {
            List<(uint index, JProperty p)> indices = null;
            foreach (var p in o.Properties())
            {
                if (!IsArrayIndex(p.Name, out uint k)) continue;
                (indices ??= new List<(uint, JProperty)>()).Add((k, p));
            }
            if (indices == null)
            {
                foreach (var p in o.Properties()) yield return p;
                yield break;
            }
            indices.Sort((a, b) => a.index.CompareTo(b.index));
            foreach (var (_, p) in indices) yield return p;
            foreach (var p in o.Properties())
                if (!IsArrayIndex(p.Name, out _)) yield return p;
        }

        /// <summary>A canonical array index ("0", "17"; not "017" or "-1"), below 2^32 - 1.</summary>
        static bool IsArrayIndex(string key, out uint index)
        {
            index = 0;
            if (key.Length == 0 || key.Length > 10 || (key.Length > 1 && key[0] == '0')) return false;
            ulong v = 0;
            foreach (char c in key)
            {
                if (c < '0' || c > '9') return false;
                v = v * 10 + (ulong)(c - '0');
            }
            if (v >= 4294967295UL) return false;
            index = (uint)v;
            return true;
        }

        /// <summary>JSON.stringify's QuoteJSONString: the short escapes, other controls and lone surrogates as \u00xx (lower case).</summary>
        static void Quote(string str, StringBuilder sb)
        {
            sb.Append('"');
            for (int i = 0; i < str.Length; i++)
            {
                char c = str[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); continue;
                    case '\\': sb.Append("\\\\"); continue;
                    case '\b': sb.Append("\\b"); continue;
                    case '\f': sb.Append("\\f"); continue;
                    case '\n': sb.Append("\\n"); continue;
                    case '\r': sb.Append("\\r"); continue;
                    case '\t': sb.Append("\\t"); continue;
                }
                if (c < 0x20)
                {
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    continue;
                }
                if (char.IsHighSurrogate(c) && i + 1 < str.Length && char.IsLowSurrogate(str[i + 1]))
                {
                    sb.Append(c).Append(str[i + 1]);
                    i++;
                    continue;
                }
                if (char.IsSurrogate(c))
                {
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    continue;
                }
                sb.Append(c);
            }
            sb.Append('"');
        }
    }
}
