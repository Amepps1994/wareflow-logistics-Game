using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Audio;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Every sound in the game (the original `audio/audioService.ts`, driven by `audio/soundscape.ts`, ported as
    /// Sim/Audio/Soundscape.cs).
    ///
    /// Sounds are the original's MP3 samples (Resources/Audio, cut from freely licensed recordings; licences and sources
    /// in Resources/Audio/CREDITS.md and Sim/Audio/Credits.cs). If a sample is missing, a small synth plays that one-shot
    /// instead (Game/SoundSynth.cs), so the game never depends on the files.
    ///
    /// - One-shots (<see cref="Play(SoundId)"/>, and the simulation's sound effects each frame) are attenuated by distance
    ///   from the camera's look-at point when they have a position, panned to where they happened on screen, and
    ///   rate-limited per sound.
    /// - The bed: six loops run continuously (truck engines, forklift motors, the yard's ambience, the rain on the yard,
    ///   the rain drumming on the roof heard from inside, and the conveyors' rollers; the last three made here), their
    ///   levels following the soundscape of the view a few times a second and ramping smoothly. Without their samples
    ///   the recorded ones stay silent.
    /// - A small pool of voices: the nearest few trucks and forklifts each get a loop of their own, panned to where they
    ///   are on screen and pitched by their speed, so they are heard moving.
    /// - Sound off or volume 0 silences everything; the Ambience setting silences only the loops and the voices; sound
    ///   stops while the window is minimised.
    /// - Under Volume, each kind of sound has its own level (Settings → Sound, full unless the player lowers it): the
    ///   one-shots placed in the world (World sounds), the ones in the ear, the notices' chimes and warnings, cash and the
    ///   HUD's clicks (Alerts and clicks), and the bed of loops and voices (Ambience level).
    ///
    /// Everything plays flat (2D) with the original's own distance, zoom and pan sums rather than Unity's 3D roll-off, so
    /// the mix is the original's.
    /// </summary>
    [RequireComponent(typeof(GameRunner))]
    public sealed partial class GameAudio : MonoBehaviour
    {
        struct SoundDef
        {
            /// <summary>Minimum seconds between plays.</summary>
            public float cooldown;
            public float gain;

            public SoundDef(float cooldown, float gain)
            {
                this.cooldown = cooldown;
                this.gain = gain;
            }
        }

        /// <summary>Each one-shot's cooldown and gain (the original's SOUND_REGISTRY; its synths are in SoundSynth.OneShot).</summary>
        static readonly Dictionary<SoundId, SoundDef> REGISTRY = new Dictionary<SoundId, SoundDef>
        {
            [SoundId.click] = new SoundDef(0.03f, 1),
            [SoundId.chime] = new SoundDef(0.4f, 1),
            [SoundId.success] = new SoundDef(0.5f, 1),
            [SoundId.warning] = new SoundDef(1.2f, 1),
            [SoundId.cash] = new SoundDef(0.25f, 1),
            [SoundId.loadClunk] = new SoundDef(0.12f, 0.8f),
            [SoundId.reverseBeep] = new SoundDef(1.4f, 0.9f),
            // foley on live events: a roll-up door, a mast lifting, a scanner and its printer, a pallet on a rack, a motor failing
            [SoundId.dockDoor] = new SoundDef(0.8f, 0.7f),
            [SoundId.forkLift] = new SoundDef(0.9f, 0.55f),
            [SoundId.scan] = new SoundDef(0.5f, 0.7f),
            [SoundId.rackClunk] = new SoundDef(0.12f, 0.8f),
            [SoundId.breakdown] = new SoundDef(2, 0.8f),
            // engines and forklift motors are continuous loops; these one-shots remain for scripted use
            [SoundId.forklift] = new SoundDef(0.6f, 0.6f),
            [SoundId.engineIdle] = new SoundDef(2, 0.5f),
        };

        /// <summary>Mix level of each loop at full strength (the samples are pre-levelled; loops sit under the one-shots).</summary>
        static readonly Dictionary<LoopChannel, float> LOOP_MIX = new Dictionary<LoopChannel, float>
        {
            [LoopChannel.engine] = 0.85f,
            [LoopChannel.forklift] = 0.8f,
            [LoopChannel.ambience] = 0.55f,
            [LoopChannel.rain] = 0.5f,
            [LoopChannel.roof] = 0.42f,
            [LoopChannel.conveyor] = 0.3f,
        };

        /// <summary>Seconds for loop levels to settle after a change.</summary>
        const float LOOP_RAMP = 0.25f;
        /// <summary>Mix level of a voice at full gain, by kind (a little under the bed's loop, since several can play at once).</summary>
        const float VOICE_MIX = 0.7f;
        /// <summary>Seconds for a voice's pan and pitch to follow the vehicle (the soundscape is sampled a few times a second).</summary>
        const float VOICE_FOLLOW = 0.12f;
        /// <summary>Time constants of the master level and the loops' bus (Sound and Volume, the Ambience setting).</summary>
        const float MASTER_RAMP = 0.04f, BUS_RAMP = 0.08f;
        /// <summary>The bed and the voices follow the view a few times a second.</summary>
        const float SOUNDSCAPE_EVERY = 0.2f;
        /// <summary>One-shots that can sound at once.</summary>
        const int ONE_SHOTS = 12;

        /// <summary>Where each made-here loop's clip comes from (no files of these names exist).</summary>
        static readonly Dictionary<LoopChannel, string> MADE_HERE = new Dictionary<LoopChannel, string>
        {
            [LoopChannel.rain] = "rain (generated)",
            [LoopChannel.roof] = "roof rain (generated)",
            [LoopChannel.conveyor] = "conveyor rollers (generated)",
        };

        sealed class Loop
        {
            public LoopChannel ch;
            public AudioSource src;
            public float gain, target;
            public bool started;
        }

        /// <summary>One slot of the voice pool: a loop source with its own gain, pan and pitch, lent to one vehicle at a time.</summary>
        sealed class Slot
        {
            public VoiceKind kind;
            /// <summary>Its place in the pool (each slot starts at its own point in the loop).</summary>
            public int index;
            public AudioSource src;
            /// <summary>The vehicle it is lent to, or null while it fades out.</summary>
            public string id;
            public float gain, target, pan, panTarget, pitch = 1, pitchTarget = 1;
            public bool started;
        }

        GameRunner runner;
        WorldView world;
        int rate;
        readonly Dictionary<LoopChannel, Loop> loops = new Dictionary<LoopChannel, Loop>();
        readonly List<Slot> slots = new List<Slot>();
        readonly List<AudioSource> oneShots = new List<AudioSource>();
        /// <summary>Samples by file name (null: missing).</summary>
        readonly Dictionary<string, AudioClip> samples = new Dictionary<string, AudioClip>();
        /// <summary>The clip each loop channel plays, cut to its loop (null: missing, so that loop stays silent).</summary>
        readonly Dictionary<LoopChannel, AudioClip> loopClips = new Dictionary<LoopChannel, AudioClip>();
        readonly Dictionary<SoundId, AudioClip> synths = new Dictionary<SoundId, AudioClip>();
        readonly Dictionary<SoundId, float> last = new Dictionary<SoundId, float>();
        LoopLevels levels = new LoopLevels();
        bool soundOn = true, ambienceOn = true;
        float volume = 0.5f;
        /// <summary>Each kind of sound's level under Volume: placed in the world, in the ear, and the bed (Settings → Sound).</summary>
        float worldLevel = 1, alertLevel = 1, ambienceLevel = 1;
        float master, bus;
        bool suspended;
        float suspendCheckAt, nextSoundscape;
        bool pending = true;

        /// <summary>Where the sound is heard from: the camera's look-at point, zoom and yaw, and how far the view is inside.</summary>
        public ListenerView Listener { get; } = new ListenerView();

        AudioClip Sample(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            if (samples.TryGetValue(file, out var c)) return c;
            c = Resources.Load<AudioClip>($"Audio/{file}");
            // a one-shot falls back to its synth; a loop stays silent
            if (c == null) Debug.LogWarning($"WareFlow: no sound Resources/Audio/{file}.");
            samples[file] = c;
            return c;
        }

        AudioSource Source(string name, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var a = go.AddComponent<AudioSource>();
            a.playOnAwake = false;
            a.loop = loop;
            a.spatialBlend = 0;
            a.dopplerLevel = 0;
            a.volume = 0;
            return a;
        }

        AudioClip MakeClip(string name, float[] data)
        {
            var c = AudioClip.Create(name, Math.Max(1, data.Length), 1, rate, false);
            if (data.Length > 0) c.SetData(data, 0);
            return c;
        }

        void Start()
        {
            runner = GetComponent<GameRunner>();
            world = GetComponent<WorldView>();
            rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            // one listener; every sound is flat, placed by the soundscape's own sums
            foreach (var l in FindObjectsByType<AudioListener>()) l.enabled = false;
            var ear = new GameObject("Listener");
            ear.transform.SetParent(transform, false);
            ear.AddComponent<AudioListener>();
            ReadSettings();
            master = MasterLevel();
            bus = BusLevel();
            AudioListener.volume = master;
            foreach (var ch in Samples.LOOP_CHANNELS) loops[ch] = new Loop { ch = ch, src = Source($"Loop: {ch}", true) };
            // the voice pool, silent until a vehicle is lent a slot
            foreach (var kind in new[] { VoiceKind.engine, VoiceKind.forklift })
                for (int i = 0; i < SOUNDSCAPE.voices; i++)
                    slots.Add(new Slot { kind = kind, index = slots.Count, src = Source($"Voice: {kind} {i}", true) });
            for (int i = 0; i < ONE_SHOTS; i++) oneShots.Add(Source($"Sound {i}", false));
            // the rain, the roof and the conveyor need no file: they are made here and start at once (silent until needed)
            loopClips[LoopChannel.rain] = MakeClip(MADE_HERE[LoopChannel.rain], SoundSynth.Rain(rate, Samples.LOOP_SECONDS[LoopChannel.rain]));
            loopClips[LoopChannel.roof] = MakeClip(MADE_HERE[LoopChannel.roof], SoundSynth.RoofRain(rate, Samples.LOOP_SECONDS[LoopChannel.roof]));
            loopClips[LoopChannel.conveyor] = MakeClip(MADE_HERE[LoopChannel.conveyor], SoundSynth.Conveyor(rate, Samples.LOOP_SECONDS[LoopChannel.conveyor]));
            // every sample in now, as the original loads them all at once (a first play never waits on a load)
            foreach (var file in Samples.SampleFiles())
            {
                var c = Sample(file);
                if (c != null && c.loadState == AudioDataLoadState.Unloaded) c.LoadAudioData();
            }
            StartPending();
            // the site's life: day and night, the hall, reversing alarms, air brakes and the rest (GameAudioLife)
            StartLife();
            // the road's traffic: the distant hum and vehicles going by (GameAudioTraffic)
            StartTraffic();
            // world pass 5: gulls, the break area's talk, chargers, wind; scanners, levellers, lorries pulling away (GameAudioWorld5)
            StartWorld5();
            // real-world pass 7: fridge units, barn doors, a ship's horn in fog, an airliner over (GameAudioReal7)
            StartReal7();
            // real-world pass 8: lorries' engines stopped and started at the doors (GameAudioReal8)
            StartReal8();
        }

        void ReadSettings()
        {
            soundOn = GameSettings.Sound;
            volume = GameSettings.Volume;
            ambienceOn = GameSettings.Ambience;
            worldLevel = GameSettings.WorldVolume;
            alertLevel = GameSettings.AlertVolume;
            ambienceLevel = GameSettings.AmbienceVolume;
        }

        float MasterLevel() => soundOn ? volume * 0.6f : 0;

        /// <summary>The loops' and voices' bus: the Ambience setting, at the Ambience level.</summary>
        float BusLevel() => ambienceOn ? ambienceLevel : 0;

        void LateUpdate()
        {
            if (runner == null || runner.Net == null) return;
            float dt = Time.unscaledDeltaTime;
            float now = Time.unscaledTime;
            // sound stops while the window is minimised (the original suspends its audio while the page is hidden)
            if (now >= suspendCheckAt)
            {
                suspendCheckAt = now + 0.25f;
                bool hide = HudWindow.Minimised();
                if (hide != suspended)
                {
                    suspended = hide;
                    AudioListener.pause = hide;
                }
            }
            ReadSettings();
            if (world == null) world = GetComponent<WorldView>();
            var s = runner.Net.Active.state;
            UpdateListener(s);
            if (pending) StartPending();
            if (now >= nextSoundscape)
            {
                // the bed and the voices follow the view a few times a second; only the site on screen is heard
                nextSoundscape = now + SOUNDSCAPE_EVERY;
                bool paused = runner.Net.speed == 0 || s.gameOver;
                var sc = Soundscape.Of(s, Listener, paused, world != null ? world.RainOnScreen : 0);
                SetLoopLevels(sc.levels);
                SetVoices(sc.voices);
            }
            Ramp(dt);
            // the simulation's one-off sounds of this frame, where they happened; behind the title screen only the world's
            // own (a door, a pallet landing), not the chimes and warnings of notices about a game no one is playing
            foreach (var e in runner.frameEffects)
                if (e is SoundEffect se && (!runner.InTitle || (se.x != null && se.z != null)) && !LifeReplaces(se.id)) Play(se.id, se.x, se.z);
            UpdateLife(s, dt);
            UpdateTraffic(s, dt);
            UpdateWorld5(s, dt);
            UpdateReal7(s, dt);
            UpdateReal8(s);
        }

        /// <summary>
        /// The listener stands at the camera's look-at point; the view is inside as far as the roof is lifted away over the
        /// building, fading out a few metres past its walls.
        /// </summary>
        void UpdateListener(GameState s)
        {
            var cam = Camera.main;
            var rig = cam != null ? cam.GetComponent<CameraRig>() : null;
            if (rig == null) return;
            double x = rig.target.x;
            double z = -rig.target.z;
            Listener.x = x;
            Listener.z = z;
            Listener.zoom = rig.Zoom;
            // the original's yaw: screen-right on the plan is (sin yaw, -cos yaw), which is this rig's yaw turned a quarter
            Listener.yaw = (rig.yaw + 90) * Mathf.Deg2Rad;
            var bb = GetLayout(s).building;
            double outside = Math.Max(Math.Max(Math.Max(bb.x0 - x, x - bb.x1), Math.Max(bb.z0 - z, z - bb.z1)), 0);
            Listener.indoor = (world != null ? world.RoofLifted : 0) * Math.Max(0, 1 - outside / 8);
        }

        /// <summary>Start each loop and voice whose clip is ready; until then they wait (a missing sample's stays silent).</summary>
        void StartPending()
        {
            bool waiting = false;
            foreach (var l in loops.Values)
            {
                if (l.started) continue;
                if (!TryLoopClip(l.ch, out var clip))
                {
                    waiting = true;
                    continue;
                }
                // it then runs for good (silent at level 0); a missing sample's loop stays silent for good
                if (clip != null) StartLoop(l.src, clip, l.ch, Array.IndexOf(Samples.LOOP_CHANNELS, l.ch) * 0.37);
                l.started = true;
            }
            foreach (var slot in slots)
            {
                if (slot.started) continue;
                var ch = slot.kind == VoiceKind.engine ? LoopChannel.engine : LoopChannel.forklift;
                if (!TryLoopClip(ch, out var clip))
                {
                    waiting = true;
                    continue;
                }
                // each slot starts at its own point in the loop, so two voices never beat in step
                if (clip != null) StartLoop(slot.src, clip, ch, slot.index * 0.53);
                slot.started = true;
            }
            pending = waiting;
        }

        void StartLoop(AudioSource src, AudioClip clip, LoopChannel ch, double offset)
        {
            src.clip = clip;
            src.loop = true;
            src.volume = 0;
            src.Play();
            // start each loop at a different point so they never pulse together
            double at = offset % Samples.LOOP_SECONDS[ch];
            src.timeSamples = Mathf.Clamp((int)(at * clip.frequency), 0, Math.Max(0, clip.samples - 1));
        }

        /// <summary>
        /// The clip a loop channel plays, once its sample is in: true with the clip (or null for a missing sample), false
        /// while it is still loading. A decoded sample a few tens of milliseconds longer than its loop (an MP3 decoder that
        /// kept the encoder's priming or padding) is cut to the real loop, as the original's loop window does.
        /// </summary>
        bool TryLoopClip(LoopChannel ch, out AudioClip clip)
        {
            if (loopClips.TryGetValue(ch, out clip)) return true;
            var file = Samples.LOOP_FILES[ch];
            var c = Sample(file);
            if (c != null)
            {
                if (c.loadState == AudioDataLoadState.Unloaded) c.LoadAudioData();
                if (c.loadState == AudioDataLoadState.Loading) return false;
                if (c.loadState == AudioDataLoadState.Failed) c = null;
            }
            clip = c != null ? Windowed(c, Samples.LOOP_SECONDS[ch]) : null;
            loopClips[ch] = clip;
            return true;
        }

        static AudioClip Windowed(AudioClip clip, double loopSeconds)
        {
            int frames = clip.samples;
            int channels = clip.channels;
            int freq = clip.frequency;
            if (frames <= 0 || channels <= 0 || freq <= 0) return clip;
            var data = new float[frames * channels];
            if (!clip.GetData(data, 0)) return clip;
            var win = Samples.LoopWindow((double)frames / freq, loopSeconds, Samples.QuietHead(data, channels, freq));
            if (win == null) return clip;
            int start = (int)Math.Round(win.Value.start * freq);
            int len = Math.Min(frames - start, (int)Math.Round(loopSeconds * freq));
            if (len <= 0) return clip;
            var cut = new float[len * channels];
            Array.Copy(data, start * channels, cut, 0, len * channels);
            var o = AudioClip.Create($"{clip.name} (loop)", len, channels, freq, false);
            o.SetData(cut, 0);
            return o;
        }

        /// <summary>How loud each loop should be (0..1); changes ramp in over about a quarter of a second.</summary>
        void SetLoopLevels(LoopLevels lv)
        {
            // skip imperceptible changes, but always let a loop fall to true silence
            bool changed = false;
            foreach (var ch in Samples.LOOP_CHANNELS)
                if (Math.Abs(lv[ch] - levels[ch]) > 0.004 || (lv[ch] == 0 && levels[ch] != 0)) changed = true;
            if (!changed) return;
            levels = lv.Clone();
            foreach (var ch in Samples.LOOP_CHANNELS) loops[ch].target = (float)Math.Max(0, Math.Min(1, levels[ch])) * LOOP_MIX[ch];
        }

        /// <summary>
        /// The vehicles heard on their own right now: each keeps the slot it had, a newcomer takes a free one, and a slot
        /// whose vehicle has gone fades out. Gain, pan and pitch follow smoothly.
        /// </summary>
        void SetVoices(List<Voice> voices)
        {
            var wanted = new HashSet<string>();
            foreach (var v in voices) wanted.Add(v.id);
            // free the slots of vehicles no longer heard
            foreach (var slot in slots)
            {
                if (slot.id != null && !wanted.Contains(slot.id))
                {
                    slot.id = null;
                    slot.target = 0;
                }
            }
            foreach (var v in voices)
            {
                var slot = slots.Find(x => x.id == v.id);
                if (slot == null)
                {
                    slot = slots.Find(x => x.kind == v.kind && x.id == null);
                    // every slot of this kind is taken: it stays in the bed
                    if (slot == null) continue;
                    slot.id = v.id;
                    // a newcomer joins at its own place in the field, not sweeping across from wherever the slot last was
                    slot.pan = (float)v.pan;
                    slot.pitch = (float)v.pitch;
                }
                slot.target = (float)Math.Max(0, Math.Min(1, v.gain)) * VOICE_MIX;
                slot.panTarget = (float)v.pan;
                slot.pitchTarget = (float)v.pitch;
            }
        }

        /// <summary>Every level eases towards its target, as WebAudio's setTargetAtTime does.</summary>
        void Ramp(float dt)
        {
            float K(float tau) => 1 - Mathf.Exp(-dt / tau);
            master += (MasterLevel() - master) * K(MASTER_RAMP);
            if (Mathf.Abs(MasterLevel() - master) < 1e-4f) master = MasterLevel();
            if (!Mathf.Approximately(AudioListener.volume, master)) AudioListener.volume = master;
            float busTarget = BusLevel();
            bus += (busTarget - bus) * K(BUS_RAMP);
            if (Mathf.Abs(busTarget - bus) < 1e-4f) bus = busTarget;
            float kl = K(LOOP_RAMP / 3);
            foreach (var l in loops.Values)
            {
                l.gain += (l.target - l.gain) * kl;
                if (Mathf.Abs(l.target - l.gain) < 1e-5f) l.gain = l.target;
                // (the day's yard ambience turned down at night and inside: GameAudioLife)
                if (l.started) l.src.volume = l.gain * bus * (l.ch == LoopChannel.ambience ? ambienceScale : 1);
            }
            float kf = K(VOICE_FOLLOW);
            foreach (var slot in slots)
            {
                slot.gain += (slot.target - slot.gain) * kl;
                if (Mathf.Abs(slot.target - slot.gain) < 1e-5f) slot.gain = slot.target;
                slot.pan += (slot.panTarget - slot.pan) * kf;
                slot.pitch += (slot.pitchTarget - slot.pitch) * kf;
                if (!slot.started) continue;
                slot.src.volume = slot.gain * bus;
                slot.src.panStereo = slot.pan;
                slot.src.pitch = slot.pitch;
            }
        }

        /// <summary>A HUD sound (a click, a warning) in the ear.</summary>
        public void Play(SoundId id) => Play(id, null, null);

        /// <summary>A sound where something happened on the plan (x east, z south): quieter further from the view, and panned there.</summary>
        public void Play(SoundId id, double? x, double? z)
        {
            if (!soundOn || suspended || oneShots.Count == 0) return;
            if (!REGISTRY.TryGetValue(id, out var def)) return;
            float now = Time.unscaledTime;
            if (now - (last.TryGetValue(id, out var t) ? t : -10f) < def.cooldown) return;
            double gain = def.gain;
            double pan = 0;
            bool placed = x != null && z != null;
            if (placed)
            {
                double d = JsMath.Hypot(x.Value - Listener.x, z.Value - Listener.z);
                double reach = 45 / Math.Max(0.5, Listener.zoom);
                gain *= Math.Max(0, 1 - d / reach);
                if (gain < 0.05) return;
                // a placed sound comes from where it happened on screen (a reversing truck's beeper from its door)
                pan = Soundscape.PanOf(x.Value, z.Value, Listener);
            }
            // its kind's level: World sounds for one placed in the world, Alerts and clicks for one in the ear
            float level = placed ? worldLevel : alertLevel;
            if (level <= 0) return;
            gain *= level;
            last[id] = now;
            var clip = OneShotClip(id);
            if (clip == null) return;
            var src = FreeOneShot();
            src.Stop();
            src.clip = clip;
            src.volume = (float)gain;
            src.panStereo = (float)pan;
            src.Play();
        }

        AudioClip OneShotClip(SoundId id)
        {
            var c = Samples.SOUND_FILES.TryGetValue(id, out var file) ? Sample(file) : null;
            if (c != null) return c;
            if (!synths.TryGetValue(id, out c))
            {
                c = MakeClip($"{id} (synth)", SoundSynth.OneShot(id, rate));
                synths[id] = c;
            }
            return c;
        }

        /// <summary>A one-shot source that is free, or else the one nearest the end of its sound.</summary>
        AudioSource FreeOneShot()
        {
            AudioSource best = null;
            float bestLeft = float.MaxValue;
            foreach (var a in oneShots)
            {
                if (!a.isPlaying) return a;
                float left = a.clip != null ? a.clip.length - a.time : 0;
                if (left < bestLeft)
                {
                    bestLeft = left;
                    best = a;
                }
            }
            return best ?? oneShots[0];
        }

        /// <summary>What is loaded, how loud the loops are and which vehicles have a voice (for checks and debugging).</summary>
        public string DebugState()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"master {master:0.###}, bus {bus:0.###}, suspended {suspended}\n");
            foreach (var ch in Samples.LOOP_CHANNELS)
            {
                var l = loops[ch];
                sb.Append($"loop {ch}: {(l.started && l.src.isPlaying ? "playing" : "silent")} {l.gain:0.###} (level {levels[ch]:0.###})\n");
            }
            foreach (var s in slots) sb.Append($"voice {s.kind} {s.index}: {s.id ?? "-"} {s.gain:0.###} pan {s.pan:0.##} pitch {s.pitch:0.##}\n");
            sb.Append(LifeDebug());
            sb.Append(TrafficDebug());
            sb.Append(World5Debug());
            sb.Append(Real7Debug());
            sb.Append(Real8Debug());
            return sb.ToString();
        }
    }
}
