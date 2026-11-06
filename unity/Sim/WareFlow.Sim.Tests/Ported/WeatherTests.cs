using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Weather;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/weather.test.ts: the calendar, the planned weather (systems/weatherSystem), its effects and its notices.</summary>
    public class WeatherTests
    {
        static WeatherSpell Spell(WeatherKind kind, double from, double to, double intensity = 1) => new WeatherSpell { kind = kind, from = from, to = to, intensity = intensity };

        static List<WeatherSpell> Spells(params WeatherSpell[] spells) => new List<WeatherSpell>(spells);

        /// <summary>JSON.stringify of a value as the game's JSON writes it.</summary>
        static string Str(object v) => Stringify(v);

        /// <summary>JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))).</summary>
        static JObject SaveOf(GameState s) => JObject.Parse(SaveSystem.Serialize(SaveSystem.MakeSaveFile(s, new JObject())));

        [Fact(DisplayName = "the calendar opens in October and a game week is a month, so the seasons turn through a career")]
        public void TheCalendarOpensInOctoberAndAGameWeekIsAMonth()
        {
            Assert.Equal(9, MonthOf(1));
            Assert.Equal(Season.autumn, SeasonOf(1));
            Assert.Equal(10, MonthOf(CALENDAR.daysPerMonth + 1));
            Assert.Equal(Season.winter, SeasonOf(2 * CALENDAR.daysPerMonth + 1)); // December
            Assert.Equal(Season.autumn, SeasonOf(12 * CALENDAR.daysPerMonth + 1)); // a year on
            Assert.Equal(Season.summer, SeasonOf(9 * CALENDAR.daysPerMonth + 1)); // July
        }

        [Fact(DisplayName = "a day is planned from midnight to midnight with no gaps, the same for the same career and different for another")]
        public void ADayIsPlannedFromMidnightToMidnightWithNoGaps()
        {
            for (int day = 1; day <= 120; day++)
            {
                var (spells, tempC) = WeatherSystem.PlanDay(20481, "southfield", day);
                Assert.True(spells[0].from == WeatherSystem.DayStartTime(day), $"day {day} starts at midnight");
                Assert.True(spells[spells.Count - 1].to == WeatherSystem.DayStartTime(day) + DAY_SIM_SECONDS, $"day {day} ends at midnight");
                for (int i = 1; i < spells.Count; i++) Assert.True(spells[i].from == spells[i - 1].to, $"day {day}: no gap or overlap");
                foreach (var sp in spells)
                {
                    Assert.True(sp.to > sp.from);
                    Assert.True(sp.intensity > 0 && sp.intensity <= 1);
                }
                var season = SEASONS[SeasonOf(day)];
                Assert.True(tempC >= season.tempC[0] && tempC <= season.tempC[1]);
                if (spells.Any(sp => sp.kind == WeatherKind.snow)) Assert.True(tempC <= 3, "snow only on a cold day");
            }
            Assert.Equal(Str(Plan(20481, "southfield", 3)), Str(Plan(20481, "southfield", 3)));
            string a = Str(Enumerable.Range(1, 30).Select(d => Plan(20481, "southfield", d)).ToList());
            string b = Str(Enumerable.Range(1, 30).Select(d => Plan(777, "southfield", d)).ToList());
            string c = Str(Enumerable.Range(1, 30).Select(d => Plan(20481, "riverside", d)).ToList());
            Assert.NotEqual(a, b); // another seed, other weather
            Assert.NotEqual(a, c); // another site, other weather
        }

        /// <summary>planDay's `{ spells, tempC }`.</summary>
        static JObject Plan(int seed, string siteId, int day)
        {
            var (spells, tempC) = WeatherSystem.PlanDay(seed, siteId, day);
            return new JObject { ["spells"] = Tok(spells), ["tempC"] = tempC };
        }

        static JToken Tok(object v) => JToken.Parse(Stringify(v));

        [Fact(DisplayName = "over a season every kind of weather turns up, and winter brings snow")]
        public void OverASeasonEveryKindOfWeatherTurnsUpAndWinterBringsSnow()
        {
            var seen = new HashSet<WeatherKind>();
            for (int day = 1; day <= 84; day++) foreach (var sp in WeatherSystem.PlanDay(20481, "southfield", day).spells) seen.Add(sp.kind);
            foreach (var kind in WEATHER_KINDS.Keys) Assert.True(seen.Contains(kind), $"{kind} appears in a year");
            var winter = new HashSet<WeatherKind>();
            for (int day = 15; day <= 35; day++) foreach (var sp in WeatherSystem.PlanDay(20481, "southfield", day).spells) winter.Add(sp.kind);
            Assert.Contains(WeatherKind.snow, winter);
            Assert.DoesNotContain(WeatherKind.heat, winter);
        }

        [Fact(DisplayName = "the plan keeps today and tomorrow, and the game draws the same random numbers whatever the weather")]
        public void ThePlanKeepsTodayAndTomorrowAndTheGameDrawsTheSameRandomNumbersWhateverTheWeather()
        {
            var h = Create();
            Quiet(h.s);
            int rng = h.s.rng;
            h.Run(1);
            Assert.Equal(2, h.s.weather.plannedToDay); // today and tomorrow
            Assert.Equal(WeatherSystem.DayStartTime(1), h.s.weather.spells[0].from);
            Assert.NotNull(WeatherSystem.SpellAt(h.s, h.s.time)); // a spell covers now
            Assert.Equal(rng, h.s.rng); // planning the weather never touches the main random stream
            // a day on: yesterday is kept, the day before is let go
            h.s.time = WeatherSystem.DayStartTime(3) + 10;
            WeatherSystem.EnsurePlanned(h.s);
            Assert.Equal(4, h.s.weather.plannedToDay);
            Assert.Equal(WeatherSystem.DayStartTime(2), h.s.weather.spells[0].from); // yesterday stays, the day before goes
        }

        [Fact(DisplayName = "rain, fog and snow slow the road, the yard and the docking by their intensity; a heatwave drains batteries")]
        public void RainFogAndSnowSlowTheRoadTheYardAndTheDockingByTheirIntensity()
        {
            var h = Create();
            Quiet(h.s);
            double t = h.s.time;
            h.s.weather.spells = Spells(Spell(WeatherKind.fog, t - 10, t + 1000, 1));
            var fx = WeatherSystem.WeatherEffects(h.s);
            Assert.Equal(WeatherKind.fog, fx.kind);
            Assert.Equal(WEATHER_KINDS[WeatherKind.fog].road, fx.road);
            var m = SimContext.ComputeModifiers(h.s, h.L());
            Assert.Equal(WEATHER_KINDS[WeatherKind.fog].road, m.roadSpeed);
            Assert.Equal(WEATHER_KINDS[WeatherKind.fog].docking, m.docking);
            h.s.weather.spells = Spells(Spell(WeatherKind.snow, t - 10, t + 1000, 0.5));
            fx = WeatherSystem.WeatherEffects(h.s);
            Assert.True(Math.Abs(fx.road - (1 - (1 - WEATHER_KINDS[WeatherKind.snow].road) * 0.5)) < 1e-9, "half intensity, half the slowdown");
            Assert.True(fx.walk < 1 && fx.walk > WEATHER_KINDS[WeatherKind.snow].walk);
            h.s.weather.spells = Spells(Spell(WeatherKind.heat, t - 10, t + 1000, 1));
            m = SimContext.ComputeModifiers(h.s, h.L());
            Assert.Equal(WEATHER_KINDS[WeatherKind.heat].battery, m.batteryDrain);
            Assert.Equal(1, m.roadSpeed);
            h.s.weather.spells = Spells(Spell(WeatherKind.clear, t - 10, t + 1000, 1));
            m = SimContext.ComputeModifiers(h.s, h.L());
            Assert.Equal(1, m.roadSpeed);
            Assert.Equal(1, m.docking);
            Assert.Equal(1, m.batteryDrain);
        }

        [Fact(DisplayName = "a truck due in fog arrives late and the time is booked to the weather when it checks in")]
        public void ATruckDueInFogArrivesLateAndTheTimeIsBookedToTheWeatherWhenItChecksIn()
        {
            var h = Create();
            Quiet(h.s);
            double t = h.s.time;
            h.s.weather.spells = Spells(Spell(WeatherKind.fog, t - 10, t + 3000, 1));
            h.s.weather.plannedToDay = 1000000;
            var shipment = h.s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { etaMinutes = 12, pallets = 4 })];
            var truck = h.s.trucks[shipment.truckId];
            Assert.False(truck.spawned); // a truck is booked and still on its way
            double eta = truck.eta;
            WeatherSystem.Run(h.Ctx());
            Assert.Equal(WEATHER_KINDS[WeatherKind.fog].roadDelay, truck.weatherMinutes);
            Assert.Equal(TruckStatus.delayed, truck.status);
            Assert.Equal(eta + WEATHER_KINDS[WeatherKind.fog].roadDelay * SIM_SECONDS_PER_GAME_MINUTE, truck.eta);
            Assert.Equal(truck.eta, h.s.shipments[truck.shipmentId].eta); // tracking shows the new arrival
            WeatherSystem.Run(h.Ctx());
            Assert.Equal(eta + WEATHER_KINDS[WeatherKind.fog].roadDelay * SIM_SECONDS_PER_GAME_MINUTE, truck.eta); // delayed once only
            Assert.True(h.Run(600, () => truck.checkedIn), "it arrives and checks in");
            var delays = h.s.shipments[truck.shipmentId].delays;
            Assert.Equal(WEATHER_KINDS[WeatherKind.fog].roadDelay, JsMath.Round((delays.TryGetValue(DelayCause.weather, out var w) ? w : 0) / SIM_SECONDS_PER_GAME_MINUTE)); // booked to the weather
        }

        [Fact(DisplayName = "a spell under way is announced once, with when it should pass, and its passing goes to the bell quietly")]
        public void ASpellUnderWayIsAnnouncedOnceWithWhenItShouldPassAndItsPassingGoesToTheBellQuietly()
        {
            var h = Create();
            Quiet(h.s);
            double t = h.s.time;
            h.s.weather.spells = Spells(Spell(WeatherKind.rain, t - 1, t + 60, 0.8), Spell(WeatherKind.clear, t + 60, t + 1e6, 1));
            h.s.weather.plannedToDay = 1000000;
            h.s.weather.current = WeatherKind.clear;
            h.sim.DrainEffects();
            h.sim.Tick();
            var set = h.s.notifications.FindFirst(n => n.title == "Rain has set in");
            Assert.NotNull(set); // announced
            Assert.Contains("should pass by about", set.body);
            Assert.True(h.sim.DrainEffects().Any(e => e is ToastEffect te && te.title == "Rain has set in"), "as a toast");
            h.Run(2);
            Assert.Equal(1, h.s.notifications.Count(n => n.title == "Rain has set in")); // once
            h.s.time = t + 61;
            h.sim.DrainEffects();
            h.sim.Tick();
            Assert.Equal(WeatherKind.clear, h.s.weather.current);
            Assert.True(h.s.notifications.Any(n => n.title == "The rain has stopped"));
            Assert.False(h.sim.DrainEffects().Any(e => e is ToastEffect te && te.title == "The rain has stopped"), "quietly");
        }

        [Fact(DisplayName = "the top bar view says what the weather is doing, until when, and what comes next")]
        public void TheTopBarViewSaysWhatTheWeatherIsDoingUntilWhenAndWhatComesNext()
        {
            var h = Create();
            Quiet(h.s);
            double t = h.s.time;
            h.s.weather.spells = Spells(
                Spell(WeatherKind.clear, WeatherSystem.DayStartTime(1), t + 120, 1),
                Spell(WeatherKind.fog, t + 120, t + 1200, 0.7),
                Spell(WeatherKind.overcast, t + 1200, WeatherSystem.DayStartTime(2), 1),
                Spell(WeatherKind.rain, WeatherSystem.DayStartTime(2), WeatherSystem.DayStartTime(2) + 600, 1),
                Spell(WeatherKind.clear, WeatherSystem.DayStartTime(2) + 600, WeatherSystem.DayStartTime(3), 1));
            h.s.weather.plannedToDay = 2;
            h.s.weather.tempC = 11;
            var v = SiteViews.WeatherOf(h.s);
            Assert.Equal(WeatherKind.clear, v.kind);
            Assert.Equal("Clear", v.label);
            Assert.Equal("October", v.month);
            Assert.Equal(11, v.tempC);
            Assert.Equal(WeatherKind.fog, v.next?.kind);
            Assert.Equal("08:20", v.next?.at);
            Assert.Equal(false, v.next?.tomorrow);
            Assert.True(v.lines.Count >= 4);
            Assert.Equal(true, v.lines.FindFirst(l => l.kind == WeatherKind.rain)?.tomorrow);
            h.s.time = t + 130;
            var now = SiteViews.WeatherOf(h.s);
            Assert.Equal(WeatherKind.fog, now.kind);
            Assert.Equal("11:20", now.until);
            Assert.Equal(WeatherKind.rain, now.next?.kind);
            Assert.Equal(true, now.next?.tomorrow);
            Assert.True(now.effect.Length > 0);
            var cw = WeatherSystem.CurrentWeather(h.s);
            Assert.Equal(WeatherKind.fog, cw.kind);
            Assert.Equal(0.7, cw.intensity);
            Assert.Equal(t + 1200, cw.until);
        }

        [Fact(DisplayName = "the weather survives a save, and a save from before weather starts a plan when it loads")]
        public void TheWeatherSurvivesASaveAndASaveFromBeforeWeatherStartsAPlanWhenItLoads()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(2);
            string before = Str(h.s.weather);
            var file = SaveOf(h.s);
            var res = SaveSystem.RestoreSave(file.DeepClone());
            Assert.NotNull(res);
            Assert.Equal(before, Str(res.state.weather));
            // a save without it
            var raw = (JObject)file.DeepClone();
            ((JObject)raw["state"]).Remove("weather");
            raw["version"] = 9;
            var old = SaveSystem.RestoreSave(raw);
            Assert.NotNull(old);
            Assert.Empty(old.state.weather.spells);
            WeatherSystem.EnsurePlanned(old.state);
            Assert.NotNull(WeatherSystem.SpellAt(old.state, old.state.time)); // planned from the day it is loaded
            // a truck delayed by the weather keeps its minutes
            var t2 = Create();
            Quiet(t2.s);
            var truck = t2.s.trucks[t2.s.shipments[ScheduleSystem.ScheduleInbound(t2.Ctx(), new InboundOpts { etaMinutes = 30, pallets = 4 })].truckId];
            WeatherSystem.ApplyRoadDelay(t2.s, truck, 7);
            var again = SaveSystem.RestoreSave(SaveOf(t2.s));
            Assert.Equal(7, again?.state.trucks[truck.id]?.weatherMinutes);
        }
    }
}
