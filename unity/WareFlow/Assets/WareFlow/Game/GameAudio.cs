using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// The game's sound (the original `audio/audioService.ts` and `audio/soundscape.ts`), with the original's CC0 and
    /// freely licensed samples (Resources/Audio, credits in Resources/Audio/CREDITS.md): the yard's ambience always there, a little
    /// louder zoomed out; the few busiest trucks and forklifts near the view each with an engine or motor loop of its own,
    /// placed where it is and pitched by its speed (silent while paused); and the simulation's one-off sounds (a dock door,
    /// a pallet landing, the scanner, the cash register, a warning) where they happen, or in the ear for the HUD's own.
    /// The listener stands at the camera's look-at point, so sounds fade with distance from what is in view
    /// (full within 15 m, gone by 70 m, as the original's soundscape).
    /// </summary>
    [RequireComponent(typeof(GameRunner))]
    public sealed class GameAudio : MonoBehaviour
    {

        static readonly Dictionary<SoundId, string> FILES = new Dictionary<SoundId, string>
        {
            [SoundId.click] = "click", [SoundId.chime] = "chime", [SoundId.success] = "success", [SoundId.warning] = "warning", [SoundId.cash] = "cash",
            [SoundId.loadClunk] = "load-clunk", [SoundId.reverseBeep] = "reverse-beep", [SoundId.dockDoor] = "dock-door", [SoundId.forkLift] = "fork-lift",
            [SoundId.scan] = "scan", [SoundId.rackClunk] = "rack-clunk", [SoundId.breakdown] = "breakdown", [SoundId.engineIdle] = "engine-idle",
            [SoundId.forklift] = "forklift-motor",
        };

        /// <summary>Full level within this distance (m) of the look-at point, gone by this one; voices of each kind at once.</summary>
        const float NEAR = 15, FAR = 70;
        const int VOICES = 3;

        GameRunner runner;
        Transform listener;
        AudioSource ambience, ui;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        readonly List<AudioSource> engineVoices = new List<AudioSource>();
        readonly List<AudioSource> motorVoices = new List<AudioSource>();
        readonly List<AudioSource> oneShots = new List<AudioSource>();

        AudioClip Clip(string name)
        {
            if (clips.TryGetValue(name, out var c)) return c;
            c = Resources.Load<AudioClip>($"Audio/{name}");
            if (c == null) Debug.LogWarning($"WareFlow: no sound Resources/Audio/{name}.");
            clips[name] = c;
            return c;
        }

        static AudioSource Source(Transform parent, string name, bool spatial, bool loop, AudioClip clip)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var a = go.AddComponent<AudioSource>();
            a.playOnAwake = false;
            a.loop = loop;
            a.clip = clip;
            a.spatialBlend = spatial ? 1 : 0;
            a.rolloffMode = AudioRolloffMode.Linear;
            a.minDistance = NEAR;
            a.maxDistance = FAR;
            a.dopplerLevel = 0;
            return a;
        }

        void Start()
        {
            runner = GetComponent<GameRunner>();
            // one listener, on the ground where the camera looks
            foreach (var l in FindObjectsByType<AudioListener>()) l.enabled = false;
            listener = new GameObject("Listener").transform;
            listener.SetParent(transform, false);
            listener.gameObject.AddComponent<AudioListener>();
            ambience = Source(transform, "Ambience", false, true, Clip("yard-ambience"));
            ambience.Play();
            ui = Source(transform, "HUD sounds", false, false, null);
            for (int i = 0; i < VOICES; i++)
            {
                engineVoices.Add(Source(transform, $"Engine voice {i}", true, true, Clip("engine-idle")));
                motorVoices.Add(Source(transform, $"Forklift voice {i}", true, true, Clip("forklift-motor")));
            }
            for (int i = 0; i < 8; i++) oneShots.Add(Source(transform, $"Sound {i}", true, false, null));
        }

        void Update()
        {
            if (runner?.Net == null) return;
            // the player's sound settings: on or off, the volume, and the yard's ambience
            AudioListener.volume = GameSettings.Sound ? GameSettings.Volume : 0;
            var cam = Camera.main;
            var rig = cam != null ? cam.GetComponent<CameraRig>() : null;
            Vector3 look = rig != null ? rig.target : Vector3.zero;
            listener.position = look;
            if (rig != null) listener.rotation = Quaternion.Euler(0, rig.yaw, 0);
            // zoom 1 is the default view; closer views are louder, the ambience a little louder over the whole site
            float zoom = rig != null ? 85f / Mathf.Max(1, rig.distance) : 1;
            float zg = Mathf.Clamp(0.35f + 0.58f * zoom, 0.5f, 1.4f);
            ambience.volume = GameSettings.Ambience ? Mathf.Clamp01(0.35f + 0.25f * Mathf.Clamp01((1.1f - zoom) / (1.1f - 0.42f))) : 0;
            var s = runner.Net.Active.state;
            bool paused = runner.speed == 0;
            // the busiest trucks and forklifts near the view, each with a loop of its own
            var trucks = new List<(float w, Vector3 at, float speed, float gain)>();
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count == 0) continue;
                float engine = t.status == TruckStatus.approaching || t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || t.status == TruckStatus.leaving ? 1
                    : t.status == TruckStatus.waitingAtGate ? 0.6f : t.status == TruckStatus.queued ? 0.5f : t.status == TruckStatus.waiting ? 0.35f
                    : t.status == TruckStatus.loading || t.status == TruckStatus.unloading ? 0.3f : 0;
                if (engine <= 0) continue;
                var at = new Vector3((float)t.pts[0].x, 1, (float)-t.pts[0].z);
                trucks.Add((engine * Falloff(Vector3.Distance(at, look)), at, (float)t.speed, Mathf.Clamp01(engine * zg)));
            }
            var forklifts = new List<(float w, Vector3 at, float speed, float gain)>();
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                bool working = f.speed > 0.05 || f.status == ForkliftStatus.pickingUp || f.status == ForkliftStatus.droppingOff;
                if (!working) continue;
                var at = new Vector3((float)f.x, (float)Sim.Layout.Site.FLOOR_Y + 0.5f, (float)-f.z);
                forklifts.Add((Falloff(Vector3.Distance(at, look)), at, (float)f.speed, Mathf.Clamp01(zg * zg)));
            }
            Voice(engineVoices, trucks, paused, 0.55f, 0.85f, 0.09f);
            Voice(motorVoices, forklifts, paused, 0.5f, 0.9f, 0.12f);
            // the simulation's one-off sounds of this frame
            foreach (var e in runner.frameEffects)
            {
                if (!(e is SoundEffect se) || !FILES.TryGetValue(se.id, out var file)) continue;
                var clip = Clip(file);
                if (clip == null) continue;
                if (se.x != null && se.z != null)
                {
                    var src = oneShots.Find(a => !a.isPlaying) ?? oneShots[0];
                    src.transform.position = new Vector3((float)se.x.Value, 1, (float)-se.z.Value);
                    src.PlayOneShot(clip, 0.8f);
                }
                else ui.PlayOneShot(clip, 0.6f);
            }
        }

        /// <summary>1 within NEAR, smoothly down to 0 at FAR.</summary>
        static float Falloff(float d)
        {
            if (d <= NEAR) return 1;
            if (d >= FAR) return 0;
            float t = (d - NEAR) / (FAR - NEAR);
            return 1 - t * t * (3 - 2 * t);
        }

        /// <summary>
        /// Give the loudest few their own loop, placed where they are (Unity fades it with distance from the listener) and
        /// pitched by their speed, at their weight times the zoom gain.
        /// </summary>
        static void Voice(List<AudioSource> voices, List<(float w, Vector3 at, float speed, float gain)> heard, bool paused, float level, float basePitch, float pitchPerMs)
        {
            heard.Sort((a, b) => b.w.CompareTo(a.w));
            for (int i = 0; i < voices.Count; i++)
            {
                var v = voices[i];
                if (paused || i >= heard.Count || heard[i].w < 0.08f)
                {
                    if (v.isPlaying) v.Stop();
                    continue;
                }
                v.transform.position = heard[i].at;
                v.volume = level * heard[i].gain;
                v.pitch = basePitch + pitchPerMs * Mathf.Min(6, heard[i].speed);
                if (!v.isPlaying)
                {
                    v.time = Random.Range(0, v.clip != null ? v.clip.length * 0.9f : 0);
                    v.Play();
                }
            }
        }

        /// <summary>A HUD sound (a click, a warning) in the ear.</summary>
        public void Play(SoundId id)
        {
            if (ui != null && FILES.TryGetValue(id, out var file) && Clip(file) != null) ui.PlayOneShot(Clip(file), 0.6f);
        }
    }
}
