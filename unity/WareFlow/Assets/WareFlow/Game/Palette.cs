using System.Collections.Generic;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// World colours (the original `render/palette.ts`, sRGB hex) and one shared material per colour: a bright industrial
    /// park in clean daylight, pale clad sheds with a charcoal base, grey asphalt yards, concrete floors, teal racking,
    /// orange forklifts and WareFlow's own blue.
    /// </summary>
    public static class Palette
    {
        public const string ground = "#d9ddcf";
        public const string sitePaving = "#a7abae";
        public const string apron = "#999ea3";
        public const string dockApron = "#c6c7c2";
        public const string road = "#8e9399";
        public const string grass = "#9fc585";
        public const string laneYellow = "#f2c230";
        public const string wallBlue = "#2f5fd0";
        public const string clad = "#e2e5e6";
        public const string cladBase = "#4a5059";
        public const string slab = "#b6b8b4";
        public const string floor = "#c7c9c6";
        public const string shelter = "#2c3138";
        public const string doorSlat = "#9aa1a8";
        public const string rackUpright = "#1d6b62";
        public const string rackBeam = "#2a8f80";
        public const string rackDeck = "#b8bdc3";
        public const string charger = "#f4f6fa";
        public const string forklift = "#f28c28";
        public const string forkliftDark = "#2b2f3a";
        public const string fork = "#3a3f47";
        public const string cab = "#2f5fd0";
        public const string trailer = "#f2f3f4";
        public const string carton = "#c99a5b";
        public const string cartonDamaged = "#b8503a";
        public const string cage = "#8f99a5";
        public const string vest = "#f2c230";
        public const string sortLane = "#c9d8ff";
        public const string stageLane = "#f2c230";

        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        static Shader lit;

        public static Color Hex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.magenta;

        /// <summary>The shared lit material of a colour (URP Lit; the built-in Standard shader where URP is missing).</summary>
        public static Material Mat(string hex)
        {
            if (cache.TryGetValue(hex, out var m) && m != null) return m;
            if (lit == null) lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            m = new Material(lit) { name = $"WareFlow {hex}" };
            var c = Hex(hex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.2f);
            cache[hex] = m;
            return m;
        }
    }
}
