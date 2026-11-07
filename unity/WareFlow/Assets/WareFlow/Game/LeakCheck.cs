using System;
using System.Collections.Generic;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using WareFlow.Sim;
using WareFlow.Sim.Commands;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>
    /// A leak check of a built player (backlog PERF-BENCH; the test and performance plan, section 4): with
    /// `-wareflowLeakCheck out.csv` on its command line the game builds its world again and again and counts what is
    /// left after each rebuild. It opens the classic three-dock building from a fixed seed (without the title screen,
    /// and never reading or writing a save), runs it on an hour and pauses it; then turns a door to Outbound and back
    /// ten times through the dock panel's own command, starts a new game five times (the title screen's Quick start,
    /// still unsaved, each from the same seed: the people's looks are cached by vest, skin and hair across games, so
    /// new staff would add meshes that are kept on purpose), opens Riverside in the last one (the debug panel's level-up and cash pay for it) and switches
    /// the view between the two sites twenty times. A few frames after each rebuild a row goes to the CSV: the world's
    /// own meshes alive (OwnedMesh.Live) and every mesh loaded (the debug panel's meshes row), the materials, textures
    /// and game objects, and the memory in use. It quits with 0 when, for each kind of rebuild, both mesh counts come
    /// back to where the first such rebuild left them, within a small tolerance (CheckReport.Judge), every step rebuilt
    /// the world and nothing logged an error or an exception; 1 otherwise. It always quits (a give-up timer).
    /// </summary>
    public sealed class LeakCheck : MonoBehaviour
    {
        public static bool Requested => BenchRun.Has("-wareflowLeakCheck");

        const int SEED = 20481;
        const int DOOR_ROUNDS = 10, NEW_GAMES = 5, SITE_SWITCHES = 20;
        /// <summary>An hour on the site clock: the building has trucks at its doors and stock on the move before the first rebuild.</summary>
        const int TICKS = 10800;
        /// <summary>After a rebuild, the frames and real seconds before counting (a mesh destroyed in play goes at the end of its frame).</summary>
        const int SETTLE_FRAMES = 3;
        const double SETTLE_SECONDS = 0.25;
        const double GIVE_UP_AFTER = 600;

        sealed class Step
        {
            public string phase, state;
            public int round;
            public Action act;
        }

        GameRunner runner;
        string outPath;
        List<Step> steps;
        int next;
        int framesSeen;
        Step pending;
        int pendingFrame;
        double pendingAt;
        Transform staticBefore;
        readonly List<LeakRow> rows = new List<LeakRow>();
        double giveUpAt;
        bool quitting;
        string dockId;
        ProfilerRecorder memory;
        /// <summary>Every loaded mesh by name at the last count, to say which names a rebuild added.</summary>
        Dictionary<string, int> lastNames;

        void Awake()
        {
            runner = GetComponent<GameRunner>();
            if (runner == null) return;
            // the classic building (its doors turn; a hub's keep to their wall) from the fixed seed, straight in and paused
            runner.loadSaved = false;
            runner.noSave = true;
            runner.showTitle = false;
            runner.unit = false;
            runner.seed = SEED;
            runner.speed = 0;
        }

        void Start()
        {
            outPath = BenchRun.Arg("-wareflowLeakCheck");
            giveUpAt = Time.realtimeSinceStartupAsDouble + GIVE_UP_AFTER;
            if (runner == null || string.IsNullOrEmpty(outPath))
            {
                outPath = null;
                Debug.LogError("WareFlow leak check: -wareflowLeakCheck wants the CSV file to write after it (-wareflowLeakCheck leaks.csv).");
                Finish(false);
                return;
            }
            outPath = Path.GetFullPath(outPath);
            memory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory", 1);
        }

        void OnDestroy()
        {
            if (memory.Valid) memory.Dispose();
        }

        void Update()
        {
            if (quitting) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now > giveUpAt)
            {
                Debug.LogError($"WareFlow leak check: not finished after {GIVE_UP_AFTER} s; quitting.");
                Finish(false);
                return;
            }
            try
            {
                if (steps == null)
                {
                    // the game's first frames are drawn first
                    if (++framesSeen < 3) return;
                    SetUp();
                }
                if (pending != null)
                {
                    if (Time.frameCount < pendingFrame || now < pendingAt) return;
                    Take(pending);
                    pending = null;
                }
                if (next >= steps.Count)
                {
                    Finish(true);
                    return;
                }
                var st = steps[next++];
                staticBefore = StaticWorld();
                st.act?.Invoke();
                // paused throughout (a new game starts at 1×): nothing comes or goes between two counts but the rebuild
                runner.SetSpeed(0);
                pending = st;
                pendingFrame = Time.frameCount + SETTLE_FRAMES;
                pendingAt = now + SETTLE_SECONDS;
            }
            catch (Exception e)
            {
                Debug.LogError($"WareFlow leak check: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                Finish(false);
            }
        }

        /// <summary>The world's static root (WorldView makes a new one at each rebuild).</summary>
        Transform StaticWorld() => runner.transform.Find("Static world");

        static void Require(CommandResult r, string what)
        {
            if (r == null || !r.ok) throw new InvalidOperationException($"{what} was refused: {r?.message}");
        }

        void SetUp()
        {
            runner.FastForward(TICKS);
            runner.SetSpeed(0);
            var s = runner.Net.Active.state;
            dockId = s.docks.Find(d => d.side == null && d.conveyor == null)?.id;
            if (dockId == null) throw new InvalidOperationException("the classic building has no door whose direction can change");
            steps = new List<Step> { new Step { phase = "start", state = "classic", round = 0 } };
            for (int r = 1; r <= DOOR_ROUNDS; r++)
            {
                steps.Add(new Step { phase = "door", state = "outbound", round = r, act = () => Require(runner.Commands.SetDockMode(dockId, DockMode.outbound), $"{dockId} to outbound") });
                steps.Add(new Step { phase = "door", state = "both", round = r, act = () => Require(runner.Commands.SetDockMode(dockId, DockMode.any), $"{dockId} back to both") });
            }
            for (int r = 1; r <= NEW_GAMES; r++)
                steps.Add(new Step { phase = "new game", state = "hub", round = r, act = () => runner.StartNew(false, Math.Max(1, runner.FreeSlot()), SEED) });
            for (int r = 1; r <= SITE_SWITCHES; r++)
            {
                string to = r % 2 == 1 ? Sites.Riverside : Sites.Southfield;
                steps.Add(new Step { phase = "site", state = to, round = r, act = r == 1 ? (Action)OpenRiverside : () => Switch(to) });
            }
            Debug.Log($"WareFlow leak check: the classic building, seed {SEED}, run on to {Format.ClockString(s.time)}; {dockId} turns {DOOR_ROUNDS} times each way, then {NEW_GAMES} new games and {SITE_SWITCHES} site switches.");
        }

        void Switch(string id)
        {
            if (!runner.SwitchSite(id)) throw new InvalidOperationException($"the view could not switch to {id}");
        }

        /// <summary>Riverside opened in the new game on screen, as the network menu opens a site (its level and cash given by the debug commands).</summary>
        void OpenRiverside()
        {
            var c = runner.Commands;
            Require(c.Debug.LevelUp(), "the level-up");
            Require(c.Debug.AddCash(60000), "the cash");
            // the level-up lands when the progression next looks (every 30 ticks)
            runner.FastForward(30);
            var r = runner.Net.OpenSite(Sites.Riverside);
            if (!r.ok) throw new InvalidOperationException($"Riverside could not be opened: {r.message}");
            Switch(Sites.Riverside);
        }

        void Take(Step st)
        {
            // what is still referenced, not what waits for the collector
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long total = memory.Valid ? memory.CurrentValue : 0;
            if (total <= 0) total = Profiler.GetTotalAllocatedMemoryLong();
            var s = runner.Net.Active.state;
            var allMeshes = Resources.FindObjectsOfTypeAll<Mesh>();
            string grown = Grown(allMeshes);
            var x = new LeakRow
            {
                phase = st.phase,
                state = st.state,
                round = st.round,
                rebuilt = st.phase != "start" && StaticWorld() != staticBefore,
                owned = OwnedMesh.Live,
                meshes = allMeshes.Length,
                materials = Resources.FindObjectsOfTypeAll<Material>().Length,
                textures = Resources.FindObjectsOfTypeAll<Texture>().Length,
                objects = Resources.FindObjectsOfTypeAll<GameObject>().Length,
                totalMb = total / 1048576.0,
                managedMb = Profiler.GetMonoUsedSizeLong() / 1048576.0,
                site = s.siteId,
                clock = $"day {s.day} {Format.ClockString(s.time)}",
            };
            rows.Add(x);
            Debug.Log($"WareFlow leak check: {x.phase} {x.state} {x.round}: {x.owned} world meshes, {x.meshes} meshes in all, {x.materials} materials, {x.textures} textures, {x.objects} game objects, {x.totalMb:0.0} MB in use ({x.managedMb:0.0} MB managed){(x.rebuilt || x.phase == "start" ? "" : "; the world was not rebuilt")}{(grown == null ? "" : $"; more than at the last count: {grown}")}.");
            // the CSV so far after every count, so a run that dies part way still leaves its numbers
            CheckReport.Judge(rows);
            WriteCsv();
        }

        /// <summary>The mesh names there are more of than at the last count (the first eight, most first), or null.</summary>
        string Grown(Mesh[] all)
        {
            var names = new Dictionary<string, int>();
            foreach (var m in all)
            {
                string n = string.IsNullOrEmpty(m.name) ? "(no name)" : m.name;
                names[n] = names.TryGetValue(n, out int k) ? k + 1 : 1;
            }
            var before = lastNames;
            lastNames = names;
            if (before == null) return null;
            var more = new List<KeyValuePair<string, int>>();
            foreach (var kv in names)
            {
                int was = before.TryGetValue(kv.Key, out int b) ? b : 0;
                if (kv.Value > was) more.Add(new KeyValuePair<string, int>(kv.Key, kv.Value - was));
            }
            if (more.Count == 0) return null;
            more.Sort((a, b) => b.Value != a.Value ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));
            var parts = new List<string>();
            for (int i = 0; i < more.Count && i < 8; i++) parts.Add($"{more[i].Key} +{more[i].Value}");
            return string.Join(", ", parts) + (more.Count > 8 ? $" and {more.Count - 8} more" : "");
        }

        void WriteCsv()
        {
            if (outPath == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, CheckReport.LeakCsv(rows));
        }

        void Finish(bool completed)
        {
            if (quitting) return;
            quitting = true;
            bool ok = CheckReport.Judge(rows);
            try
            {
                WriteCsv();
            }
            catch (Exception e)
            {
                Debug.LogError($"WareFlow leak check: the results could not be written to {outPath} ({e.Message}).");
            }
            // each kind of rebuild: where its first left the counts, how far the others strayed, and the rest first to last
            var order = new List<string>();
            var kinds = new Dictionary<string, List<LeakRow>>();
            foreach (var x in rows)
            {
                if (x.phase == "start") continue;
                string key = x.phase + " " + x.state;
                if (!kinds.TryGetValue(key, out var list))
                {
                    kinds[key] = list = new List<LeakRow>();
                    order.Add(key);
                }
                list.Add(x);
            }
            foreach (var key in order)
            {
                var list = kinds[key];
                LeakRow a = list[0], z = list[list.Count - 1];
                int owned = 0, meshes = 0;
                foreach (var x in list)
                {
                    owned = Math.Max(owned, Math.Abs(x.owned - a.owned));
                    meshes = Math.Max(meshes, Math.Abs(x.meshes - a.meshes));
                }
                Debug.Log($"WareFlow leak check: {key} ({list.Count}): {a.owned} world meshes (off by at most {owned}), {a.meshes} in all (at most {meshes}); " +
                    $"materials {a.materials} → {z.materials}, textures {a.textures} → {z.textures}, game objects {a.objects} → {z.objects}, memory {a.totalMb:0.0} → {z.totalMb:0.0} MB.");
            }
            int logged = BenchRun.ErrorsLogged;
            int code = completed && ok && logged == 0 ? 0 : 1;
            int rebuilds = Math.Max(0, rows.Count - 1);
            string verdict = !completed ? "not finished" : ok ? "the mesh counts came back after every rebuild" : "a count did not come back (the CSV's ok and note columns say which)";
            Debug.Log($"WareFlow leak check: {rebuilds} rebuild{(rebuilds == 1 ? "" : "s")} counted, {verdict}; {logged} error{(logged == 1 ? "" : "s")} logged; exit code {code}{(outPath != null ? $" ({outPath})" : "")}.");
            Application.Quit(code);
        }
    }
}
