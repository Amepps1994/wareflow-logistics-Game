using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>
    /// The challenges' best results on this computer (challenges.json beside the saves, as the profile is): each
    /// challenge's most stars and its best figure. Stars only ever go up. The total opens the harder challenges
    /// (Config/Challenges unlock). Read once, written on every new best; a file that cannot be read counts as none.
    /// </summary>
    public static class ChallengeStore
    {
        public sealed class Best
        {
            public int stars;
            public double best;
        }

        static Dictionary<string, Best> results;

        static string FilePath => Path.Combine(GameRunner.SaveDir, "challenges.json");

        static Dictionary<string, Best> All()
        {
            if (results != null) return results;
            results = new Dictionary<string, Best>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var p in JObject.Parse(File.ReadAllText(FilePath)).Properties())
                        if (p.Value is JObject o) results[p.Name] = new Best { stars = Math.Max(0, Math.Min(3, (int?)o["stars"] ?? 0)), best = (double?)o["best"] ?? 0 };
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: the challenges' results could not be read ({e.Message}); starting afresh.");
                results = new Dictionary<string, Best>();
            }
            return results;
        }

        /// <summary>The best result of a challenge, or null before it has earned a star or been played to its end.</summary>
        public static Best Of(string id) => All().TryGetValue(id, out var b) ? b : null;

        /// <summary>Stars earned across every challenge.</summary>
        public static int TotalStars
        {
            get
            {
                int n = 0;
                foreach (var b in All().Values) n += b.stars;
                return n;
            }
        }

        /// <summary>Stars that every challenge together can give.</summary>
        public static int MaxStars => Challenges.ALL.Count * 3;

        /// <summary>A result: kept when it beats the one on record (more stars, or a better figure for the same stars).</summary>
        public static void Record(string id, int stars, double best)
        {
            var all = All();
            all.TryGetValue(id, out var was);
            if (was != null && was.stars >= stars && was.best >= best) return;
            all[id] = new Best { stars = Math.Max(stars, was?.stars ?? 0), best = Math.Max(best, was?.best ?? double.NegativeInfinity) };
            // a batch run (the screenshot tool, the checks) keeps it in memory unless it has a saves folder of its own
            if (Application.isBatchMode && !GameRunner.SaveDirOverridden) return;
            var o = new JObject();
            foreach (var kv in all) o[kv.Key] = new JObject { ["stars"] = kv.Value.stars, ["best"] = kv.Value.best };
            try
            {
                Directory.CreateDirectory(GameRunner.SaveDir);
                string why = SafeFile.WriteAtomic(FilePath, o.ToString(Newtonsoft.Json.Formatting.Indented), null);
                if (why != null) Debug.LogWarning($"WareFlow: the challenges' results could not be saved: {why}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: the challenges' results could not be saved: {e.Message}");
            }
        }

        /// <summary>Forget what was read (a new saves folder, the screenshot tool's).</summary>
        public static void Reload() => results = null;
    }
}
