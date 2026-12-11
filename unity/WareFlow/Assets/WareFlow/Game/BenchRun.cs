using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using WareFlow.Sim;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// A benchmark of a built player (backlog PERF-BENCH; the test and performance plan, section 4). With
    /// `-wareflowBench out.csv -wareflowSaveDir folder` on its command line the game opens a new career's parcel hub
    /// (`-wareflowBenchClassic`: the classic three-dock building) from a fixed seed, without the title screen and without
    /// reading or writing a save; runs it on to the afternoon rush (15:00 on day 1, the way HudShot's run:N does;
    /// `-wareflowBenchTicks N` for another hour) and plays on at 1× while the camera goes round four fixed views. For
    /// each Graphics preset in turn (Ultra, High, Balanced, Low: GraphicsQuality, which applies in a player only) it
    /// warms up for 8 s, then measures 10 s: the frames and their times (the unscaled frame time), the main-thread,
    /// render-thread and GPU time, draw calls, set-pass calls and triangles, the managed allocations and the memory in
    /// use, from Unity's profiler counters (ProfilerRecorder; a counter Unity does not offer in this player is left
    /// blank). A row per preset goes to the CSV, a summary (the GPU, the screen, the load time, which counter each
    /// column read) to a .json beside it, and a line per preset to the log. It quits with 0 when every preset was
    /// measured and nothing logged an error or an exception, 1 otherwise, and always quits (a give-up timer).
    ///
    /// The Graphics setting is changed through GameSettings, which writes settings.json in the saves folder, so the
    /// bench will not run without a -wareflowSaveDir of its own. V-sync and the frame cap are off while it runs.
    /// GameRunner adds it (and LeakCheck) first thing in its Awake, before it makes the game this sets up.
    /// </summary>
    public sealed class BenchRun : MonoBehaviour
    {
        const int SEED = 20481;
        /// <summary>15:00 on day 1: a new game opens at 08:00 and 10,800 ticks are an hour on the site clock (the afternoon rush runs 14:00 to 16:30).</summary>
        const int TICKS = 7 * 10800;
        const double WARM_UP = 8, CAPTURE = 10;
        /// <summary>The presets measured, in turn: all four, or those `-wareflowBenchPresets high,low` names.</summary>
        static readonly string[] ALL_PRESETS = { "ultra", "high", "balanced", "low" };
        static string[] PRESETS = ALL_PRESETS;
        /// <summary>The frames kept for one capture (10 s at up to 4,000 fps); more are counted, not kept.</summary>
        const int MAX_FRAMES = 40000;
        /// <summary>However the run goes, it quits this long after the time the presets should take.</summary>
        const double GIVE_UP_AFTER = 120;

        // ------------------------------------------------------------------ the command line and the errors logged

        public static bool Requested => Has("-wareflowBench");

        internal static bool Has(string name) => Array.IndexOf(CommandLine, name) >= 0;

        /// <summary>
        /// The command line, read once: Environment.GetCommandLineArgs builds a new array of new strings at every call,
        /// and Has and Arg are asked every frame by the world (WorldSiteField) and the bench itself (BenchPasses), whose
        /// garbage the bench then counted as the game's (audit 2.10).
        /// </summary>
        static string[] commandLine;

        static string[] CommandLine => commandLine ??= Environment.GetCommandLineArgs();

        /// <summary>The value after `name` on the command line, or null (missing, or another switch follows).</summary>
        internal static string Arg(string name)
        {
            var args = CommandLine;
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal) ? args[i + 1] : null;
        }

        /// <summary>Errors, exceptions and failed assertions logged since the game started (any thread), for the bench, the leak check and the save check.</summary>
        static int errors;

        internal static int ErrorsLogged => Volatile.Read(ref errors);

        // (UNITY_5_3_OR_NEWER, as in SmokeShot: a plain .NET compile of these sources has no scripting module for the attribute)
        /// <summary>A check counts the errors from before the first scene loads, not only from when it starts.</summary>
#if UNITY_5_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
#endif
        static void Listen()
        {
            errors = 0;
            Application.logMessageReceivedThreaded -= Heard;
            if (Requested || LeakCheck.Requested || SaveCheck.Requested) Application.logMessageReceivedThreaded += Heard;
        }

        static void Heard(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) Interlocked.Increment(ref errors);
        }

        // ------------------------------------------------------------------ the counters

        /// <summary>A column read from one of Unity's profiler counters (the first of its names this player offers).</summary>
        sealed class Counter
        {
            public string column;
            public string[] names;
            public ProfilerCategory category;
            /// <summary>A time: shown in milliseconds.</summary>
            public bool time;
            public ProfilerRecorder rec;
            public bool on;
            public string used;
            public string usedCategory;
            public string unit;
            /// <summary>Whether the counter was among those the player listed (ProfilerRecorderHandle.GetAvailable).</summary>
            public bool listed;
            /// <summary>Frames this capture with a value above zero (none: the column is left blank).</summary>
            public int positive;
            /// <summary>Frames this capture whose reading counted (see Record), and the readings left out over the whole run.</summary>
            public int read, rejected;
            public double sum;
        }

        static Counter C(string column, ProfilerCategory category, bool time, params string[] names) => new Counter { column = column, names = names, category = category, time = time };

        Counter[] counters;

        /// <summary>
        /// Start a recorder for each column on the first of its names the player lists (in the category it lists it
        /// under); a name not listed is still tried in the column's own category, and reads nothing if the player has
        /// no such counter. Everything listed goes to `listing` (the -counters.txt beside the CSV), to check names by.
        /// </summary>
        void StartCounters(StringBuilder listing)
        {
            counters = new[]
            {
                C("main_thread_ms", ProfilerCategory.Internal, true, "CPU Main Thread Frame Time", "Main Thread"),
                C("render_thread_ms", ProfilerCategory.Internal, true, "CPU Render Thread Frame Time", "Render Thread"),
                C("gpu_ms", ProfilerCategory.Internal, true, "GPU Frame Time"),
                C("batches", ProfilerCategory.Render, false, "Batches Count"),
                C("draw_calls", ProfilerCategory.Render, false, "Draw Calls Count"),
                C("setpass_calls", ProfilerCategory.Render, false, "SetPass Calls Count"),
                C("triangles", ProfilerCategory.Render, false, "Triangles Count"),
                C("vertices", ProfilerCategory.Render, false, "Vertices Count"),
                C("gc_alloc_bytes_per_frame", ProfilerCategory.Memory, false, "GC Allocated In Frame"),
            };
            var available = new Dictionary<string, (ProfilerCategory category, string unit)>();
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            var lines = new List<string>();
            foreach (var h in handles)
            {
                var d = ProfilerRecorderHandle.GetDescription(h);
                string name = d.Name;
                if (string.IsNullOrEmpty(name)) continue;
                lines.Add($"{d.Category.Name}\t{name}\t{d.UnitType}");
                if (!available.ContainsKey(name)) available[name] = (d.Category, d.UnitType.ToString());
            }
            lines.Sort(StringComparer.Ordinal);
            foreach (var l in lines) listing.AppendLine(l);
            foreach (var c in counters)
            {
                c.used = c.names[0];
                c.usedCategory = c.category.Name;
                foreach (var n in c.names)
                    if (available.TryGetValue(n, out var a))
                    {
                        c.used = n;
                        c.category = a.category;
                        c.usedCategory = a.category.Name;
                        c.unit = a.unit;
                        c.listed = true;
                        break;
                    }
                try
                {
                    c.rec = ProfilerRecorder.StartNew(c.category, c.used, 1);
                    c.on = c.rec.Valid;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"WareFlow bench: the counter \"{c.used}\" could not be read ({e.Message}); {c.column} is left blank.");
                    c.on = false;
                }
            }
            memoryRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory", 1);
        }

        ProfilerRecorder memoryRecorder;

        void OnDestroy()
        {
            if (counters != null)
                foreach (var c in counters)
                    if (c.on) c.rec.Dispose();
            if (memoryRecorder.Valid) memoryRecorder.Dispose();
        }

        // ------------------------------------------------------------------ the camera's path

        struct View
        {
            public string name;
            public Vector3 target;
            public float distance, yaw, pitch;
        }

        View[] path;
        CameraRig rig;

        static View Look(CameraRig rig, string name, double x, double z, float zoom, float yaw, float pitch) =>
            new View { name = name, target = new Vector3((float)x, 0, (float)-z), distance = rig.DistanceFor(zoom), yaw = yaw, pitch = pitch };

        /// <summary>
        /// Four views, each held for a quarter of the warm-up and of the capture: the view a game opens on, the whole site,
        /// the dock doors from the yard close in, and the warehouse floor from above (the cutaway opens for the last two).
        /// Plan points as HudShot's look:x:z:d takes them.
        /// </summary>
        View[] MakePath(GameState s)
        {
            var L = Site.GetLayout(s);
            var b = L.building;
            double doorsX = 0;
            int south = 0;
            foreach (var d in L.docks)
                if (d.side != DockSide.north)
                {
                    doorsX += d.x;
                    south++;
                }
            doorsX = south > 0 ? doorsX / south : (b.x0 + b.x1) / 2;
            return new[]
            {
                Look(rig, "opening", CameraRig.DEFAULT_X, CameraRig.DEFAULT_Z, CameraRig.DEFAULT_ZOOM, CameraRig.DEFAULT_YAW, 50),
                Look(rig, "site", -8, -2, 0.62f, CameraRig.DEFAULT_YAW, 50),
                Look(rig, "doors", doorsX, b.z1 + 4, 1.9f, 15, 42),
                Look(rig, "floor", (b.x0 + b.x1) / 2, (b.z0 + b.z1) / 2, 2.3f, CameraRig.DEFAULT_YAW + 90, 58),
            };
        }

        /// <summary>The camera on the view due `elapsed` seconds into a stage of `length` (set every frame, so the mouse cannot move it).</summary>
        void FollowPath(double elapsed, double length)
        {
            if (rig == null || path == null) return;
            int i = Math.Min(path.Length - 1, Math.Max(0, (int)(elapsed / (length / path.Length))));
            var v = path[i];
            rig.target = v.target;
            rig.distance = v.distance;
            rig.yaw = v.yaw;
            rig.pitch = v.pitch;
        }

        // ------------------------------------------------------------------ the run

        GameRunner runner;
        string outPath;
        bool classic;
        int ticks = TICKS;
        /// <summary>0: the game's first frames; 1: warming up; 2: measuring; 3: finished.</summary>
        int stage;
        int framesSeen;
        int preset;
        double stageAt;
        double giveUpAt = -1;
        bool quitting;
        double loadSeconds, fastForwardSeconds;
        string siteClock;

        // the capture under way
        readonly double[] frameMs = new double[MAX_FRAMES];
        readonly double[] sorted = new double[MAX_FRAMES];
        int frames, framesNotKept;
        long lastGc = -1, gcGrowth;

        readonly List<JObject> rows = new List<JObject>();
        readonly StringBuilder csv = new StringBuilder();

        static readonly string[] COLUMNS =
        {
            "building", "preset", "width", "height", "render_scale", "upscaler", "msaa", "shadows", "seconds", "frames", "fps",
            "frame_ms_mean", "frame_ms_p50", "frame_ms_p95", "frame_ms_p99", "frame_ms_max",
            "main_thread_ms", "render_thread_ms", "gpu_ms", "batches", "draw_calls", "setpass_calls", "triangles", "vertices",
            "gc_alloc_bytes_per_frame", "gc_growth_bytes_per_frame", "total_used_mb", "gc_used_mb",
            "renderers", "trucks", "forklifts", "pallets", "staff", "site_clock", "gpu_name", "graphics_api", "unity_version", "game_version",
            "upscaler_running", "upscaler_mode", "off", "antialiasing",
        };

        void Awake()
        {
            runner = GetComponent<GameRunner>();
            if (runner == null) return;
            // a new game from the fixed seed, straight in, and nothing read from or written to a save slot
            classic = Has("-wareflowBenchClassic");
            runner.loadSaved = false;
            runner.noSave = true;
            runner.showTitle = false;
            runner.unit = !classic;
            runner.seed = SEED;
            runner.speed = 1;
        }

        void Start()
        {
            outPath = Arg("-wareflowBench");
            if (runner == null || string.IsNullOrEmpty(outPath))
            {
                outPath = null;
                Debug.LogError("WareFlow bench: -wareflowBench wants the CSV file to write after it (-wareflowBench bench.csv).");
                Finish(false);
                return;
            }
            outPath = Path.GetFullPath(outPath);
            // the first frames: however long the game takes to show, it is given up on in the end
            giveUpAt = Time.realtimeSinceStartupAsDouble + GIVE_UP_AFTER;
            if (!GameRunner.SaveDirOverridden)
            {
                Debug.LogError("WareFlow bench: give it a saves folder of its own (-wareflowSaveDir <folder>): it changes the Graphics setting, which is saved with the settings.");
                Finish(false);
                return;
            }
            if (Application.isEditor) Debug.LogWarning("WareFlow bench: in the editor the Graphics presets change nothing (GraphicsQuality applies in a player only).");
            // the upscaler and render scale to measure with (`-wareflowBenchUpscaler dlss -wareflowBenchScale 67`), set
            // as the Settings screen sets them; without them the saves folder's settings stand
            string up = Arg("-wareflowBenchUpscaler");
            if (up != null)
            {
                if (Array.IndexOf(UpscalerChoice.IDS, up) < 0)
                {
                    Debug.LogError($"WareFlow bench: -wareflowBenchUpscaler wants one of {string.Join(", ", UpscalerChoice.IDS)}, not \"{up}\".");
                    Finish(false);
                    return;
                }
                GameSettings.Set("upscaler", up);
            }
            string sc = Arg("-wareflowBenchScale");
            if (sc != null)
            {
                if (!int.TryParse(sc, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pct) || Array.IndexOf(GameSettings.RENDER_SCALES, pct) < 0)
                {
                    Debug.LogError($"WareFlow bench: -wareflowBenchScale wants one of {string.Join(", ", GameSettings.RENDER_SCALES)}, not \"{sc}\".");
                    Finish(false);
                    return;
                }
                GameSettings.Set("renderScale", pct);
            }
            string ps = Arg("-wareflowBenchPresets");
            PRESETS = ALL_PRESETS;
            if (ps != null)
            {
                var list = new List<string>();
                foreach (var id in ps.Split(','))
                    if (Array.IndexOf(ALL_PRESETS, id.Trim()) >= 0) list.Add(id.Trim());
                if (list.Count == 0)
                {
                    Debug.LogError($"WareFlow bench: -wareflowBenchPresets wants a list of ultra, high, balanced, low, not \"{ps}\".");
                    Finish(false);
                    return;
                }
                PRESETS = list.ToArray();
            }
            string sv = Arg("-wareflowBenchSave");
            if (sv != null)
            {
                savePath = Path.GetFullPath(sv);
                if (!File.Exists(savePath))
                {
                    Debug.LogError($"WareFlow bench: -wareflowBenchSave names no file ({savePath}).");
                    Finish(false);
                    return;
                }
                // a save is measured where it was saved unless -wareflowBenchTicks runs it on
                ticks = 0;
            }
            string t = Arg("-wareflowBenchTicks");
            if (t != null && (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) || ticks < 0))
            {
                Debug.LogError($"WareFlow bench: -wareflowBenchTicks wants a number of ticks, not \"{t}\".");
                Finish(false);
                return;
            }
            // effects switched off for the run (-wareflowBenchOff), to measure what each costs (BenchPasses)
            if (!BenchPasses.ReadSwitches()) Finish(false);
        }

        void Update()
        {
            if (quitting) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (giveUpAt > 0 && now > giveUpAt)
            {
                Debug.LogError($"WareFlow bench: not finished {GIVE_UP_AFTER} s after it should have been; quitting.");
                Finish(false);
                return;
            }
            try
            {
                Step(now);
            }
            catch (Exception e)
            {
                Debug.LogError($"WareFlow bench: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                Finish(false);
            }
        }

        void Step(double now)
        {
            if (stage == 0)
            {
                // the game's first frames are drawn: it is loaded. Now run it on to the busy hour and start measuring.
                if (++framesSeen < 3) return;
                loadSeconds = now;
                SetUp();
                if (quitting) return;
                stageAt = Time.realtimeSinceStartupAsDouble;
                giveUpAt = stageAt + PRESETS.Length * (WARM_UP + CAPTURE) + GIVE_UP_AFTER;
                ApplyPreset();
                stage = 1;
                return;
            }
            // the game plays on at 1× whatever happens (a click elsewhere pauses a game that pauses in the background)
            if (runner.speed != 1) runner.SetSpeed(1);
            double elapsed = now - stageAt;
            if (stage == 1)
            {
                FollowPath(elapsed, WARM_UP);
                if (elapsed < WARM_UP) return;
                BeginCapture();
                stage = 2;
                stageAt = now;
                FollowPath(0, CAPTURE);
                return;
            }
            if (stage == 2)
            {
                Record();
                if (elapsed < CAPTURE)
                {
                    FollowPath(elapsed, CAPTURE);
                    return;
                }
                EndCapture(elapsed);
                preset++;
                if (preset >= PRESETS.Length)
                {
                    stage = 3;
                    Finish(true);
                    return;
                }
                ApplyPreset();
                stage = 1;
                stageAt = Time.realtimeSinceStartupAsDouble;
            }
        }

        void SetUp()
        {
            var listing = new StringBuilder();
            StartCounters(listing);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(Base() + "-counters.txt", listing.ToString());
            // measured as fast as it will go: no v-sync, no frame cap (GameRunner sets them from the settings at the start)
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            if (savePath != null && !UseSave())
            {
                Finish(false);
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            runner.SetSpeed(1);
            runner.FastForward(ticks);
            fastForwardSeconds = sw.Elapsed.TotalSeconds;
            var s = runner.Net.Active.state;
            siteClock = $"day {s.day} {Format.ClockString(s.time)}";
            rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            if (rig == null) Debug.LogWarning("WareFlow bench: no camera rig; the camera stays where it is.");
            else path = MakePath(s);
            // (the HUD stays as a game opens, its panel on the Overview: what it costs to draw is part of the measure)
            Debug.Log($"WareFlow bench: {Building} seed {SEED}, {ticks} ticks run on in {fastForwardSeconds:0.0} s to {siteClock}; loaded in {loadSeconds:0.0} s; {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), {Screen.width}×{Screen.height}.");
        }

        /// <summary>
        /// `-wareflowBenchSave <file>` (audit 2.10): a saved game read once from that file, put on screen as it is
        /// (never written back, no slot), so a BUSY site can be measured: the new career's hub at 15:00 has two forklifts,
        /// at most one truck and about 30 pallets, which says little about how the game scales. The bench case of the
        /// audit is `wareflow-sim peaks save regional10 20481 3 15 <file> --busy=4` (the Regional DC with ten forklifts on
        /// day 3 at the afternoon rush). Without -wareflowBenchTicks the save is measured from the moment it was saved.
        /// </summary>
        string savePath;

        string Building => savePath != null ? "save:" + Path.GetFileNameWithoutExtension(savePath) : classic ? "classic" : "hub";

        /// <summary>The bench's save on screen; false (with the reason logged) when it cannot be read.</summary>
        bool UseSave()
        {
            try
            {
                var loaded = WareFlow.Sim.Save.SaveSystem.RestoreSave(File.ReadAllText(savePath));
                if (loaded == null)
                {
                    Debug.LogError($"WareFlow bench: {savePath} is not a saved game this version can open.");
                    return false;
                }
                var states = new List<GameState> { loaded.state };
                states.AddRange(loaded.others);
                runner.UseForCheck(new Network(states, loaded.selectedSite));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"WareFlow bench: {savePath} could not be read ({e.GetType().Name}: {e.Message}).");
                return false;
            }
        }

        string Base() => Path.Combine(Path.GetDirectoryName(outPath), Path.GetFileNameWithoutExtension(outPath));

        void ApplyPreset()
        {
            // through the setting, as the Settings screen changes it (the render pipeline and the ground's detail follow it)
            GameSettings.Set("graphics", PRESETS[preset]);
            BenchPasses.AfterPreset();
        }

        void BeginCapture()
        {
            frames = framesNotKept = 0;
            lastGc = -1;
            gcGrowth = 0;
            foreach (var c in counters)
            {
                c.positive = c.read = 0;
                c.sum = 0;
            }
            BenchPasses.Begin();
            BenchSections.Begin();
        }

        /// <summary>One frame's numbers (nothing allocated here: the capture measures the game's allocations, not the bench's).</summary>
        void Record()
        {
            long gc = Profiler.GetMonoUsedSizeLong();
            if (lastGc >= 0 && gc > lastGc) gcGrowth += gc - lastGc;
            lastGc = gc;
            if (frames >= MAX_FRAMES)
            {
                framesNotKept++;
                return;
            }
            frameMs[frames] = Time.unscaledDeltaTime * 1000.0;
            for (int k = 0; k < counters.Length; k++)
            {
                var c = counters[k];
                if (!c.on) continue;
                double v = c.rec.LastValue;
                if (c.time) v /= 1e6;
                // a counter can miss a frame: GPU Frame Time then reads a huge negative number on the RTX (seen in the
                // first player run), so a negative reading, or a time over 10 s, is left out and counted
                if (v < 0 || double.IsNaN(v) || (c.time && v > 10000))
                {
                    c.rejected++;
                    continue;
                }
                c.sum += v;
                c.read++;
                if (v > 0) c.positive++;
            }
            BenchPasses.Record();
            BenchSections.Record();
            frames++;
        }

        /// <summary>A number for the results, rounded; none (null) for a NaN.</summary>
        static JToken Num(double v, int digits) => double.IsNaN(v) ? JValue.CreateNull() : (JToken)Math.Round(v, digits);

        void EndCapture(double seconds)
        {
            int n = frames;
            Array.Copy(frameMs, sorted, n);
            Array.Sort(sorted, 0, n);
            double sum = 0;
            for (int i = 0; i < n; i++) sum += frameMs[i];
            int all = n + framesNotKept;
            var s = runner.Net.Active.state;
            var p = GraphicsQuality.ForThisGpu(GraphicsQuality.Of(PRESETS[preset]));
            long total = memoryRecorder.Valid && memoryRecorder.LastValue > 0 ? memoryRecorder.LastValue : Profiler.GetTotalAllocatedMemoryLong();
            var row = new JObject
            {
                ["building"] = Building,
                ["preset"] = PRESETS[preset],
                ["width"] = Screen.width,
                ["height"] = Screen.height,
                ["render_scale"] = Math.Round(GraphicsQuality.RenderScale, 3),
                ["upscaler"] = GameSettings.Upscaler,
                // the MSAA that ran: none under a temporal upscaler (GraphicsQuality)
                ["msaa"] = UpscalerChoice.IsTemporal(UpscalerChoice.Running) ? 1 : p.msaa,
                ["shadows"] = p.shadows,
                ["seconds"] = Math.Round(seconds, 3),
                ["frames"] = all,
                ["fps"] = Math.Round(all / Math.Max(1e-6, seconds), 1),
                ["frame_ms_mean"] = Num(n > 0 ? sum / n : double.NaN, 2),
                ["frame_ms_p50"] = Num(CheckReport.Percentile(sorted, n, 0.50), 2),
                ["frame_ms_p95"] = Num(CheckReport.Percentile(sorted, n, 0.95), 2),
                ["frame_ms_p99"] = Num(CheckReport.Percentile(sorted, n, 0.99), 2),
                ["frame_ms_max"] = Num(n > 0 ? sorted[n - 1] : double.NaN, 2),
            };
            foreach (var c in counters)
            {
                // a counter with nothing above zero in the whole capture is one this player does not fill: blank, not 0
                // a time is the mean over the frames that had one (0 is a frame with no reading); a count, over the
                // frames whose reading counted
                if (!c.on || c.positive == 0 || n == 0) row[c.column] = JValue.CreateNull();
                else row[c.column] = Math.Round(c.sum / (c.time ? c.positive : c.read), c.time ? 3 : 0);
            }
            row["gc_growth_bytes_per_frame"] = Num(all > 0 ? (double)gcGrowth / all : double.NaN, 0);
            row["total_used_mb"] = Math.Round(total / 1048576.0, 1);
            row["gc_used_mb"] = Math.Round(Profiler.GetMonoUsedSizeLong() / 1048576.0, 1);
            row["renderers"] = FindObjectsByType<Renderer>().Length;
            // the trucks on site (in the yard, at a door or on the way out), as HudKeys counts them
            row["trucks"] = s.trucks.CountWhere(t => t.spawned && t.status != TruckStatus.inTransit && t.status != TruckStatus.completed);
            row["forklifts"] = s.forklifts.Count;
            row["pallets"] = s.pallets.Count;
            row["staff"] = s.staff.Count;
            row["site_clock"] = $"day {s.day} {Format.ClockString(s.time)}";
            row["gpu_name"] = SystemInfo.graphicsDeviceName;
            row["graphics_api"] = SystemInfo.graphicsDeviceType.ToString();
            row["unity_version"] = Application.unityVersion;
            row["game_version"] = GameVersion.Version;
            // the upscaler that actually ran (a choice this card cannot run plays as Auto) and its mode or resolution
            row["upscaler_running"] = UpscalerChoice.Running;
            row["upscaler_mode"] = UpscalerChoice.Label(UpscalerChoice.Running, GraphicsQuality.RenderScale);
            row["off"] = BenchPasses.Off;
            // the anti-aliasing that ran (GraphicsQuality.ForThisGpu; none under a temporal upscaler)
            row["antialiasing"] = Camera.main != null ? Camera.main.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>()?.antialiasing.ToString() : "";
            rows.Add(row);
            BenchPasses.End(PRESETS[preset], n, Base());
            BenchSections.End(PRESETS[preset], n, Base());
            Debug.Log($"WareFlow bench: {Building} {PRESETS[preset]} ({(row["upscaler_mode"].ToString() is string um && um.Length > 0 ? um : "no upscaler")}): {all} frames in {seconds:0.0} s, {row["fps"]} fps; frame time p50 {row["frame_ms_p50"]} ms, p95 {row["frame_ms_p95"]}, p99 {row["frame_ms_p99"]}, max {row["frame_ms_max"]}; " +
                $"main thread {Text(row, "main_thread_ms")} ms, render thread {Text(row, "render_thread_ms")} ms, GPU {Text(row, "gpu_ms")} ms; {Text(row, "draw_calls")} draw calls, {Text(row, "setpass_calls")} set-pass calls, {Text(row, "triangles")} triangles; " +
                $"GC {Text(row, "gc_alloc_bytes_per_frame")} B a frame (growth {Text(row, "gc_growth_bytes_per_frame")} B); {row["total_used_mb"]} MB in use.");
            WriteFiles(null);
        }

        static string Text(JObject row, string key) => row[key] == null || row[key].Type == JTokenType.Null ? "n/a" : row[key].ToString();

        /// <summary>The CSV (one row per preset measured so far) and the summary beside it; `exitCode` once the run is over.</summary>
        void WriteFiles(int? exitCode)
        {
            csv.Clear();
            csv.AppendLine(string.Join(",", COLUMNS));
            foreach (var row in rows)
            {
                var cells = new string[COLUMNS.Length];
                for (int i = 0; i < COLUMNS.Length; i++)
                {
                    var v = row[COLUMNS[i]];
                    cells[i] = v == null || v.Type == JTokenType.Null ? "" : CheckReport.Field(v.Type == JTokenType.Float ? ((double)v).ToString("R", CultureInfo.InvariantCulture) : v.Type == JTokenType.Boolean ? ((bool)v ? "1" : "0") : v.ToString());
                }
                csv.AppendLine(string.Join(",", cells));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, csv.ToString());
            var counterInfo = new JArray();
            if (counters != null)
                foreach (var c in counters)
                    counterInfo.Add(new JObject { ["column"] = c.column, ["counter"] = c.used, ["category"] = c.usedCategory, ["unit"] = c.unit, ["listed"] = c.listed, ["recording"] = c.on, ["readingsLeftOut"] = c.rejected });
            var summary = new JObject
            {
                ["mode"] = "bench",
                ["building"] = Building,
                ["seed"] = SEED,
                ["ticks"] = ticks,
                ["siteClock"] = siteClock,
                ["speed"] = 1,
                ["warmUpSeconds"] = WARM_UP,
                ["captureSeconds"] = CAPTURE,
                ["path"] = new JArray(Array.ConvertAll(path ?? new View[0], v => (JToken)new JObject { ["view"] = v.name, ["x"] = Math.Round(v.target.x, 2), ["z"] = Math.Round(-v.target.z, 2), ["distance"] = Math.Round(v.distance, 2), ["yaw"] = v.yaw, ["pitch"] = v.pitch })),
                ["loadSeconds"] = Math.Round(loadSeconds, 2),
                ["fastForwardSeconds"] = Math.Round(fastForwardSeconds, 2),
                ["gameVersion"] = GameVersion.Version,
                ["unityVersion"] = Application.unityVersion,
                ["developmentBuild"] = Debug.isDebugBuild,
                ["gpu"] = new JObject
                {
                    ["name"] = SystemInfo.graphicsDeviceName,
                    ["vendor"] = SystemInfo.graphicsDeviceVendor,
                    ["api"] = SystemInfo.graphicsDeviceType.ToString(),
                    ["version"] = SystemInfo.graphicsDeviceVersion,
                    ["memoryMB"] = SystemInfo.graphicsMemorySize,
                },
                ["cpu"] = $"{SystemInfo.processorType} ({SystemInfo.processorCount} threads)",
                ["systemMemoryMB"] = SystemInfo.systemMemorySize,
                ["os"] = SystemInfo.operatingSystem,
                ["screen"] = new JObject
                {
                    ["width"] = Screen.width,
                    ["height"] = Screen.height,
                    ["mode"] = Screen.fullScreenMode.ToString(),
                    ["refreshHz"] = Math.Round(Screen.currentResolution.refreshRateRatio.value, 2),
                },
                ["vsync"] = QualitySettings.vSyncCount != 0,
                ["settings"] = new JObject { ["upscaler"] = GameSettings.Upscaler, ["renderScale"] = GameSettings.RenderScale, ["sharpness"] = GameSettings.Sharpness, ["weather"] = GameSettings.Weather, ["dayNight"] = GameSettings.DayNight },
                ["counters"] = counterInfo,
                ["presets"] = new JArray(rows),
                ["errorsLogged"] = ErrorsLogged,
                ["exitCode"] = exitCode,
            };
            File.WriteAllText(Base() + ".json", summary.ToString());
        }

        void Finish(bool complete)
        {
            if (quitting) return;
            quitting = true;
            int code = complete && ErrorsLogged == 0 ? 0 : 1;
            try
            {
                if (outPath != null) WriteFiles(code);
            }
            catch (Exception e)
            {
                Debug.LogError($"WareFlow bench: the results could not be written to {outPath} ({e.Message}).");
                code = 1;
            }
            int logged = ErrorsLogged;
            Debug.Log($"WareFlow bench: {rows.Count} of {PRESETS.Length} presets measured, {logged} error{(logged == 1 ? "" : "s")} logged; exit code {code}{(outPath != null ? $" ({outPath})" : "")}.");
            Application.Quit(code);
        }
    }
}
