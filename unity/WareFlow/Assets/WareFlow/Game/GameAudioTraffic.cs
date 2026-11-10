using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Audio;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// The road's traffic in sound (world pass, November 2026), on top of the soundscape and the site's life:
    ///
    /// - The roads beyond the site: a distant hum that follows the hour's traffic (the rush hours loudest, the small hours
    ///   nearly silent), louder as the view nears the public road, muffled inside, and a roar on the Regional site, whose
    ///   interstate runs past the north fence.
    /// - Vehicles going by: as a car, van, lorry or bus on the public road comes past the view, its pass-by plays (a
    ///   recording of one going past a microphone at 30 mph, its approach, Doppler and recede), started so that its loudest
    ///   moment falls as the vehicle passes, panned with it as it goes; the nearest few at once. Not while the game runs
    ///   faster than double speed (they would arrive faster than the recordings can pass), nor for a crawling queue.
    ///
    /// The pass-bys are World sounds; the hum rides the ambience bus. The recordings are Joseph Sardin's (BigSoundBank,
    /// CC0; Resources/Audio/CREDITS.md). A bus's air brakes at its stop come through the life layer's air brake.
    /// </summary>
    public sealed partial class GameAudio
    {
        sealed class PassVoice
        {
            public AudioSource src;
            /// <summary>The vehicle it is passing for (0: free), its gain at its nearest and its pan now.</summary>
            public int id;
            public float gain, pan;
            public bool paused;
        }

        const int PASS_VOICES = 4;
        /// <summary>A pass-by's level at its nearest (lorries a little louder than cars), and the distant road's mix at full.</summary>
        const float CAR_PASS = 0.5f, LORRY_PASS = 0.62f, ROAD_MIX = 0.5f;
        /// <summary>The slowest a vehicle can go and still get a pass-by (m/s): a queue creeping by is not a 30 mph pass.</summary>
        const float PASS_MIN_SPEED = 7f;

        Bed road;
        readonly List<PassVoice> passVoices = new List<PassVoice>();
        /// <summary>The vehicles that have had their pass-by (by id), so each passes once; cleared as the list grows.</summary>
        readonly HashSet<int> passedBy = new HashSet<int>();
        readonly List<(Vector2 p, float vx, TrafficModels.Kind kind, int id)> nearTraffic = new List<(Vector2, float, TrafficModels.Kind, int)>();
        float nextTraffic;
        bool trafficStarted;

        void StartTraffic()
        {
            road = new Bed { src = Source("Traffic: distant road", true), file = "road-distant", seconds = Samples.TRAFFIC_LOOP_SECONDS["road-distant"] };
            for (int i = 0; i < PASS_VOICES; i++) passVoices.Add(new PassVoice { src = Source($"Traffic: pass {i}", false) });
            trafficStarted = true;
        }

        void UpdateTraffic(GameState s, float dt)
        {
            if (!trafficStarted) return;
            StartBed(road);
            if (world == null) return;
            bool paused = runner.Net.speed == 0 || s.gameOver;
            float now = Time.unscaledTime;
            float inside = (float)(Listener.indoor ?? 0);
            if (now >= nextTraffic)
            {
                nextTraffic = now + 0.1f;
                // the hum: the hour's traffic, nearer the public road louder (or anywhere near the interstate), muffled inside
                float share = world.TrafficShare(s.time);
                float near = Mathf.Clamp01(1 - (float)Math.Abs(Listener.z - LANES.road.z) / 140f);
                float interstate = world.HasInterstate ? Mathf.Clamp01(1 - (float)Math.Abs(Listener.z - (world.TrafficLaneZ(2) ?? Listener.z)) / 160f) : 0;
                road.target = ROAD_MIX * (0.2f + 0.8f * share) * Mathf.Clamp01(0.3f + 0.7f * near + 0.9f * interstate) * (1 - 0.7f * inside);
                if (!paused && runner.Net.speed <= 2 && soundOn && !suspended) SchedulePasses(inside);
            }
            float k = 1 - Mathf.Exp(-dt / (LOOP_RAMP / 3));
            RampBed(road, k);
            // the pass-bys follow their vehicles across the view, and hold while the game is paused
            foreach (var pv in passVoices)
            {
                if (pv.id == 0) continue;
                if (paused != pv.paused)
                {
                    pv.paused = paused;
                    if (paused) pv.src.Pause();
                    else pv.src.UnPause();
                }
                if (!pv.paused && !pv.src.isPlaying)
                {
                    pv.id = 0;
                    continue;
                }
                foreach (var t in nearTraffic)
                    if (t.id == pv.id)
                    {
                        pv.pan = (float)Soundscape.PanOf(t.p.x, t.p.y, Listener);
                        break;
                    }
                pv.src.panStereo = pv.pan;
                pv.src.volume = pv.gain * (soundOn ? worldLevel : 0);
            }
        }

        /// <summary>Start the pass-by of each vehicle about to come past the view (its loudest moment as it passes), the nearest few at once.</summary>
        void SchedulePasses(float inside)
        {
            double reach = 45 / Math.Max(0.5, Listener.zoom);
            world.TrafficNear(new Vector2((float)Listener.x, (float)Listener.z), 170, nearTraffic);
            if (passedBy.Count > 400) passedBy.Clear();
            int speed = Math.Max(1, runner.Net.speed);
            foreach (var (p, vx, kind, id) in nearTraffic)
            {
                if (passedBy.Contains(id) || Mathf.Abs(vx) < PASS_MIN_SPEED) continue;
                // how near it comes (across the road from the view) and how soon (real seconds at this game speed)
                float across = Mathf.Abs(p.y - (float)Listener.z);
                double gain = Math.Max(0, 1 - across / reach);
                if (gain < 0.05) continue;
                float toPass = ((float)Listener.x - p.x) / vx / speed;
                bool lorry = TrafficModels.Lorry(kind) || kind == TrafficModels.Kind.bus;
                string file = lorry ? "lorry-pass" : (id % 2 == 0 ? "car-pass" : "car-pass-2");
                float peak = (float)Samples.TRAFFIC_PASS_PEAK[file];
                // its loudest moment as it passes: start now if that is no further off than the recording's approach
                if (toPass > peak || toPass < -1.5f) continue;
                var clip = Sample(file);
                if (clip == null || clip.loadState != AudioDataLoadState.Loaded) continue;
                var pv = passVoices.Find(v => v.id == 0);
                if (pv == null) break;
                passedBy.Add(id);
                pv.id = id;
                pv.paused = false;
                pv.gain = (float)gain * (lorry ? LORRY_PASS : CAR_PASS) * (1 - 0.75f * inside);
                pv.pan = (float)Soundscape.PanOf(p.x, p.y, Listener);
                pv.src.clip = clip;
                pv.src.time = Mathf.Clamp(peak - toPass, 0, clip.length - 0.05f);
                pv.src.panStereo = pv.pan;
                pv.src.volume = pv.gain * worldLevel;
                pv.src.Play();
            }
        }

        /// <summary>The traffic layer's hum and pass-bys, for DebugState.</summary>
        string TrafficDebug()
        {
            if (!trafficStarted) return "";
            var sb = new System.Text.StringBuilder();
            sb.Append($"traffic: road {road.gain:0.###}");
            foreach (var pv in passVoices) if (pv.id != 0) sb.Append($" pass#{pv.id} {pv.src.clip?.name} {pv.gain:0.##}");
            sb.Append('\n');
            return sb.ToString();
        }
    }
}
