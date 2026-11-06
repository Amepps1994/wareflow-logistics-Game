using System;
using System.Globalization;

namespace WareFlow.Game
{
    /// <summary>
    /// The world colours of the original `render/palette.ts`, by their names there (sRGB hex), and `Shade`: a bright
    /// industrial park in clean daylight, pale clad sheds with a charcoal base and slate roofs, grey asphalt yards with
    /// crisp paint, concrete aprons and floors, lawns and hedges, teal racking and conveyors, orange forklifts, and
    /// WareFlow's own blue for the brand.
    /// </summary>
    public static class P
    {
        /// <summary>A colour scaled by `f` (below 1 darker, above 1 lighter), as the original's shade().</summary>
        public static string Shade(string hex, double f)
        {
            int n = int.Parse(hex.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            int C(int v) => Math.Max(0, Math.Min(255, (int)Sim.JsMath.Round(v * f)));
            int r = C(n >> 16), g = C((n >> 8) & 255), b = C(n & 255);
            return $"#{((r << 16) | (g << 8) | b).ToString("x6", CultureInfo.InvariantCulture)}";
        }

        public const string background = "#eef0ee";
        public const string ground = "#d9ddcf";
        public const string sitePaving = "#a7abae";
        public const string apron = "#999ea3";
        public const string dockApron = "#c6c7c2";
        public const string road = "#8e9399";
        public const string roadEdge = "#7f848a";
        public const string sidewalk = "#d3d4cf";
        public const string curb = "#c2c3be";
        public const string grass = "#9fc585";
        public const string grassDark = "#86b06c";
        public const string laneWhite = "#f4f4ef";
        public const string laneYellow = "#f2c230";
        public const string stallLine = "#ecbc3c";
        public const string footpath = "#cfd1cc";
        public const string zoneBlue = "#c9d8ff";
        public const string wallBlue = "#2f5fd0";
        public const string wallBlueDark = "#2449a8";
        public const string wallBlueLight = "#5d84f6";
        public const string clad = "#e2e5e6";
        public const string cladRib = "#f1f2f2";
        public const string cladBase = "#4a5059";
        public const string coping = "#eef0f0";
        public const string wallGrey = "#b9bdc1";
        public const string wallGreyDark = "#878d94";
        public const string wallGreyLight = "#c9ccce";
        public const string roofGrey = "#a9afb6";
        public const string roofTrimGrey = "#8d949b";
        public const string trimNavy = "#2f353e";
        public const string roof = "#7b8592";
        public const string roofRib = "#8f99a5";
        public const string roofEdge = "#d9e0ec";
        public const string roofTrim = "#eceeee";
        public const string hvac = "#d3d6d8";
        public const string hvacDark = "#9aa0a6";
        public const string skylight = "#a3b3c0";
        public const string slab = "#b6b8b4";
        public const string floor = "#c7c9c6";
        public const string floorLine = "#f2c230";
        public const string door = "#e2e7ef";
        public const string doorDark = "#c3cad6";
        public const string doorSlat = "#9aa1a8";
        public const string shelter = "#2c3138";
        public const string bumper = "#1d2025";
        public const string leveler = "#8e959d";
        public const string rackUpright = "#1d6b62";
        public const string rackBeam = "#2a8f80";
        public const string rackDeck = "#b8bdc3";
        public const string charger = "#f4f6fa";
        public const string chargerScreen = "#1f9d62";
        public const string coldWall = "#f2f4f5";
        public const string coldDoor = "#7aa2ff";
        public const string hazard = "#f2c230";
        public const string hazardDark = "#2b2f3a";
        public const string conveyor = "#24786d";
        public const string walkway = "#a8d4b3";
        public const string floorWhite = "#f4f4ef";
        public const string fencePost = "#a7acb1";
        public const string fenceMesh = "#c3c7cb";
        public const string trunk = "#7a6552";
        public const string tree = "#5f9c48";
        public const string treeLight = "#7bb35a";
        public const string treeDark = "#4a8a3c";
        public const string hedge = "#4f8f3f";
        public const string hedgeLight = "#67a44e";
        public const string planter = "#b9b6ad";
        public const string office = "#eceeee";
        public const string officeTrim = "#c9cdd0";
        public const string window = "#4f7f86";
        public const string windowDark = "#2f5a62";
        public const string container1 = "#16a596";
        public const string container2 = "#2c58e0";
        public const string container3 = "#e9edf5";
        public const string cityBlock = "#eceeed";
        public const string cityWindow = "#b6c4cc";
        public const string water = "#a9caf2";
        public const string waterDeep = "#93b9ec";
        public const string quay = "#d2d4d0";
        public const string quayEdge = "#b4b7b3";
        public const string hull = "#2b3a63";
        public const string hullRed = "#c8473d";
        public const string craneBlue = "#2c58e0";
        public const string craneWhite = "#eef2f9";
        public const string trailerWhite = "#f3f5f9";
        public const string highway = "#999ea4";
        public const string barrier = "#e2e4e3";
        public const string truckWhite = "#f7f8fb";
        public const string truckGrey = "#cfd3d8";
        public const string truckDark = "#2b313d";
        public const string glass = "#1d2533";
        public const string cabGlass = "#2e4a52";
        public const string mirror = "#9fb3bf";
        public const string tyre = "#262b35";
        public const string rim = "#8f98a8";
        public const string hub = "#b9c0cc";
        public const string headlight = "#fff6d6";
        public const string taillight = "#e2483e";
        public const string amber = "#ffb020";
        public const string plate = "#fbfcfe";
        public const string tractorOrange = "#f07f1d";
        public const string tractorOrangeDark = "#c75f14";
        public const string bayPaint = "#f2c230";
        public const string forkliftBody = "#f08a1c";
        public const string forkliftTrim = "#d06d12";
        public const string forkliftDark = "#2a2e35";
        public const string forkliftSeat = "#3a414f";
        public const string fork = "#4a5161";
        public const string palletWood = "#c99a63";
        public const string palletWoodDark = "#a87c4b";
        public const string carton = "#d6a96d";
        public const string cartonTape = "#b88a50";
        public const string crate = "#2f60e6";
        public const string crateRim = "#5d85f0";
        public const string wrap = "#a9cdf2";
        public const string bottleCap = "#2f60e6";
        public const string drum = "#8e98ab";
        public const string frozen = "#eef4fb";
        public const string frozenBand = "#3b78e7";
        public const string select = "#2f6bff";
        public const string hover = "#8fb1ff";
        public const string route = "#2f6bff";
        public const string pinBlue = "#2f6bff";
        public const string pinAmber = "#f0a020";
        public const string pinRed = "#e0483e";
    }
}
