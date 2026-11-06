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
    /// pausing in the background, the update check and the size of the HUD. Read with the typed getters; changed with Set,
    /// which writes the file and tells whoever listens.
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

        /// <summary>Change a setting (a bool, number or string), write the file and tell the listeners.</summary>
        public static void Set(string key, JToken value)
        {
            Data[key] = value;
            try
            {
                Directory.CreateDirectory(GameRunner.SaveDir);
                File.WriteAllText(FilePath, Data.ToString());
            }
            catch (Exception e)
            {
                Debug.LogWarning($"WareFlow: settings could not be written ({e.Message}).");
            }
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
