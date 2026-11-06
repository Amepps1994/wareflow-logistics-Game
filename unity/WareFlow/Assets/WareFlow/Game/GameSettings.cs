using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// The player's settings (the original's UiSettings, same names and defaults), kept for this computer in
    /// saves/settings.json next to the save slots, so loading a career keeps them: labels, the cutaway, sound and its
    /// volume, the yard's ambience, day and night, weather, pausing for decisions, the frame cap, the frame counter,
    /// pausing in the background, the update check and the size of the HUD, edge scrolling, reduced motion, the vest
    /// colours and the developer tools. Read with the typed getters; changed with Set, which writes the file and tells
    /// whoever listens.
    /// </summary>
    public static class GameSettings
    {
        static JObject data;

        /// <summary>Raised after a setting changes (its name).</summary>
        public static event Action<string> Changed;

        static string FilePath => Path.Combine(GameRunner.SaveDir, "settings.json");

        static JObject Data
        {
            get
            {
                if (data != null) return data;
                data = new JObject();
                try
                {
                    if (File.Exists(FilePath)) data = JObject.Parse(File.ReadAllText(FilePath));
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"WareFlow: settings could not be read ({e.Message}); using the defaults.");
                    data = new JObject();
                }
                return data;
            }
        }

        /// <summary>All of them, as the save file's settings record.</summary>
        public static JObject All => (JObject)Data.DeepClone();

        static bool Bool(string key, bool fallback) => Data.TryGetValue(key, out var v) && v.Type == JTokenType.Boolean ? (bool)v : fallback;

        static string Str(string key, string fallback, params string[] allowed)
        {
            if (!Data.TryGetValue(key, out var v) || v.Type != JTokenType.String) return fallback;
            string s = (string)v;
            return Array.IndexOf(allowed, s) >= 0 ? s : fallback;
        }

        static double Num(string key, double fallback) => Data.TryGetValue(key, out var v) && (v.Type == JTokenType.Float || v.Type == JTokenType.Integer) ? (double)v : fallback;

        public static string Labels => Str("labels", "smart", "smart", "all", "off");
        public static string Cutaway => Str("cutaway", "auto", "auto", "on", "off");
        public static bool Sound => Bool("sound", true);
        public static float Volume => Mathf.Clamp01((float)Num("volume", 0.5));
        public static bool Ambience => Bool("ambience", true);
        public static bool DayNight => Bool("dayNight", true);
        public static bool Weather => Bool("weather", true);
        public static bool PauseForDecisions => Bool("pauseForDecisions", false);
        /// <summary>A summary of each day when it closes at midnight (HudOverlays).</summary>
        public static bool DayReport => Bool("dayReport", true);
        public static int FrameCap => (int)Num("frameCap", 0) is int f && (f == 30 || f == 60) ? f : 0;
        public static bool ShowFps => Bool("showFps", false);
        /// <summary>A desktop game stops when you switch away (on by default, as the original desktop app).</summary>
        public static bool PauseInBackground => Bool("pauseInBackground", true);
        public static bool UpdateCheck => Bool("updateCheck", true);
        public static string UiScale => Str("uiScale", "standard", "compact", "standard", "large");
        /// <summary>The Graphics preset (GraphicsQuality): Ultra, High, Balanced or Low.</summary>
        public static string Graphics => Str("graphics", "high", "ultra", "high", "balanced", "low");
        /// <summary>Upscaling: Auto and AMD FSR scale a lower render resolution up sharply; Off draws at full resolution.</summary>
        public static string Upscaler => Str("upscaler", "auto", "auto", "fsr", "off");
        /// <summary>The world's resolution as a percentage of the display's when an upscaler is on.</summary>
        public static int RenderScale => (int)Num("renderScale", 100) is int r && Array.IndexOf(RENDER_SCALES, r) >= 0 ? r : 100;
        public static readonly int[] RENDER_SCALES = { 100, 77, 67, 59, 50 };
        /// <summary>How much the upscaler sharpens, 0 to 1.</summary>
        public static float Sharpness => Mathf.Clamp01((float)Num("sharpness", 0.5));

        /// <summary>The HUD's scale for the UI size setting (the original's UI_SCALE).</summary>
        public static float UiScaleFactor => UiScale == "compact" ? 0.9f : UiScale == "large" ? 1.15f : 1f;

        /// <summary>Edge scrolling: the view pans while the pointer rests at the edge of the screen (CameraRig).</summary>
        public static bool EdgePan => Bool("edgePan", false);
        /// <summary>Reduced motion as the player set it; <see cref="Calm"/> also hears the system's own setting.</summary>
        public static bool ReducedMotion => Bool("reducedMotion", false);
        /// <summary>Hi-vis vest colours in the world and the Staff tab: the standard set, or "distinct", told apart without colour vision.</summary>
        public static string VestPalette => Str("vestPalette", "standard", "standard", "distinct");
        /// <summary>The developer tools (the debug panel), when this copy offers them (<see cref="DevToolsOffered"/>).</summary>
        public static bool DevTools => Bool("devTools", false);

        /// <summary>
        /// Whether this copy offers the developer tools (the original's DEV_TOOLS): always in the editor, and in a player
        /// started with -wareflowDevTools (or the original desktop app's --dev-tools), so they are not one switch away in
        /// the game players buy.
        /// </summary>
        public static bool DevToolsOffered
        {
            get
            {
                if (devToolsOffered == null)
                {
                    var args = Environment.GetCommandLineArgs();
                    devToolsOffered = Application.isEditor || Array.IndexOf(args, "-wareflowDevTools") >= 0 || Array.IndexOf(args, "--dev-tools") >= 0;
                }
                return devToolsOffered.Value;
            }
        }

        static bool? devToolsOffered;

        /// <summary>
        /// Less motion, from Settings → Reduced motion or the system's own preference (Windows: Show animations off, which
        /// is what the original's browser engine reads as prefers-reduced-motion): the camera snaps instead of gliding and
        /// never coasts, the scanning arm holds still, the conveyors' rollers and trays stand, the floating texts only fade,
        /// the selection's brackets, the target's ring and the pins hold still, figures change without counting up and the
        /// notices' timer bars are not drawn. The camera still moves when the player moves it.
        /// </summary>
        public static bool Calm => ReducedMotion || SystemReducedMotion();

        static bool systemReduced;
        static float systemCheckedAt = float.NegativeInfinity;

        /// <summary>The system asks for less animation (read again at most every two seconds).</summary>
        static bool SystemReducedMotion()
        {
            float now = Time.unscaledTime;
            if (now - systemCheckedAt < 2f && now >= systemCheckedAt) return systemReduced;
            systemCheckedAt = now;
            systemReduced = false;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try
            {
                int on = 1;
                if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref on, 0)) systemReduced = on == 0;
            }
            catch (Exception)
            {
                systemReduced = false;
            }
#endif
            return systemReduced;
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint winIni);
#endif

        static string vestApplied;

        /// <summary>
        /// A role's vest colour under the Vest colours setting (Sim.Config.Staff.VestColor, the palette chosen there first,
        /// as the original's UI store does). What the simulation computes does not change: only the colours drawn.
        /// </summary>
        public static string VestColor(Sim.StaffRole role)
        {
            SyncVestPalette();
            return Sim.Config.Staff.VestColor(role);
        }

        /// <summary>Hand the Vest colours setting to the palette the world and the HUD's swatches read.</summary>
        public static void SyncVestPalette()
        {
            string v = VestPalette;
            if (v == vestApplied) return;
            vestApplied = v;
            Sim.Config.Staff.SetVestPalette(v == "distinct");
        }

        /// <summary>Change a setting (a bool, number or string), write the file and tell the listeners.</summary>
        public static void Set(string key, JToken value)
        {
            Data[key] = value;
            // written whole or not at all (a half-written file would be read as no settings at the next launch)
            string why;
            try
            {
                why = SafeFile.WriteAtomic(FilePath, Data.ToString(), null);
            }
            catch (Exception e)
            {
                why = e.Message;
            }
            if (why != null) Debug.LogWarning($"WareFlow: settings could not be written ({why}).");
            if (key == "vestPalette") SyncVestPalette();
            Changed?.Invoke(key);
        }

        /// <summary>Settings carried in from an imported or old save, for those this computer has none of yet.</summary>
        public static void Adopt(JToken fromSave)
        {
            if (!(fromSave is JObject o)) return;
            bool any = false;
            foreach (var kv in o)
                if (!Data.ContainsKey(kv.Key))
                {
                    Data[kv.Key] = kv.Value?.DeepClone();
                    any = true;
                }
            if (any) Set("_adopted", true);
        }
    }
}
