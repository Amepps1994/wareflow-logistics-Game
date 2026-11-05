using System;
using System.Globalization;
using System.Net.Http;
using System.Threading.Tasks;

namespace WareFlow.Game
{
    /// <summary>
    /// Whether a newer WareFlow is out (the GitHub copy's update check, Andrew's choice for the Unity game): once per launch
    /// the game reads the latest.yml that every release on the public download repo carries, and when its version is newer
    /// than this one the HUD says so, with a button that opens the release page. Nothing is downloaded or installed; the
    /// player runs the new installer, and the saves carry over. A check that failed (offline at launch) is made again the
    /// next time it is asked for. The player's "Check for updates" setting (<c>updateCheck</c>, on unless turned off) is
    /// honoured by the caller.
    /// </summary>
    public static class UpdateCheck
    {
        /// <summary>Where releases are published, one per v* tag (as the original desktop app's updater).</summary>
        public const string RELEASES = "https://github.com/Amepps1994/wareflow-releases/releases";
        const string FEED = RELEASES + "/latest/download/latest.yml";

        /// <summary>A newer release: its version and its page.</summary>
        public sealed class Found
        {
            public string version;
            public string url;
        }

        static Task<Found> pending;

        /// <summary>Start the check (once; again only after a failed one) for this copy's version.</summary>
        public static void Start(string current)
        {
            if (pending != null && !pending.IsFaulted && !pending.IsCanceled) return;
            pending = Task.Run(() => Check(current));
        }

        /// <summary>The newer release, once the check has found one; null while it runs, when it failed or when this copy is up to date.</summary>
        public static Found Result => pending != null && pending.Status == TaskStatus.RanToCompletion ? pending.Result : null;

        static async Task<Found> Check(string current)
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("WareFlow-Game");
                string yml = await http.GetStringAsync(FEED).ConfigureAwait(false);
                string v = VersionOf(yml);
                if (v == null || !Newer(v, current)) return null;
                return new Found { version = v, url = $"{RELEASES}/tag/v{v}" };
            }
        }

        /// <summary>The <c>version:</c> line of an electron-builder latest.yml (quotes and a leading v dropped).</summary>
        public static string VersionOf(string yml)
        {
            if (yml == null) return null;
            foreach (var raw in yml.Split('\n'))
            {
                var line = raw.Trim();
                if (!line.StartsWith("version:", StringComparison.Ordinal)) continue;
                var v = line.Substring("version:".Length).Trim().Trim('\'', '"');
                if (v.StartsWith("v", StringComparison.Ordinal)) v = v.Substring(1);
                return v.Length > 0 ? v : null;
            }
            return null;
        }

        /// <summary>
        /// Whether version a is newer than b, by major, minor and patch; a pre-release (2.1.0-beta.1) is older than its
        /// release, and two pre-releases of one version count as equal.
        /// </summary>
        public static bool Newer(string a, string b)
        {
            var (na, pa) = Parse(a);
            var (nb, pb) = Parse(b);
            for (int i = 0; i < 3; i++)
                if (na[i] != nb[i]) return na[i] > nb[i];
            return !pa && pb;
        }

        static (int[] n, bool pre) Parse(string v)
        {
            v = (v ?? "").Trim();
            if (v.StartsWith("v", StringComparison.Ordinal)) v = v.Substring(1);
            int dash = v.IndexOfAny(new[] { '-', '+' });
            bool pre = dash >= 0 && v[dash] == '-';
            if (dash >= 0) v = v.Substring(0, dash);
            var parts = v.Split('.');
            var n = new int[3];
            for (int i = 0; i < 3 && i < parts.Length; i++)
                int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i]);
            return (n, pre);
        }

        /// <summary>What the HUD says about a newer release (the original's wording for the portable copy).</summary>
        public static string Text(Found u, string current) => $"WareFlow {u.version} is out. You have {current}; your saves carry over.";
    }
}
