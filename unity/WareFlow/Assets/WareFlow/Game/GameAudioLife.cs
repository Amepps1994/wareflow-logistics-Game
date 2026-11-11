using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Audio;

namespace WareFlow.Game
{
    /// <summary>
    /// The site's life in sound (realism pass, November 2026), on top of the soundscape:
    ///
    /// - The day and the night: birdsong round the site by day (a dawn chorus early on, hushed by rain, muffled inside),
    ///   and at night a quieter bed of its own in place of the day's, the day's yard ambience turned down under it.
    /// - Inside: the hall's room tone (its air handling and the far knocks of work) as the view goes in under the roof.
    /// - Reversing alarms that sound for as long as a vehicle reverses, from where it is: the broadband ("white noise")
    ///   pulse of the forklifts and most lorries, or a lorry's tonal beeper (the recorded one), the nearest few at once;
    ///   they take the place of the simulation's three beeps as a truck starts to back onto a door.
    /// - The moments the world marks (WorldView.lifeEvents): air brakes as a truck stops, the parking brake as it parks,
    ///   a driver's cab door, the wheel chock, the dock leveller's pump and clank; and a forklift's horn when someone walks
    ///   into its way.
    ///
    /// Placed sounds use the same distance and pan sums as the rest (Play), at the World sounds level; the beds ride the
    /// ambience bus (the Ambience setting and level). The alarms, air brakes, horn, leveller and room tone are made here
    /// (LifeSynth); the birdsong, the night and the cab door are recordings (Resources/Audio/CREDITS.md).
    /// </summary>
    public sealed partial class GameAudio
    {
        sealed class Bed
        {
            public AudioSource src;
            public string file;
            public double seconds;
            public float gain, target;
            public bool started;
        }

        sealed class AlarmSlot
        {
            public AudioSource src;
            public string id;
            public bool broadband;
            public float gain, target, pan, panTarget;
        }

        /// <summary>Each life sound's cooldown and gain.</summary>
        static readonly Dictionary<WorldView.LifeSound, (float cooldown, float gain)> LIFE = new Dictionary<WorldView.LifeSound, (float, float)>
        {
            [WorldView.LifeSound.airBrake] = (0.35f, 0.45f),
            [WorldView.LifeSound.parkBrake] = (0.8f, 0.5f),
            [WorldView.LifeSound.cabDoor] = (0.25f, 0.55f),
            [WorldView.LifeSound.horn] = (0.3f, 0.5f),
            [WorldView.LifeSound.leveller] = (0.6f, 0.5f),
            [WorldView.LifeSound.chock] = (0.2f, 0.4f),
            // world pass 5 (GameAudioWorld5)
            [WorldView.LifeSound.scanBeep] = (0.12f, 0.2f),
            [WorldView.LifeSound.levellerCross] = (0.25f, 0.5f),
            [WorldView.LifeSound.pullAway] = (0.6f, 0.45f),
            [WorldView.LifeSound.wings] = (2.0f, 0.5f),
            [WorldView.LifeSound.barrier] = (1.0f, 0.4f),
        };

        const int ALARMS = 3;
        /// <summary>A reversing truck's alarm and a forklift's at full gain (forklifts' quieter, and muffled with the roof on).</summary>
        const float TRUCK_ALARM = 0.5f, FORKLIFT_ALARM = 0.36f;
        /// <summary>Mix of the beds at full level.</summary>
        const float BIRDS_MIX = 0.6f, NIGHT_MIX = 0.7f, HALL_MIX = 0.55f;
        const double HALL_SECONDS = 8;

        Bed birds, nightBed, hall;
        readonly List<AlarmSlot> alarmSlots = new List<AlarmSlot>();
        AudioClip broadbandClip, tonalClip;
        readonly Dictionary<WorldView.LifeSound, AudioClip> lifeClips = new Dictionary<WorldView.LifeSound, AudioClip>();
        readonly Dictionary<WorldView.LifeSound, float> lifeLast = new Dictionary<WorldView.LifeSound, float>();
        readonly Dictionary<string, float> hornLast = new Dictionary<string, float>();
        readonly Dictionary<string, (double x, double z)> forkliftWas = new Dictionary<string, (double, double)>();
        /// <summary>How much of the day's yard ambience plays (less at night and inside): Ramp applies it.</summary>
        float ambienceScale = 1;
        float nextLife, nextHorn;
        bool lifeStarted;

        void StartLife()
        {
            birds = new Bed { src = Source("Life: birds", true), file = "birds-day", seconds = Samples.LIFE_LOOP_SECONDS["birds-day"] };
            nightBed = new Bed { src = Source("Life: night", true), file = "night-ambience", seconds = Samples.LIFE_LOOP_SECONDS["night-ambience"] };
            hall = new Bed { src = Source("Life: hall", true) };
            hall.src.clip = MakeClip("hall room tone (generated)", LifeSynth.HallTone(rate, HALL_SECONDS));
            hall.src.Play();
            hall.started = true;
            for (int i = 0; i < ALARMS; i++) alarmSlots.Add(new AlarmSlot { src = Source($"Life: alarm {i}", true) });
            broadbandClip = MakeClip("broadband alarm (generated)", LifeSynth.BroadbandAlarm(rate));
            lifeClips[WorldView.LifeSound.airBrake] = MakeClip("air brake (generated)", LifeSynth.AirBrake(rate));
            lifeClips[WorldView.LifeSound.parkBrake] = MakeClip("parking brake (generated)", LifeSynth.ParkBrake(rate));
            lifeClips[WorldView.LifeSound.horn] = MakeClip("forklift horn (generated)", LifeSynth.ForkliftHorn(rate));
            lifeClips[WorldView.LifeSound.leveller] = MakeClip("dock leveller (generated)", LifeSynth.Leveller(rate));
            lifeClips[WorldView.LifeSound.chock] = MakeClip("wheel chock (generated)", LifeSynth.Chock(rate));
            lifeStarted = true;
        }

        /// <summary>The simulation's own sound this layer plays in its place (a truck's three reversing beeps: the alarm loop).</summary>
        bool LifeReplaces(SoundId id) => lifeStarted && id == SoundId.reverseBeep;

        /// <summary>Start a recorded bed once its sample is in (a missing one stays silent).</summary>
        void StartBed(Bed b)
        {
            if (b.started) return;
            var c = Sample(b.file);
            if (c == null)
            {
                b.started = true;
                return;
            }
            if (c.loadState == AudioDataLoadState.Unloaded) c.LoadAudioData();
            if (c.loadState == AudioDataLoadState.Loading) return;
            b.started = true;
            if (c.loadState == AudioDataLoadState.Failed) return;
            b.src.clip = Windowed(c, b.seconds);
            b.src.volume = 0;
            b.src.Play();
        }

        /// <summary>A lorry's tonal beeper as a loop: the recorded beep and the quiet to the next, 0.9 s.</summary>
        AudioClip TonalClip()
        {
            if (tonalClip != null) return tonalClip;
            var c = Sample("reverse-beep");
            if (c == null || c.loadState != AudioDataLoadState.Loaded) return null;
            int len = Mathf.Min(c.samples, Mathf.RoundToInt(0.9f * c.frequency));
            var data = new float[c.samples * c.channels];
            if (!c.GetData(data, 0)) return null;
            var cut = new float[len * c.channels];
            Array.Copy(data, cut, cut.Length);
            tonalClip = AudioClip.Create("reversing beeper (loop)", len, c.channels, c.frequency, false);
            tonalClip.SetData(cut, 0);
            return tonalClip;
        }

        /// <summary>About six in ten lorries reverse with a broadband alarm, the rest with a tonal beeper (fixed by the truck's id).</summary>
        static bool BroadbandTruck(string id)
        {
            uint h = 2166136261;
            foreach (char c in id) h = unchecked((h ^ c) * 16777619);
            return h % 10 < 6;
        }

        static float Smooth(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3 - 2 * t);
        }

        void UpdateLife(GameState s, float dt)
        {
            if (!lifeStarted) return;
            StartBed(birds);
            StartBed(nightBed);
            float now = Time.unscaledTime;
            bool paused = runner.Net.speed == 0 || s.gameOver;
            if (now >= nextLife)
            {
                nextLife = now + SOUNDSCAPE_EVERY;
                float hour = GameSettings.DayNight ? (float)Format.HourOf(s.time) : 13.5f;
                float day = Smooth(5.2f, 6.8f, hour) * (1 - Smooth(19.0f, 20.6f, hour));
                float dawn = 1 + 0.45f * Mathf.Exp(-Mathf.Pow((hour - 6.4f) / 1.1f, 2));
                float inside = (float)(Listener.indoor ?? 0);
                float rain = world != null ? world.RainOnScreen : 0;
                float wide = Mathf.Clamp01((float)((1.1 - Listener.zoom) / (1.1 - 0.42)));
                birds.target = BIRDS_MIX * day * dawn * (1 - 0.85f * Mathf.Clamp01(rain)) * (1 - 0.8f * inside) * (0.75f + 0.25f * wide);
                nightBed.target = NIGHT_MIX * (1 - day) * (1 - 0.6f * inside) * (0.8f + 0.2f * wide);
                hall.target = HALL_MIX * inside * (0.8f + 0.2f * (1 - wide));
                ambienceScale = Mathf.Lerp(1, 0.45f, 1 - day) * (1 - 0.35f * inside);
                PickAlarms(s, paused);
            }
            // the beds ride the ambience bus; the alarms are World sounds
            float k = 1 - Mathf.Exp(-dt / (LOOP_RAMP / 3));
            RampBed(birds, k);
            RampBed(nightBed, k);
            RampBed(hall, k);
            float kf = 1 - Mathf.Exp(-dt / VOICE_FOLLOW);
            foreach (var a in alarmSlots)
            {
                a.gain += (a.target - a.gain) * Mathf.Max(k, a.target > a.gain ? 1 : 0);
                a.pan += (a.panTarget - a.pan) * kf;
                a.src.volume = a.gain * (soundOn ? worldLevel : 0);
                a.src.panStereo = a.pan;
                if (a.id == null && a.gain < 1e-3f && a.src.isPlaying) a.src.Stop();
            }
            // the world's moments this frame
            if (world != null && world.lifeEvents.Count > 0)
            {
                foreach (var (id, x, z) in world.lifeEvents) PlayLife(id, x, z);
                world.lifeEvents.Clear();
            }
            if (!paused && now >= nextHorn)
            {
                nextHorn = now + 0.25f;
                Horns(s, now);
            }
        }

        void RampBed(Bed b, float k)
        {
            b.gain += (b.target - b.gain) * k;
            if (b.started && b.src.clip != null) b.src.volume = b.gain * bus;
        }

        /// <summary>The reversing vehicles heard: the nearest few, each keeping its slot while it reverses.</summary>
        void PickAlarms(GameState s, bool paused)
        {
            var want = new List<(string id, bool broadband, float gain, float pan)>();
            if (!paused)
            {
                double reach = 45 / Math.Max(0.5, Listener.zoom);
                float inside = (float)(Listener.indoor ?? 0);
                foreach (var t in s.trucks.ValuesInPlace)
                {
                    if (!t.spawned || t.motion == null || !t.motion.reverse || Math.Abs(t.speed) < 0.05 || t.pts.Count == 0) continue;
                    var rear = t.pts[t.pts.Count - 1];
                    double d = JsMath.Hypot(rear.x - Listener.x, rear.z - Listener.z);
                    float g = (float)Math.Max(0, 1 - d / reach) * TRUCK_ALARM;
                    if (g > 0.02f) want.Add((t.id, BroadbandTruck(t.id), g, (float)Soundscape.PanOf(rear.x, rear.z, Listener)));
                }
                foreach (var f in s.forklifts.ValuesInPlace)
                {
                    double mx = f.x - f.prevX, mz = f.z - f.prevZ;
                    if (Math.Abs(f.speed) < 0.25 || mx * mx + mz * mz < 1e-8) continue;
                    if (mx * Math.Cos(f.heading) + mz * Math.Sin(f.heading) >= 0) continue;
                    double d = JsMath.Hypot(f.x - Listener.x, f.z - Listener.z);
                    float g = (float)Math.Max(0, 1 - d / reach) * FORKLIFT_ALARM * (0.35f + 0.65f * inside);
                    if (g > 0.02f) want.Add((f.id, true, g, (float)Soundscape.PanOf(f.x, f.z, Listener)));
                }
                want.Sort((a, b) => b.gain.CompareTo(a.gain));
                if (want.Count > ALARMS) want.RemoveRange(ALARMS, want.Count - ALARMS);
            }
            foreach (var a in alarmSlots)
                if (a.id != null && !want.Exists(w => w.id == a.id))
                {
                    a.id = null;
                    a.target = 0;
                }
            foreach (var w in want)
            {
                var slot = alarmSlots.Find(a => a.id == w.id);
                if (slot == null)
                {
                    slot = alarmSlots.Find(a => a.id == null);
                    if (slot == null) continue;
                    var clip = w.broadband ? broadbandClip : TonalClip() ?? broadbandClip;
                    slot.id = w.id;
                    slot.broadband = w.broadband;
                    slot.src.clip = clip;
                    // from the start of a pulse, so it sounds as it starts to reverse
                    slot.src.timeSamples = 0;
                    slot.src.Play();
                    slot.pan = w.pan;
                    slot.gain = 0;
                }
                slot.target = w.gain;
                slot.panTarget = w.pan;
            }
        }

        /// <summary>A forklift driving into someone's way sounds its horn (twice a minute at most each).</summary>
        void Horns(GameState s, float now)
        {
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                if (Math.Abs(f.speed) < 0.9) continue;
                if (hornLast.TryGetValue(f.id, out var t0) && now - t0 < 30) continue;
                double hx = Math.Cos(f.heading), hz = Math.Sin(f.heading);
                if ((f.x - f.prevX) * hx + (f.z - f.prevZ) * hz < 0) continue;
                foreach (var m in s.staff.ValuesInPlace)
                {
                    if (m.status == StaffStatus.offsite || m.speed < 0.05 || !m.indoor) continue;
                    double dx = m.x - f.x, dz = m.z - f.z;
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (d > 5.5 || d < 0.8) continue;
                    // ahead of it and close to its line
                    double along = dx * hx + dz * hz, across = Math.Abs(-dx * hz + dz * hx);
                    if (along < 1.2 || across > 1.6) continue;
                    hornLast[f.id] = now;
                    PlayLife(WorldView.LifeSound.horn, f.x, f.z);
                    break;
                }
            }
        }

        /// <summary>A life sound where it happened: quieter further from the view, panned there, at the World sounds level.</summary>
        void PlayLife(WorldView.LifeSound id, double x, double z)
        {
            if (!soundOn || suspended || oneShots.Count == 0 || worldLevel <= 0) return;
            if (!LIFE.TryGetValue(id, out var def)) return;
            float now = Time.unscaledTime;
            if (now - (lifeLast.TryGetValue(id, out var t) ? t : -10f) < def.cooldown) return;
            double d = JsMath.Hypot(x - Listener.x, z - Listener.z);
            double reach = 45 / Math.Max(0.5, Listener.zoom);
            double gain = def.gain * Math.Max(0, 1 - d / reach) * worldLevel;
            if (gain < 0.04) return;
            AudioClip clip;
            if (id == WorldView.LifeSound.cabDoor) clip = Sample("cab-door");
            else lifeClips.TryGetValue(id, out clip);
            if (clip == null) return;
            lifeLast[id] = now;
            var src = FreeOneShot();
            src.Stop();
            src.clip = clip;
            src.volume = (float)gain;
            src.panStereo = (float)Soundscape.PanOf(x, z, Listener);
            src.Play();
        }

        /// <summary>The life layer's beds and alarms, for DebugState.</summary>
        string LifeDebug()
        {
            if (!lifeStarted) return "";
            var sb = new System.Text.StringBuilder();
            sb.Append($"life: birds {birds.gain:0.###} night {nightBed.gain:0.###} hall {hall.gain:0.###} ambience x{ambienceScale:0.##}\n");
            foreach (var a in alarmSlots) sb.Append($"alarm: {a.id ?? "-"} {(a.broadband ? "broadband" : "tonal")} {a.gain:0.###}\n");
            return sb.ToString();
        }
    }
}
