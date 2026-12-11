using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace WareFlow.Game
{
    /// <summary>
    /// The bench's `-wareflowBenchSections` (audit 2.10): the main thread's time in each part of a frame the game's own
    /// scripts spend it in (the simulation, the HUD's parts, each of the world's Sync and Update steps), timed with the
    /// stopwatch over each preset's capture, into `&lt;bench&gt;-sections.csv` (preset, section, ms a frame), the costliest
    /// first. A release player has no profiler samplers for scripts; this works in any player. Off (one test of a bool
    /// per step) unless the bench runs with it.
    /// </summary>
    static class BenchSections
    {
        public const int SIM = 0, SAVE = 1, HUD_TOP = 2, HUD_LABELS = 3, HUD_PANEL = 4, HUD_OVERLAYS = 5, HUD_REST = 6,
            VEHICLES = 7, PALLETS = 8, PEOPLE = 9, LIFE = 10, WORLD4 = 11, WORLD5 = 12, REAL7 = 13, REAL8 = 14, OFFICE8 = 15,
            SHELL = 16, DOCK_GEAR = 17, WEAR = 18, CONVEYORS = 19, HUB = 20, SITE_BUILDINGS = 21, CARS = 22, OFFICE = 23,
            MARKERS = 24, HEATMAP = 25, WEATHER = 26, LIGHT = 27, HALL_LIGHT = 28, CLOUDS = 29, HALOS = 30, SKY_OCC = 31,
            SITE_FIELD = 32, GRAPHICS7 = 33, GRAPHICS8 = 34, CAMERA = 35, REBUILD = 36,
            // parts of the steps above (in their time too, so left out of the sum)
            PANEL_DRAW = 37, PANEL_BADGES = 38, WORLD4_KIT = 39, WORLD4_TRAFFIC = 40, WORLD4_TOWN = 41, FIRST_PART = 37;

        static readonly string[] NAMES =
        {
            "sim", "save", "hud.topbar", "hud.labels", "hud.panel", "hud.overlays", "hud.rest",
            "world.vehicles", "world.pallets", "world.people", "world.life", "world.world4", "world.world5", "world.real7", "world.real8", "world.office8",
            "world.shell", "world.dockgear", "world.wear", "world.conveyors", "world.hub", "world.sitebuildings", "world.cars", "world.office",
            "world.markers", "world.heatmap", "world.weather", "world.light", "world.halllight", "world.clouds", "world.halos", "world.skyocc",
            "world.sitefield", "world.graphics7", "world.graphics8", "camera", "world.rebuild",
            "(hud.panel: drawn afresh)", "(hud.panel: tab badges)", "(world.world4: site kit)", "(world.world4: road traffic)", "(world.world4: townsfolk)",
        };

        static readonly long[] ticks = new long[NAMES.Length];
        static readonly long[] worst = new long[NAMES.Length];
        static readonly long[] frameTicks = new long[NAMES.Length];
        static readonly StringBuilder csv = new StringBuilder();

        /// <summary>Timing now (the bench asked for it and is capturing).</summary>
        public static bool On;

        public static bool Requested => BenchRun.Has("-wareflowBenchSections");

        /// <summary>A lap's start: the stopwatch now, or 0 when not timing.</summary>
        public static long Start() => On ? Stopwatch.GetTimestamp() : 0;

        /// <summary>The time since `t` goes to section `id`, and `t` moves on to now.</summary>
        public static void Lap(int id, ref long t)
        {
            if (!On) return;
            long now = Stopwatch.GetTimestamp();
            frameTicks[id] += now - t;
            t = now;
        }

        public static void Begin()
        {
            if (!Requested) return;
            if (csv.Length == 0) csv.AppendLine("preset,section,ms_per_frame,worst_frame_ms");
            for (int i = 0; i < ticks.Length; i++) ticks[i] = worst[i] = frameTicks[i] = 0;
            On = true;
        }

        /// <summary>A frame is over: its times are added up, and its worst kept.</summary>
        public static void Record()
        {
            if (!On) return;
            for (int i = 0; i < ticks.Length; i++)
            {
                long v = frameTicks[i];
                ticks[i] += v;
                if (v > worst[i]) worst[i] = v;
                frameTicks[i] = 0;
            }
        }

        public static void End(string preset, int frames, string basePath)
        {
            if (!On) return;
            On = false;
            if (frames <= 0) return;
            var order = new int[ticks.Length];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            System.Array.Sort(order, (a, b) => ticks[b].CompareTo(ticks[a]));
            double ms = 1000.0 / Stopwatch.Frequency;
            double sum = 0;
            foreach (int i in order)
            {
                double each = ticks[i] * ms / frames;
                if (i < FIRST_PART) sum += each;
                csv.AppendLine(string.Join(",", preset, NAMES[i], each.ToString("0.0000", CultureInfo.InvariantCulture), (worst[i] * ms).ToString("0.000", CultureInfo.InvariantCulture)));
            }
            csv.AppendLine(string.Join(",", preset, "all timed", sum.ToString("0.0000", CultureInfo.InvariantCulture), ""));
            File.WriteAllText(basePath + "-sections.csv", csv.ToString());
        }
    }
}
