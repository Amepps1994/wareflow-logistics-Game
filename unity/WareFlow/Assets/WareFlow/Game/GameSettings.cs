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
    /// colours and the developer tools; and Accessibility's high contrast, camera speed and pause while reading, and the
    /// level of each kind of sound. Read with the typed getters; changed with Set, which writes the file and tells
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

        // each setting's allowed values, made once (a params array at every read would allocate every frame)
        static readonly string[] LABEL_IDS = { "smart", "all", "off" }, CUTAWAY_IDS = { "auto", "on", "off" }, GRAPHICS_IDS = { "ultra", "high", "balanced", "low" },
            UPSCALER_IDS = UpscalerChoice.IDS, VEST_PALETTE_IDS = { "standard", "distinct" };

        public static string Labels => Str("labels", "smart", LABEL_IDS);
        public static string Cutaway => Str("cutaway", "auto", CUTAWAY_IDS);
        public static bool Sound => Bool("sound", true);
        public static float Volume => Mathf.Clamp01((float)Num("volume", 0.5));
        public static bool Ambience => Bool("ambience", true);
        public static bool DayNight => Bool("dayNight", true);
        public static bool Weather => Bool("weather", true);
        public static bool PauseForDecisions => Bool("pauseForDecisions", false);
        /// <summary>A summary of each day when it closes at midnight (HudOverlays).</summary>
        public static bool DayReport => Bool("dayReport", true);
        /// <summary>The bank's rescue loan (the simulation's LOAN): off, the first fall below the credit line ends the career, as it always has.</summary>
        public static bool RescueLoan => Bool("rescueLoan", false);
        public static int FrameCap => (int)Num("frameCap", 0) is int f && (f == 30 || f == 60) ? f : 0;
        public static bool ShowFps => Bool("showFps", false);
        /// <summary>A desktop game stops when you switch away (on by default, as the original desktop app).</summary>
        public static bool PauseInBackground => Bool("pauseInBackground", true);
        /// <summary>Check for updates: the GitHub copy's launch check (on unless turned off). The Steam copy ignores it and shows no line for it (UpdateCheck.Offered, BuildChannel).</summary>
        public static bool UpdateCheck => Bool("updateCheck", true);
        public static string UiScale => Str("uiScale", "standard", Accessibility.UI_SCALE_IDS);
        /// <summary>The Graphics preset (GraphicsQuality): Ultra, High, Balanced or Low.</summary>
        public static string Graphics => Str("graphics", "high", GRAPHICS_IDS);
        /// <summary>
        /// Upscaling (UpscalerChoice): auto, dlss (NVIDIA DLSS), fsr2 (AMD FSR 2), stp (Unity STP), fsr (AMD FSR 1) or off.
        /// "fsr" keeps its 2.2 meaning (FSR 1), so saved settings mean what they did; a choice this card cannot run plays as Auto.
        /// </summary>
        public static string Upscaler => Str("upscaler", "auto", UPSCALER_IDS);
        /// <summary>The world's resolution as a percentage of the display's when an upscaler is on.</summary>
        public static int RenderScale => (int)Num("renderScale", 100) is int r && Array.IndexOf(RENDER_SCALES, r) >= 0 ? r : 100;
        public static readonly int[] RENDER_SCALES = { 100, 77, 67, 59, 50 };
        /// <summary>How much the upscaler sharpens, 0 to 1.</summary>
        public static float Sharpness => Mathf.Clamp01((float)Num("sharpness", 0.5));

        /// <summary>The HUD's scale for the UI size setting (the original's UI_SCALE, and 125 % and 150 % beyond it: Accessibility.UI_SCALES).</summary>
        public static float UiScaleFactor => Accessibility.UiScaleFactor(UiScale);

        /// <summary>Edge scrolling: the view pans while the pointer rests at the edge of the screen (CameraRig).</summary>
        public static bool EdgePan => Bool("edgePan", false);
        /// <summary>Reduced motion as the player set it; <see cref="Calm"/> also hears the system's own setting.</summary>
        public static bool ReducedMotion => Bool("reducedMotion", false);
        /// <summary>Hi-vis vest colours in the world and the Staff tab: the standard set, or "distinct", told apart without colour vision.</summary>
        public static string VestPalette => Str("vestPalette", "standard", VEST_PALETTE_IDS);
        /// <summary>The developer tools (the debug panel), when this copy offers them (<see cref="DevToolsOffered"/>).</summary>
        public static bool DevTools => Bool("devTools", false);

        /// <summary>High contrast (Settings → Accessibility): the HUD's tokens take it when the HUD starts (Theme.UseHighContrast).</summary>
        public static bool HighContrast => Bool("highContrast", false);
        /// <summary>Camera speed: keyboard and edge panning, turning and zooming go this much faster, 0.5 to 2 (CameraRig).</summary>
        public static float CameraSpeed => (float)Accessibility.CameraSpeed(Num("cameraSpeed", 1));
        /// <summary>Pause while reading: the controls help, Settings over the game, the Goals page, the day report and the guided shift's cards to read stop the clock while they are open (Hud.WatchReadingPause).</summary>
        public static bool PauseWhileReading => Bool("pauseWhileReading", false);
        /// <summary>The level of the sounds placed in the world (doors, pallets, beepers), 0 to 1 under Volume (GameAudio).</summary>
        public static float WorldVolume => (float)Level("worldVolume");
        /// <summary>The level of the sounds in the ear (notices, warnings, cash, clicks), 0 to 1 under Volume (GameAudio).</summary>
        public static float AlertVolume => (float)Level("alertVolume");
        /// <summary>The level of the background bed (engines, motors, the yard, rain, rollers), 0 to 1 under Volume, with Ambience on (GameAudio).</summary>
        public static float AmbienceVolume => (float)Level("ambienceVolume");

        /// <summary>A sound level setting, 0 to 1 (full when it was never set).</summary>
        public static double Level(string key) => Accessibility.Level(Num(key, 1));

        static readonly string[] SLIDERS = { "volume", "sharpness", "worldVolume", "alertVolume", "ambienceVolume" };

        /// <summary>A setting a slider changes as it is dragged: the Settings card is not made again for it, which would drop the drag.</summary>
        public static bool FromSlider(string key) => Array.IndexOf(SLIDERS, key) >= 0;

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

        /// <summary>
        /// Change a setting (a bool, number or string) and tell the listeners at once; the file is written once the
        /// settings have been still for WRITE_DELAY seconds (WriteIfDue, each frame from GameRunner), and on quitting.
        /// Audit 2.10: every step of a slider's drag wrote the file and flushed it to the disk on the main thread (9 ms a
        /// write measured, dozens a drag).
        /// </summary>
        public static void Set(string key, JToken value)
        {
            Data[key] = value;
            dirtySince = Time.realtimeSinceStartup;
            if (key == "vestPalette") SyncVestPalette();
            Changed?.Invoke(key);
        }

        /// <summary>How long the settings stay still before they are written.</summary>
        const float WRITE_DELAY = 0.5f;

        /// <summary>When a change not yet written was made (realtimeSinceStartup), or -1 when the file is up to date.</summary>
        static float dirtySince = -1;

        /// <summary>Each frame: the file written once the settings have been still for WRITE_DELAY seconds.</summary>
        public static void WriteIfDue()
        {
            if (dirtySince >= 0 && Time.realtimeSinceStartup - dirtySince >= WRITE_DELAY) WriteNow();
        }

        /// <summary>The settings written now if a change is not yet on the disk (on quitting, and when due).</summary>
        public static void WriteNow()
        {
            if (dirtySince < 0) return;
            dirtySince = -1;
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
