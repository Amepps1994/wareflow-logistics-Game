using System;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Audio;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// World pass 5's sound (November 2026), on top of the soundscape, the site's life and the road's traffic:
    ///
    /// - Beds: the gulls calling now and then over the site by day (more by the water at Riverside and Eastport, hushed by
    ///   rain, muffled inside); the murmur of people talking over their tea, from the break area while anyone sits there
    ///   (near it, mostly heard inside); the chargers' hum and fans while forklifts charge (near the charging bay); and
    ///   the wind round the site, as hard as the flags show it blowing (more in rain and snow, less inside).
    /// - Moments (WorldView.lifeEvents, through the life layer's PlayLife): a checker's scanner beeping at the door, a
    ///   forklift's wheels over a dock leveller's lip, a lorry pulling away from standing, the pigeons' wings as the flock
    ///   goes up, the gate barrier's motor.
    ///
    /// The gulls and the talk are recordings (Resources/Audio/CREDITS.md, scripts/build-audio-world5.py); the rest is
    /// made here (WorldSynth5). The beds ride the ambience bus; the moments are World sounds.
    /// </summary>
    public sealed partial class GameAudio
    {
        const float GULLS_MIX = 0.3f, CHAT_MIX = 0.42f, CHARGER_MIX = 0.3f, WIND_MIX = 0.3f;
        const double CHARGER_SECONDS = 6, WIND_SECONDS = 12;

        Bed gullsBed, chatterBed, chargerBed, windBed;
        bool world5Started;
        float nextWorld5;

        void StartWorld5()
        {
            gullsBed = new Bed { src = Source("World 5: gulls", true), file = "gulls", seconds = Samples.WORLD5_LOOP_SECONDS["gulls"] };
            chatterBed = new Bed { src = Source("World 5: break talk", true), file = "break-chatter", seconds = Samples.WORLD5_LOOP_SECONDS["break-chatter"] };
            chargerBed = MadeBed("World 5: chargers", "charger hum (generated)", WorldSynth5.ChargerHum(rate, CHARGER_SECONDS));
            windBed = MadeBed("World 5: wind", "wind (generated)", WorldSynth5.Wind(rate, WIND_SECONDS));
            lifeClips[WorldView.LifeSound.scanBeep] = MakeClip("scanner beep (generated)", WorldSynth5.ScannerBeep(rate));
            lifeClips[WorldView.LifeSound.levellerCross] = MakeClip("leveller crossing (generated)", WorldSynth5.LevellerCross(rate));
            lifeClips[WorldView.LifeSound.pullAway] = MakeClip("lorry pulling away (generated)", WorldSynth5.PullAway(rate));
            lifeClips[WorldView.LifeSound.wings] = MakeClip("pigeons' wings (generated)", WorldSynth5.Wings(rate));
            lifeClips[WorldView.LifeSound.barrier] = MakeClip("barrier motor (generated)", WorldSynth5.BarrierMotor(rate));
            world5Started = true;
        }

        /// <summary>A bed made here: its clip at once, playing silent from the start.</summary>
        Bed MadeBed(string name, string clip, float[] data)
        {
            var b = new Bed { src = Source(name, true) };
            b.src.clip = MakeClip(clip, data);
            b.src.volume = 0;
            b.src.Play();
            b.started = true;
            return b;
        }

        static float Near(double d, double full, double gone) => d <= full ? 1 : d >= gone ? 0 : (float)(1 - (d - full) / (gone - full));

        void UpdateWorld5(GameState s, float dt)
        {
            if (!world5Started) return;
            StartBed(gullsBed);
            StartBed(chatterBed);
            float now = Time.unscaledTime;
            if (now >= nextWorld5)
            {
                nextWorld5 = now + SOUNDSCAPE_EVERY;
                bool paused = runner.Net.speed == 0 || s.gameOver;
                var L = Site.GetLayout(s);
                float hour = GameSettings.DayNight ? (float)Format.HourOf(s.time) : 13.5f;
                float day = Smooth(5.4f, 7.0f, hour) * (1 - Smooth(18.8f, 20.4f, hour));
                float inside = (float)(Listener.indoor ?? 0);
                float rain = world != null ? world.RainOnScreen : 0;
                float wide = Mathf.Clamp01((float)((1.1 - Listener.zoom) / (1.1 - 0.42)));
                double zoom = Math.Max(0.5, Listener.zoom);
                // the gulls: by day, coming and going over a minute or two, more by the water
                string site = s.siteId ?? "";
                float water = site.IndexOf("river", StringComparison.OrdinalIgnoreCase) >= 0 || site.IndexOf("east", StringComparison.OrdinalIgnoreCase) >= 0 ? 1.6f : 1f;
                float come = Mathf.Clamp01(Mathf.Sin(now * 0.029f + 1.1f) * 1.3f + 0.25f) * 0.7f + 0.3f;
                gullsBed.target = Mathf.Min(0.6f, GULLS_MIX * water * day * come * (1 - 0.75f * Mathf.Clamp01(rain)) * (1 - 0.75f * inside) * (0.75f + 0.25f * wide));
                // the break area's talk: two or three sitting there make a conversation, near it and mostly inside
                int sitting = 0;
                if (!paused)
                    foreach (var m in s.staff.ValuesInPlace)
                        if (m.post is PostBreak && m.status == StaffStatus.idle && m.speed <= 0.05) sitting++;
                var ba = Walkways.BreakAreaOf(L);
                double bx = (ba.x0 + ba.x1) / 2, bz = (ba.z0 + ba.z1) / 2;
                float talk = sitting < 2 ? 0 : Mathf.Min(1, (sitting - 1) / 3f);
                chatterBed.target = CHAT_MIX * talk * Near(JsMath.Hypot(bx - Listener.x, bz - Listener.z) * zoom, 6, 34) * (0.3f + 0.7f * inside);
                // the chargers: humming while forklifts charge, near the charging bay
                int charging = 0;
                foreach (var f in s.forklifts.ValuesInPlace) if (f.status == ForkliftStatus.charging) charging++;
                float hum = 0;
                if (charging > 0 && L.chargers.Count > 0)
                {
                    double cx = 0, cz = 0;
                    foreach (var c in L.chargers) { cx += c.x; cz += c.z; }
                    cx /= L.chargers.Count;
                    cz /= L.chargers.Count;
                    double d = JsMath.Hypot(cx - Listener.x, cz - Listener.z) * zoom;
                    hum = CHARGER_MIX * Mathf.Min(1, 0.45f + 0.3f * charging) * Near(d, 5, 26) * (0.35f + 0.65f * inside);
                }
                chargerBed.target = hum;
                // the wind: as hard as the flags show it, a rush outside and a sigh round the walls inside
                float wind = world != null ? world.WindNow : 0.5f;
                windBed.target = WIND_MIX * Mathf.Pow(wind, 1.6f) * (1 - 0.7f * inside) * (0.7f + 0.3f * wide);
            }
            float k = 1 - Mathf.Exp(-dt / (LOOP_RAMP / 3));
            RampBed(gullsBed, k);
            RampBed(chatterBed, k);
            RampBed(chargerBed, k);
            RampBed(windBed, k);
        }

        /// <summary>World pass 5's beds, for DebugState.</summary>
        string World5Debug() => !world5Started ? "" : $"world5: gulls {gullsBed.gain:0.###} talk {chatterBed.gain:0.###} chargers {chargerBed.gain:0.###} wind {windBed.gain:0.###}\n" + (world != null ? world.LifeCountsDebug() : "");
    }
}
