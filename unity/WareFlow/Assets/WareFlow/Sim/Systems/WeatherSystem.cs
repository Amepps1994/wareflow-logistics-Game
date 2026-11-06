using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Weather;

namespace WareFlow.Sim.Systems
{
    public struct WeatherNow
    {
        public WeatherKind kind;
        public double intensity;
        public double? until;
    }

    /// <summary>What the weather does to the site right now (speed multipliers; 1 = as in fine weather).</summary>
    public sealed class WeatherFx
    {
        public WeatherKind kind = WeatherKind.clear;
        public double intensity = 1;
        public double road = 1;
        public double yard = 1;
        public double docking = 1;
        public double walk = 1;
        public double battery = 1;
    }

    /// <summary>
    /// WeatherSystem (the original `systems/weatherSystem.ts`): each site's weather, a day ahead. Every game day gets a
    /// plan of spells drawn from its season with a generator of its own (seeded from the career's seed, the site and
    /// the day), so it never disturbs the game's main random stream. What the weather does is read by the simulation
    /// context; a truck due in rain, fog or snow is given a road delay shortly before it arrives.
    /// </summary>
    public static class WeatherSystem
    {
        const double SIM_SECONDS_PER_HOUR = 3600 / GAME_SECONDS_PER_SIM_SECOND;

        public static WeatherState EmptyWeather() => new WeatherState { spells = new List<WeatherSpell>(), plannedToDay = 0, tempC = 12, current = WeatherKind.clear };

        /// <summary>Sim time at which a game day (1-based) begins: midnight on the site clock.</summary>
        public static double DayStartTime(int day) => (day - 1) * DAY_SIM_SECONDS - SHIFT_START_HOUR * SIM_SECONDS_PER_HOUR;

        /// <summary>A small generator of its own for one site-day (mulberry32 over a hash of the seed, the site and the day).</summary>
        static Func<double> DayRandom(int seed, string siteId, int day)
        {
            unchecked
            {
                int h = (int)(2166136261u ^ (uint)seed);
                for (int i = 0; i < siteId.Length; i++) h = (h ^ siteId[i]) * 16777619;
                h = (h ^ (day * (int)0x9e3779b1)) * (int)2246822519u;
                int a = h;
                return () => Rng.Next(ref a);
            }
        }

        /// <summary>The spells of one game day, in order, covering it from midnight to midnight, and its midday temperature.</summary>
        public static (List<WeatherSpell> spells, double tempC) PlanDay(int seed, string siteId, int day)
        {
            var r = DayRandom(seed, siteId, day);
            double Range(double lo, double hi) => lo + (hi - lo) * r();
            double start = DayStartTime(day);
            double end = start + DAY_SIM_SECONDS;
            double At(double hour) => start + hour * SIM_SECONDS_PER_HOUR;
            var season = SEASONS[SeasonOf(day)];
            double tempC = MathUtil.Round(Range(season.tempC[0], season.tempC[1]));
            var @base = r() < season.overcast ? WeatherKind.overcast : WeatherKind.clear;
            var episodes = new List<WeatherSpell>();
            void Episode(WeatherKind kind, double from, double hours, double intensity) =>
                episodes.Add(new WeatherSpell { kind = kind, from = Math.Max(start, from), to = Math.Min(end, from + hours * SIM_SECONDS_PER_HOUR), intensity = MathUtil.Round(intensity * 100) / 100 });
            // fog comes down before dawn and burns off in the morning (the arguments are drawn in the order JavaScript evaluates them)
            if (r() < season.fog)
            {
                double from = At(Range(WEATHER.fogStart[0], WEATHER.fogStart[1]));
                double hours = Range(WEATHER.fogHours[0], WEATHER.fogHours[1]);
                Episode(WeatherKind.fog, from, hours, Range(0.5, 1));
            }
            // snow takes the place of rain on a cold day; rain comes at any hour, sometimes twice
            if (r() < season.snow && tempC <= 3)
            {
                double from = At(Range(0, 20));
                double hours = Range(WEATHER.snowHours[0], WEATHER.snowHours[1]);
                Episode(WeatherKind.snow, from, hours, Range(0.4, 1));
            }
            else if (r() < season.rain)
            {
                double from = At(Range(0, 22));
                double hours = Range(WEATHER.rainHours[0], WEATHER.rainHours[1]);
                Episode(WeatherKind.rain, from, hours, Range(0.3, 1));
                if (r() < season.showers)
                {
                    double from2 = At(Range(0, 22));
                    double hours2 = Range(1, 2.5);
                    Episode(WeatherKind.rain, from2, hours2, Range(0.3, 0.8));
                }
            }
            // a heatwave is an afternoon on a hot day
            if (r() < season.heat && tempC >= season.tempC[1] - 4)
            {
                double from = At(Range(WEATHER.heatStart[0], WEATHER.heatStart[1]));
                double hours = Range(WEATHER.heatHours[0], WEATHER.heatHours[1]);
                Episode(WeatherKind.heat, from, hours, Range(0.5, 1));
            }
            // the earlier spell keeps its time where two overlap; a sliver left over is dropped
            episodes.StableSort((a, b) => a.from - b.from);
            var kept = new List<WeatherSpell>();
            double minLen = WEATHER.minSpellMinutes * SIM_SECONDS_PER_GAME_MINUTE;
            foreach (var e in episodes)
            {
                var prev = kept.Count > 0 ? kept[kept.Count - 1] : null;
                if (prev != null && e.from < prev.to) e.from = prev.to;
                if (e.to - e.from >= minLen) kept.Add(e);
            }
            // the base weather fills the day around them
            var spells = new List<WeatherSpell>();
            double cursor = start;
            foreach (var e in kept)
            {
                if (e.from - cursor >= minLen) spells.Add(new WeatherSpell { kind = @base, from = cursor, to = e.from, intensity = 1 });
                else if (spells.Count > 0) spells[spells.Count - 1].to = e.from;
                else e.from = cursor;
                spells.Add(e);
                cursor = e.to;
            }
            if (end - cursor >= minLen || spells.Count == 0) spells.Add(new WeatherSpell { kind = @base, from = cursor, to = end, intensity = 1 });
            else spells[spells.Count - 1].to = end;
            return (spells, tempC);
        }

        /// <summary>Plan today and tomorrow if they are not planned yet, and let go of the days before yesterday.</summary>
        public static void EnsurePlanned(GameState s)
        {
            var w = s.weather ??= EmptyWeather();
            int today = Format.DayOf(s.time);
            if (w.plannedToDay < today - 1)
            {
                // a save from before weather, or far ahead of its plan: start afresh from today
                w.spells = new List<WeatherSpell>();
                w.plannedToDay = today - 1;
            }
            while (w.plannedToDay < today + 1)
            {
                int day = w.plannedToDay + 1;
                var plan = PlanDay(s.seed, s.siteId, day);
                w.spells.AddRange(plan.spells);
                if (day == today) w.tempC = plan.tempC;
                w.plannedToDay = day;
            }
            if (w.plannedToDay == today && !w.spells.Any(sp => sp.from <= s.time && s.time < sp.to)) w.tempC = PlanDay(s.seed, s.siteId, today).tempC;
            double keepFrom = DayStartTime(today - 1);
            if (w.spells.Count > 0 && w.spells[0].to <= keepFrom) w.spells = w.spells.Filter(sp => sp.to > keepFrom);
        }

        /// <summary>The spell under way at a sim time, or null for clear weather before the plan begins.</summary>
        public static WeatherSpell SpellAt(GameState s, double time)
        {
            var w = s.weather;
            if (w == null) return null;
            foreach (var sp in w.spells) if (sp.from <= time && time < sp.to) return sp;
            return null;
        }

        /// <summary>The weather now: its kind and intensity (1 for clear skies).</summary>
        public static WeatherNow CurrentWeather(GameState s)
        {
            var sp = SpellAt(s, s.time);
            return sp != null ? new WeatherNow { kind = sp.kind, intensity = sp.intensity, until = sp.to } : new WeatherNow { kind = WeatherKind.clear, intensity = 1, until = null };
        }

        static readonly WeatherFx FINE = new WeatherFx();

        /// <summary>What the weather does to the site right now; a spell's effect scales with its intensity.</summary>
        public static WeatherFx WeatherEffects(GameState s)
        {
            var sp = SpellAt(s, s.time);
            if (sp == null) return FINE;
            var k = WEATHER_KINDS[sp.kind];
            double F(double v) => 1 - (1 - v) * sp.intensity;
            return new WeatherFx { kind = sp.kind, intensity = sp.intensity, road = F(k.road), yard = F(k.yard), docking = F(k.docking), walk = F(k.walk), battery = F(k.battery) };
        }

        /// <summary>Game minutes a truck due during the spell loses on the road.</summary>
        public static double RoadDelayMinutes(WeatherSpell sp)
        {
            var def = WEATHER_KINDS[sp.kind];
            return def.roadDelay > 0 ? Math.Max(2, MathUtil.Round(def.roadDelay * sp.intensity)) : 0;
        }

        static readonly Dictionary<WeatherKind, string> SET_IN = new Dictionary<WeatherKind, string>
        {
            [WeatherKind.clear] = "The sky has cleared",
            [WeatherKind.overcast] = "It has clouded over",
            [WeatherKind.rain] = "Rain has set in",
            [WeatherKind.fog] = "Fog has come down",
            [WeatherKind.snow] = "Snow is falling",
            [WeatherKind.heat] = "A heatwave this afternoon",
        };

        static readonly Dictionary<WeatherKind, string> PASSED = new Dictionary<WeatherKind, string>
        {
            [WeatherKind.clear] = "",
            [WeatherKind.overcast] = "",
            [WeatherKind.rain] = "The rain has stopped",
            [WeatherKind.fog] = "The fog has lifted",
            [WeatherKind.snow] = "The snow has stopped",
            [WeatherKind.heat] = "The heat has broken",
        };

        static void Announce(SimContext ctx, WeatherSpell sp, WeatherKind before)
        {
            var kind = sp?.kind ?? WeatherKind.clear;
            var def = WEATHER_KINDS[kind];
            if (def.effect != "")
            {
                // weather that changes the game is worth a toast, with when it should pass
                Helpers.Notify(ctx, NotificationSeverity.info, SET_IN[kind], def.effect + (sp != null ? $" It should pass by about {Format.ClockString(sp.to)}." : ""), null, true);
            }
            else if (WEATHER_KINDS[before].effect != "")
            {
                // its passing is routine news (the bell's Earlier list)
                Helpers.Notify(ctx, NotificationSeverity.info, PASSED[before], "Trucks and the crews are back to their usual pace.", null, false);
            }
        }

        /// <summary>A truck due during the spell shortly arrives late by its road delay, as a traffic report would say.</summary>
        static void DelayTrucks(SimContext ctx, WeatherSpell sp)
        {
            var s = ctx.s;
            double minutes = RoadDelayMinutes(sp);
            if (minutes == 0) return;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (t.spawned || (t.status != TruckStatus.scheduled && t.status != TruckStatus.delayed) || (t.weatherMinutes ?? 0) != 0) continue;
                if (t.spawnAt - s.time > WEATHER.delayHorizon || t.spawnAt < sp.from || t.spawnAt >= sp.to) continue;
                ApplyRoadDelay(s, t, minutes);
            }
        }

        public static void ApplyRoadDelay(GameState s, Truck t, double minutes)
        {
            double delay = minutes * SIM_SECONDS_PER_GAME_MINUTE;
            t.weatherMinutes = minutes;
            t.spawnAt += delay;
            t.eta += delay;
            t.status = TruckStatus.delayed;
            var sh = s.shipments[t.shipmentId];
            if (sh != null) sh.eta = t.eta;
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            EnsurePlanned(s);
            var sp = SpellAt(s, s.time);
            var kind = sp?.kind ?? WeatherKind.clear;
            if (kind != s.weather.current)
            {
                Announce(ctx, sp, s.weather.current);
                s.weather.current = kind;
            }
            if (sp != null) DelayTrucks(ctx, sp);
        }
    }
}
