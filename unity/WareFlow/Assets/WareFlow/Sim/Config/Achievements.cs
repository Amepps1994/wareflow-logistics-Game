namespace WareFlow.Sim.Config
{
    /// <summary>
    /// The part of the original `config/achievements.ts` the simulation itself reads: the tally the shipment system keeps
    /// for the oddities (on-time shipments by night and in weather). The achievement list and its facts belong to the
    /// network and arrive with it.
    /// </summary>
    public static class Achievements
    {
        public static AchievementTally EmptyTally() => new AchievementTally { night = 0, rain = 0, fog = 0, snow = 0, heat = 0 };

        /// <summary>Count an on-time shipment under the weather it went in (clear and overcast count for nothing).</summary>
        public static void TallyWeather(AchievementTally tally, WeatherKind kind)
        {
            switch (kind)
            {
                case WeatherKind.rain: tally.rain++; break;
                case WeatherKind.fog: tally.fog++; break;
                case WeatherKind.snow: tally.snow++; break;
                case WeatherKind.heat: tally.heat++; break;
            }
        }
    }
}
