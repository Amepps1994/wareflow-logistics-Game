using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WareFlow.Game
{
    /// <summary>One count of the leak check (LeakCheck): what a rebuild of the world left behind.</summary>
    public sealed class LeakRow
    {
        /// <summary>The kind of rebuild ("door", "new game", "site"; "start" for the count before any) and its variant ("outbound", a site's id …).</summary>
        public string phase, state;
        public int round;
        /// <summary>The world was built again for this row (WorldView made a new static root).</summary>
        public bool rebuilt;
        /// <summary>The world's own meshes alive (OwnedMesh.Live) and every mesh loaded; the materials, textures and game objects.</summary>
        public int owned, meshes, materials, textures, objects;
        public double totalMb, managedMb;
        public string site, clock;

        // what CheckReport.Judge makes of it
        /// <summary>The first rebuild of the same kind, which this one is held to (null for that first one and for "start").</summary>
        public LeakRow reference;
        public bool ok = true;
        public string note;
    }

    /// <summary>
    /// The arithmetic and the CSV of the player's checks (BenchRun, LeakCheck), with no Unity in it, so the tests take
    /// it as it is (CheckReportTests): the frame times' percentiles, the leak check's verdict and its tolerance, and
    /// the CSV text.
    /// </summary>
    public static class CheckReport
    {
        /// <summary>How far a mesh count may be from where the first rebuild of its kind left it: 2 % of that (rounded up), and at least 4.</summary>
        public static int Tolerance(int reference) => Math.Max(4, (reference * 2 + 99) / 100);

        /// <summary>
        /// Hold each count to the first rebuild of its kind (a door turned outbound, a door turned back, a new game, a
        /// switch to each site): the first rebuild may fill caches that outlive any one world (the wheels, the liveries);
        /// after it both mesh counts should come back. The "start" count, before any rebuild, is kept and not judged. A
        /// step that did not rebuild the world fails, as it tested nothing. Sets each row's reference, ok and note; true
        /// when every row is ok.
        /// </summary>
        public static bool Judge(IList<LeakRow> rows)
        {
            bool all = true;
            var first = new Dictionary<string, LeakRow>();
            foreach (var x in rows)
            {
                x.reference = null;
                x.note = null;
                x.ok = true;
                if (x.phase == "start") continue;
                if (!x.rebuilt)
                {
                    x.ok = false;
                    x.note = "the world was not rebuilt";
                    all = false;
                    continue;
                }
                string key = x.phase + "/" + x.state;
                if (!first.TryGetValue(key, out var r))
                {
                    first[key] = x;
                    x.note = "first of its kind";
                    continue;
                }
                x.reference = r;
                bool owned = Math.Abs(x.owned - r.owned) <= Tolerance(r.owned);
                bool meshes = Math.Abs(x.meshes - r.meshes) <= Tolerance(r.meshes);
                if (owned && meshes) continue;
                x.ok = false;
                all = false;
                var why = new List<string>();
                if (!owned) why.Add($"world meshes {Signed(x.owned - r.owned)}");
                if (!meshes) why.Add($"meshes in all {Signed(x.meshes - r.meshes)}");
                x.note = string.Join(", ", why) + " since the first of its kind";
            }
            return all;
        }

        static string Signed(int d) => d.ToString("+0;-0;0", CultureInfo.InvariantCulture);

        /// <summary>The nearest-rank percentile `q` (0..1) of the first `n` values of `sorted` (ascending); NaN for none.</summary>
        public static double Percentile(double[] sorted, int n, double q)
        {
            if (n <= 0) return double.NaN;
            int i = (int)Math.Ceiling(q * n) - 1;
            return sorted[Math.Max(0, Math.Min(n - 1, i))];
        }

        /// <summary>A CSV field: quoted when it holds a comma, a quote or a line break.</summary>
        public static string Field(string s)
        {
            if (s == null) return "";
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>A number for a CSV, with a point for the decimals whatever the computer's language; empty for NaN.</summary>
        public static string Number(double v, int digits) => double.IsNaN(v) ? "" : v.ToString("F" + digits, CultureInfo.InvariantCulture);

        static string Int(int v) => v.ToString(CultureInfo.InvariantCulture);

        public static readonly string[] LEAK_COLUMNS =
        {
            "step", "phase", "state", "round", "rebuilt", "owned_meshes", "meshes", "materials", "textures", "game_objects", "total_used_mb", "gc_used_mb",
            "ref_owned_meshes", "ref_meshes", "tolerance_owned", "tolerance_meshes", "ok", "note", "site", "site_clock",
        };

        /// <summary>The leak check's CSV: a header, then a row per count, as Judge left them.</summary>
        public static string LeakCsv(IList<LeakRow> rows)
        {
            var csv = new StringBuilder();
            csv.Append(string.Join(",", LEAK_COLUMNS)).Append('\n');
            for (int i = 0; i < rows.Count; i++)
            {
                var x = rows[i];
                var r = x.reference;
                csv.Append(string.Join(",", new[]
                {
                    Int(i + 1), Field(x.phase), Field(x.state), Int(x.round), x.rebuilt ? "1" : "0",
                    Int(x.owned), Int(x.meshes), Int(x.materials), Int(x.textures), Int(x.objects),
                    Number(x.totalMb, 1), Number(x.managedMb, 1),
                    r != null ? Int(r.owned) : "", r != null ? Int(r.meshes) : "",
                    r != null ? Int(Tolerance(r.owned)) : "", r != null ? Int(Tolerance(r.meshes)) : "",
                    x.ok ? "1" : "0", Field(x.note), Field(x.site), Field(x.clock),
                })).Append('\n');
            }
            return csv.ToString();
        }
    }
}
