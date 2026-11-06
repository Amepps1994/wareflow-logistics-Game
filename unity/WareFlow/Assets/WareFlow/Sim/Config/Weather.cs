using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    public enum Season { autumn, winter, spring, summer }

    public sealed class WeatherKindDef
    {
        public string label;
        /// <summary>The notice when it sets in, and the chip's tooltip. Empty for weather that changes nothing.</summary>
        public string effect;
        /// <summary>Speed multipliers at full intensity (1 = no change): trucks on the public road, in the yard, reversing onto a dock; people walking outdoors; forklift battery drain.</summary>
        public double road;
        public double yard;
        public double docking;
        public double walk;
        public double battery;
        /// <summary>Game minutes a truck due during it loses on the way (booked to the "weather" delay cause), at full intensity.</summary>
        public double roadDelay;
    }

    /// <summary>How often a season brings each kind (chance per day of at least one spell), and its midday temperature range (°C).</summary>
    public sealed class SeasonDef
    {
        public double overcast;
        public double rain;
        /// <summary>Chance of a second shower on a rainy day.</summary>
        public double showers;
        public double fog;
        public double snow;
        public double heat;
        public double[] tempC;
    }

    /// <summary>
    /// Weather (the original `config/weather.ts`): what each kind does to the site, how often each season brings it,
    /// and the calendar the seasons follow. The site clock starts in October; a month is a week of game days, so a
    /// career sees the seasons turn (a year is 84 game days). Weather only ever slows things, and never indoors.
    /// </summary>
    public static class Weather
    {
        public static readonly string[] MONTHS = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };

        /// <summary>The calendar: the career opens in October (0-based month 9) and every game week is a month.</summary>
        public static class CALENDAR
        {
            public const int startMonth = 9;
            public const int daysPerMonth = 7;
        }

        /// <summary>0-based month of a game day (1-based).</summary>
        public static int MonthOf(int day) => (CALENDAR.startMonth + (int)Math.Floor((Math.Max(1, day) - 1) / (double)CALENDAR.daysPerMonth)) % 12;

        public static Season SeasonOf(int day)
        {
            int m = MonthOf(day);
            if (m >= 11 || m <= 1) return Season.winter;
            if (m <= 4) return Season.spring;
            if (m <= 7) return Season.summer;
            return Season.autumn;
        }

        static WeatherKindDef K(string label, string effect, double road, double yard, double docking, double walk, double battery, double roadDelay) =>
            new WeatherKindDef { label = label, effect = effect, road = road, yard = yard, docking = docking, walk = walk, battery = battery, roadDelay = roadDelay };

        public static readonly Dictionary<WeatherKind, WeatherKindDef> WEATHER_KINDS = new Dictionary<WeatherKind, WeatherKindDef>
        {
            [WeatherKind.clear] = K("Clear", "", 1, 1, 1, 1, 1, 0),
            [WeatherKind.overcast] = K("Overcast", "", 1, 1, 1, 1, 1, 0),
            [WeatherKind.rain] = K("Rain", "Trucks run slower on the wet road and reverse onto the docks more carefully; deliveries arrive a few minutes late.", 0.88, 0.95, 0.88, 0.94, 1, 5),
            [WeatherKind.fog] = K("Fog", "Trucks crawl on the road and take their time onto the docks; deliveries arrive late until it lifts.", 0.72, 0.9, 0.82, 1, 1, 11),
            [WeatherKind.snow] = K("Snow", "Trucks are slow on the road and the icy apron, deliveries arrive well behind time, and everyone walks with care.", 0.62, 0.82, 0.7, 0.84, 1.1, 16),
            [WeatherKind.heat] = K("Heatwave", "Forklift batteries run down faster with the fans on, and the crews walk slower in the heat.", 1, 1, 1, 0.92, 1.15, 0),
        };

        static SeasonDef S(double overcast, double rain, double showers, double fog, double snow, double heat, double lo, double hi) =>
            new SeasonDef { overcast = overcast, rain = rain, showers = showers, fog = fog, snow = snow, heat = heat, tempC = new[] { lo, hi } };

        public static readonly Dictionary<Season, SeasonDef> SEASONS = new Dictionary<Season, SeasonDef>
        {
            [Season.autumn] = S(0.45, 0.45, 0.5, 0.3, 0, 0, 7, 15),
            [Season.winter] = S(0.55, 0.3, 0.35, 0.25, 0.3, 0, -2, 7),
            [Season.spring] = S(0.35, 0.4, 0.6, 0.15, 0.04, 0.05, 6, 16),
            [Season.summer] = S(0.25, 0.25, 0.5, 0.05, 0, 0.25, 15, 27),
        };

        public static class WEATHER
        {
            /// <summary>Game hours: when fog comes down and how long it lasts; how long rain, snow and a heatwave last; when a heatwave peaks.</summary>
            public static readonly double[] fogStart = { 4.5, 7.5 };
            public static readonly double[] fogHours = { 1.5, 4 };
            public static readonly double[] rainHours = { 1, 5 };
            public static readonly double[] snowHours = { 2, 8 };
            public static readonly double[] heatStart = { 11.5, 13.5 };
            public static readonly double[] heatHours = { 3.5, 6 };
            /// <summary>A truck due within this long (sim seconds) during rain, fog or snow is given its road delay, like a live traffic report.</summary>
            public const double delayHorizon = 25 * Balance.SIM_SECONDS_PER_GAME_MINUTE;
            /// <summary>The forecast the top bar shows runs this far ahead (game hours).</summary>
            public const double forecastHours = 24;
            /// <summary>Spells shorter than this (game minutes) are dropped when they are clipped by a neighbour.</summary>
            public const double minSpellMinutes = 30;
        }
    }
}
