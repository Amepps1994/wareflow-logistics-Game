using System;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Audio;
using WareFlow.Sim.Config;

namespace WareFlow.Game
{
    /// <summary>
    /// Real-world pass 7's sound (November 2026), on top of the soundscape and the earlier passes, all made here
    /// (WorldSynth7):
    ///
    /// - The reefers' fridge units: each running unit (WorldView.fridgeUnits: a reefer waiting or driving with its doors
    ///   shut) drones near it, the loudest one panned where it stands; many at once add up a little.
    /// - Barn doors (WorldView.doorSwings): a driver throwing the bar and swinging the doors back before backing onto a
    ///   door, and shutting them again after pulling off, heard where the truck is.
    /// - A ship's horn far out on the water now and then while fog lies over Riverside and Eastport.
    /// - An airliner passing high over the site every several minutes by day, its roar crossing the view.
    ///
    /// The fridge units ride the ambience bus like the other beds; the doors are World sounds; the horn and the airliner
    /// are the ambience's, at its level.
    /// </summary>
    public sealed partial class GameAudio
    {
        const float FRIDGE_MIX = 0.32f, DOOR_GAIN = 0.5f, HORN_MIX = 0.42f, PLANE_MIX = 0.22f;
        const double FRIDGE_SECONDS = 6;

        Bed fridgeBed;
        AudioClip doorsOpenClip, doorsShutClip, hornClip, planeClip;
        AudioSource farSource;
        bool real7Started, farHeld;
        float nextReal7, nextHorn7 = 30, nextPlane = 150, planeStarted = -100, planePan;
        int real7Doors, real7Horns, real7Planes;

        void StartReal7()
        {
            fridgeBed = MadeBed("Real 7: fridge units", "fridge unit (generated)", WorldSynth7.FridgeUnit(rate, FRIDGE_SECONDS));
            doorsOpenClip = MakeClip("barn doors opening (generated)", WorldSynth7.DoorsOpen(rate));
            doorsShutClip = MakeClip("barn doors shutting (generated)", WorldSynth7.DoorsShut(rate));
            hornClip = MakeClip("ship's horn in fog (generated)", WorldSynth7.ShipHorn(rate));
            planeClip = MakeClip("airliner passing high (generated)", WorldSynth7.Airliner(rate));
            // the far sounds (the horn, the airliner) on a source of their own, so the airliner can cross the view
            farSource = Source("Real 7: far off", false);
            real7Started = true;
        }

        /// <summary>A sound of pass 7 where it happened on the plan: quieter further from the view, panned there, at the World sounds level.</summary>
        void PlayReal7(AudioClip clip, double x, double z, float gain, double reach)
        {
            if (clip == null || !soundOn || suspended || oneShots.Count == 0 || worldLevel <= 0) return;
            double d = JsMath.Hypot(x - Listener.x, z - Listener.z);
            double r = reach / Math.Max(0.5, Listener.zoom);
            double g = gain * Math.Max(0, 1 - d / r) * worldLevel;
            if (g < 0.04) return;
            var src = FreeOneShot();
            src.Stop();
            src.clip = clip;
            src.volume = (float)g;
            src.panStereo = (float)Soundscape.PanOf(x, z, Listener);
            src.Play();
        }

        void UpdateReal7(GameState s, float dt)
        {
            if (!real7Started) return;
            float now = Time.unscaledTime;
            bool paused = runner.Net.speed == 0 || s.gameOver;
            float inside = (float)(Listener.indoor ?? 0);
            // the barn doors this frame
            if (world != null && !paused)
            {
                foreach (var (at, opening) in world.doorSwings)
                {
                    PlayReal7(opening ? doorsOpenClip : doorsShutClip, at.x, -at.z, DOOR_GAIN * (1 - 0.5f * inside), 45);
                    real7Doors++;
                }
            }
            if (now >= nextReal7)
            {
                nextReal7 = now + SOUNDSCAPE_EVERY;
                double zoom = Math.Max(0.5, Listener.zoom);
                // the fridge units: the nearest heard most, a few more a little; panned to the nearest
                float best = 0, sum = 0, pan = 0;
                if (world != null && !paused)
                    foreach (var p in world.fridgeUnits)
                    {
                        double d = JsMath.Hypot(p.x - Listener.x, -p.z - Listener.z) * zoom;
                        float g = Near(d, 4, 42);
                        sum += g;
                        if (g > best)
                        {
                            best = g;
                            pan = (float)Soundscape.PanOf(p.x, -p.z, Listener);
                        }
                    }
                fridgeBed.target = FRIDGE_MIX * Mathf.Min(1, best + 0.25f * (sum - best)) * (1 - 0.6f * inside);
                fridgeBed.src.panStereo = Mathf.Lerp(fridgeBed.src.panStereo, pan * 0.8f, 0.5f);
                // a ship's horn out on the water in fog (Riverside and Eastport), every minute or so
                var scenery = Sites.SiteDef(s.siteId).scenery;
                bool water = scenery == Scenery.river || scenery == Scenery.harbour;
                float fog = world != null ? world.FogNow : 0;
                if (water && fog > 0.35f && !paused && now >= nextHorn7 && (farSource.clip != planeClip || !farSource.isPlaying))
                {
                    nextHorn7 = now + 45 + 50 * Mathf.PerlinNoise(now * 0.01f, 3.1f);
                    PlayFar(hornClip, HORN_MIX * fog * (1 - 0.5f * inside), (float)Soundscape.PanOf(Listener.x, Listener.z - 400, Listener) * 0.7f);
                    real7Horns++;
                }
                // an airliner high over by day, every several minutes, not in fog
                float hour = GameSettings.DayNight ? (float)Format.HourOf(s.time) : 13.5f;
                if (!paused && hour >= 7 && hour < 22 && fog < 0.3f && now >= nextPlane && !farSource.isPlaying)
                {
                    nextPlane = now + 240 + 300 * Mathf.PerlinNoise(now * 0.003f, 7.7f);
                    planeStarted = now;
                    planePan = Mathf.PerlinNoise(now * 0.01f, 1.3f) < 0.5f ? -1 : 1;
                    PlayFar(planeClip, PLANE_MIX * (1 - 0.4f * inside), -planePan * 0.6f);
                    real7Planes++;
                }
            }
            // the airliner crosses the view as it passes
            if (farSource.isPlaying && farSource.clip == planeClip)
            {
                float u = Mathf.Clamp01((now - planeStarted) / Mathf.Max(1, planeClip.length));
                farSource.panStereo = Mathf.Lerp(-planePan * 0.6f, planePan * 0.6f, u);
            }
            // held while the game is paused, and on again after
            if (paused && farSource.isPlaying)
            {
                farSource.Pause();
                farHeld = true;
            }
            else if (!paused && farHeld)
            {
                farSource.UnPause();
                farHeld = false;
            }
            float k = 1 - Mathf.Exp(-dt / (LOOP_RAMP / 3));
            RampBed(fridgeBed, k);
        }

        /// <summary>A far sound (the horn, the airliner) on its own source, at the ambience's level.</summary>
        void PlayFar(AudioClip clip, float gain, float pan)
        {
            if (clip == null || !soundOn || suspended || !ambienceOn) return;
            farSource.Stop();
            farHeld = false;
            farSource.clip = clip;
            farSource.volume = gain * ambienceLevel;
            farSource.panStereo = pan;
            farSource.Play();
        }

        /// <summary>Pass 7's sounds, for DebugState.</summary>
        string Real7Debug() => !real7Started ? "" : $"real7: fridge {fridgeBed.gain:0.###} doors {real7Doors} horns {real7Horns} planes {real7Planes}\n";
    }
}
