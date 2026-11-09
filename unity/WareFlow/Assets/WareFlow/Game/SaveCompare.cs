using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>A point of the save check's career and what is done to reach it (SaveCompare.Reach).</summary>
    public sealed class SaveCheckPoint
    {
        public string name;
        /// <summary>Open Riverside first (the debug commands' level-up and cash pay for it, as in the leak check); the site on screen stays.</summary>
        public bool openRiverside;
        /// <summary>Put this site on screen first (null: the one there stays).</summary>
        public string show;
        /// <summary>Then run on so many ticks (10,800 are an hour on the site clock).</summary>
        public int ticks;
        /// <summary>The day the site clock must have reached by then (0: any).</summary>
        public int day;
    }

    /// <summary>One point's saves: the career as played, saved; read back and saved; read back and saved again.</summary>
    public sealed class SaveRoundTrip
    {
        public string first, reloaded, again;
        /// <summary>References to things no longer on the site that the first reload dropped (allowed: loading tidies them).</summary>
        public int dropped;
        /// <summary>Where the first reload changed the career otherwise, and where the second changed it at all (none: it matched).</summary>
        public List<string> reload = new List<string>(), secondReload = new List<string>();
        public bool Ok => reload.Count == 0 && secondReload.Count == 0;
    }

    /// <summary>
    /// The save check's comparison (SaveCheck, -wareflowSaveCheck), with no Unity in it so the tests take it as it is
    /// (SaveCompareTests): two saves are the same career when their texts, parsed as SaveSystem parses a save and written
    /// again compactly, are the same but for the moment each was written (savedAt). It is the written text that is
    /// compared, so a number a rounding apart, a whole number written as a decimal, a null against a missing member and
    /// members in another order all count. The first save of a running game may differ from what loading gives back only
    /// where loading drops a reference to a truck, pallet, job, order, forklift or member of staff no longer on the site
    /// (SaveSystem's DropStaleReferences: what a running game keeps but never uses again); AsLoaded allows exactly that.
    /// Also the career the check plays and the points it stops at, shared by the player's check and the tests.
    /// </summary>
    public static class SaveCompare
    {
        public const int SEED = 20481;
        /// <summary>The paths Differences lists at most.</summary>
        public const int MAX_DIFFERENCES = 20;

        /// <summary>
        /// Where the check stops, in order: an hour in with one site; Riverside opened; the afternoon rush at 15:00 (6 h after
        /// 09:00 in all); Riverside on screen; and just past the first midnight (00:11 on day 2), with the day closed.
        /// </summary>
        public static readonly SaveCheckPoint[] POINTS =
        {
            new SaveCheckPoint { name = "09:00, one site", ticks = 10800 },
            new SaveCheckPoint { name = "Riverside opened", openRiverside = true, ticks = 1800 },
            new SaveCheckPoint { name = "15:00, the afternoon rush", ticks = 62970 },
            new SaveCheckPoint { name = "Riverside on screen", show = Sites.Riverside, ticks = 300 },
            new SaveCheckPoint { name = "just past midnight", ticks = 99000, day = 2 },
        };

        /// <summary>The check's career as GameRunner starts it for the check (a new game without the title screen, unit = true): a new career's parcel hub from SEED.</summary>
        public static Network NewCareer() =>
            new Network(new[] { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = SEED, unit = true }) });

        /// <summary>
        /// Bring the career to a point: Riverside opened, a site put on screen, then the clock run on. `fastForward` and `show`
        /// are the game's own (GameRunner.FastForward, SwitchSite) in the player and plain network calls in the tests. Null
        /// when it got there, or why not.
        /// </summary>
        public static string Reach(SaveCheckPoint p, Network net, GameCommands commands, Action<int> fastForward, Func<string, bool> show)
        {
            if (p.openRiverside)
            {
                var r = commands.Debug.LevelUp();
                if (!r.ok) return $"the level-up was refused: {r.message}";
                r = commands.Debug.AddCash(60000);
                if (!r.ok) return $"the cash was refused: {r.message}";
                // the level-up lands when the progression next looks (every 30 ticks)
                fastForward(30);
                var o = net.OpenSite(Sites.Riverside);
                if (!o.ok) return $"Riverside could not be opened: {o.message}";
            }
            if (p.show != null && !show(p.show)) return $"the view could not switch to {p.show}";
            fastForward(p.ticks);
            int day = net.Active.state.day;
            if (p.day > 0 && day < p.day) return $"the clock is on day {day}, not day {p.day}";
            return null;
        }

        /// <summary>
        /// Save the career, read it back, save it, read it back and save it again (`save` writes it through its slot and gives
        /// the file's text; `reload` puts what the slot holds on screen): the first reload may change only what loading
        /// tidies (AsLoaded), the second nothing at all.
        /// </summary>
        public static SaveRoundTrip RoundTrip(Func<string> save, Action reload)
        {
            var r = new SaveRoundTrip();
            r.first = save();
            reload();
            r.reloaded = save();
            reload();
            r.again = save();
            r.reload = Differences(AsLoaded(r.first, r.reloaded, out r.dropped), r.reloaded);
            r.secondReload = Differences(r.reloaded, r.again);
            return r;
        }

        /// <summary>Two saves' texts are the same career (the same text but for savedAt); false for text that is not JSON.</summary>
        public static bool Same(string a, string b)
        {
            try
            {
                return string.Equals(Canonical(a), Canonical(b), StringComparison.Ordinal);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <summary>Where two saves differ (savedAt left out), as paths with the two values, at most `max`; empty exactly when Same.</summary>
        public static List<string> Differences(string expected, string actual, int max = MAX_DIFFERENCES)
        {
            var o = new List<string>();
            JToken e, a;
            try
            {
                e = WithoutSavedAt(Parse(expected));
            }
            catch (JsonException x)
            {
                o.Add($"$: the first is not a save's text ({x.Message})");
                return o;
            }
            try
            {
                a = WithoutSavedAt(Parse(actual));
            }
            catch (JsonException x)
            {
                o.Add($"$: the second is not a save's text ({x.Message})");
                return o;
            }
            if (string.Equals(e.ToString(Formatting.None), a.ToString(Formatting.None), StringComparison.Ordinal)) return o;
            Walk(e, a, "$", o, Math.Max(1, max));
            if (o.Count == 0) o.Add("$: the texts differ, though no value does");
            return o;
        }

        /// <summary>
        /// The first save of a running game (`first`) with each reference to a truck, pallet, job, order, forklift or member
        /// of staff that is no longer on its site dropped where loading dropped it in `loaded` (a single one nulled or left
        /// out, a list without it), and nothing else touched; savedAt left out. `dropped` counts them. Text that is not a
        /// save comes back as it is, for Differences to say so.
        /// </summary>
        public static string AsLoaded(string first, string loaded, out int dropped)
        {
            dropped = 0;
            JToken a, b;
            try
            {
                a = Parse(first);
                b = Parse(loaded);
            }
            catch (JsonException)
            {
                return first;
            }
            if (!(a is JObject fa) || !(b is JObject lb)) return first;
            if (fa["state"] is JObject s1 && lb["state"] is JObject s2) dropped += Drop(s1, s2, Ids(s1));
            if (fa["others"] is JArray o1 && lb["others"] is JArray o2)
                for (int i = 0; i < Math.Min(o1.Count, o2.Count); i++)
                    if (o1[i] is JObject x && o2[i] is JObject y) dropped += Drop(x, y, Ids(x));
            fa.Remove("savedAt");
            return fa.ToString(Formatting.None);
        }

        // ------------------------------------------------------------------ the text

        /// <summary>A save's text parsed as SaveSystem.RestoreSave parses it: numbers as doubles, dates left as the text they were written as.</summary>
        static JToken Parse(string text)
        {
            using (var reader = new JsonTextReader(new StringReader(text ?? "")) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None })
            {
                var t = JToken.ReadFrom(reader);
                if (reader.Read()) throw new JsonReaderException("There is more text after the save.");
                return t;
            }
        }

        static JToken WithoutSavedAt(JToken t)
        {
            if (t is JObject o) o.Remove("savedAt");
            return t;
        }

        static string Canonical(string text) => WithoutSavedAt(Parse(text)).ToString(Formatting.None);

        static void Walk(JToken e, JToken a, string path, List<string> o, int max)
        {
            if (o.Count >= max) return;
            if (e.Type != a.Type)
            {
                o.Add($"{path}: {Show(e)} ({e.Type}), then {Show(a)} ({a.Type})");
                return;
            }
            if (e is JObject eo)
            {
                var ao = (JObject)a;
                bool sameMembers = eo.Count == ao.Count;
                foreach (var p in eo.Properties())
                {
                    var q = ao.Property(p.Name);
                    if (q == null)
                    {
                        sameMembers = false;
                        o.Add($"{path}.{p.Name}: {Show(p.Value)}, then missing");
                    }
                    else Walk(p.Value, q.Value, $"{path}.{p.Name}", o, max);
                    if (o.Count >= max) return;
                }
                foreach (var q in ao.Properties())
                {
                    if (eo.Property(q.Name) != null) continue;
                    sameMembers = false;
                    o.Add($"{path}.{q.Name}: missing, then {Show(q.Value)}");
                    if (o.Count >= max) return;
                }
                if (sameMembers && !SameOrder(eo, ao)) o.Add($"{path}: the same members in another order");
                return;
            }
            if (e is JArray ea)
            {
                var aa = (JArray)a;
                if (ea.Count != aa.Count) o.Add($"{path}: {ea.Count} items, then {aa.Count}");
                for (int i = 0; i < Math.Min(ea.Count, aa.Count) && o.Count < max; i++) Walk(ea[i], aa[i], $"{path}[{i}]", o, max);
                return;
            }
            // a value as written (JToken.DeepEquals takes two doubles a rounding apart for the same)
            string x = e.ToString(Formatting.None), y = a.ToString(Formatting.None);
            if (!string.Equals(x, y, StringComparison.Ordinal)) o.Add($"{path}: {Cut(x)}, then {Cut(y)}");
        }

        static bool SameOrder(JObject a, JObject b)
        {
            using (var x = a.Properties().GetEnumerator())
            using (var y = b.Properties().GetEnumerator())
            {
                while (x.MoveNext())
                    if (!y.MoveNext() || x.Current.Name != y.Current.Name) return false;
                return !y.MoveNext();
            }
        }

        static string Show(JToken t) => Cut(t.ToString(Formatting.None));

        static string Cut(string s) => s.Length > 100 ? s.Substring(0, 97) + "..." : s;

        // ------------------------------------------------------------------ what loading tidies

        /// <summary>The site's records whose ids a reference names.</summary>
        static readonly string[] ENTITY_MAPS = { "trucks", "pallets", "tasks", "shipments", "forklifts", "staff" };

        /// <summary>A reference to one of them as the game writes it (TRK-12, PAL-40, T-7, SHP-21, FL-01, ST-004; a slot's claim belt:PAL-40 or push:ST-004).</summary>
        static readonly Regex REFERENCE = new Regex(@"^(?:belt:|push:)?((?:TRK|PAL|SHP|FL|ST|T)-\d+)$", RegexOptions.CultureInvariant);

        /// <summary>The ids of what is on a site.</summary>
        static HashSet<string> Ids(JObject site)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var map in ENTITY_MAPS)
                if (site[map] is JObject o)
                    foreach (var p in o.Properties()) ids.Add(p.Name);
            return ids;
        }

        /// <summary>A reference to something no longer on the site.</summary>
        static bool Dangling(JToken v, HashSet<string> ids)
        {
            if (v == null || v.Type != JTokenType.String) return false;
            var m = REFERENCE.Match((string)v);
            return m.Success && !ids.Contains(m.Groups[1].Value);
        }

        /// <summary>Walk `a` (the first save) and `b` (loaded) together and drop from `a` each dangling reference `b` dropped; how many.</summary>
        static int Drop(JToken a, JToken b, HashSet<string> ids)
        {
            int n = 0;
            if (a is JObject ao && b is JObject bo)
            {
                foreach (var p in new List<JProperty>(ao.Properties()))
                {
                    var q = bo.Property(p.Name);
                    if (Dangling(p.Value, ids) && (q == null || q.Value.Type == JTokenType.Null))
                    {
                        // nulled where loading nulled it, left out where the member is not written when null
                        if (q == null) p.Remove();
                        else p.Value = JValue.CreateNull();
                        n++;
                    }
                    else if (q != null) n += Drop(p.Value, q.Value, ids);
                }
            }
            else if (a is JArray aa && b is JArray ba)
            {
                if (aa.Count == ba.Count)
                {
                    for (int i = 0; i < aa.Count; i++)
                    {
                        if (Dangling(aa[i], ids) && ba[i].Type == JTokenType.Null)
                        {
                            aa[i] = JValue.CreateNull();
                            n++;
                        }
                        else n += Drop(aa[i], ba[i], ids);
                    }
                }
                else if (aa.Count > ba.Count)
                {
                    // a list that lost its references to things gone, and nothing else
                    var kept = new JArray();
                    foreach (var x in aa)
                        if (!Dangling(x, ids)) kept.Add(x.DeepClone());
                    if (kept.Count < aa.Count && string.Equals(kept.ToString(Formatting.None), ba.ToString(Formatting.None), StringComparison.Ordinal))
                    {
                        n += aa.Count - kept.Count;
                        aa.RemoveAll();
                        foreach (var x in kept) aa.Add(x.DeepClone());
                    }
                }
            }
            return n;
        }
    }
}
