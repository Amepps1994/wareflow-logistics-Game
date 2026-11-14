using System.Collections.Generic;
using UnityEngine;

namespace WareFlow.Game
{
    /// <summary>
    /// Tracks on the ground (graphics round 8). Snow used to lie evenly, the lanes as white as the verges however many
    /// lorries and forklifts went up and down them, and a yard drying after a shower dried everywhere at once. Now every
    /// wheel and every person on the site leaves a track in a map over the site (the site field's box, 1,024 texels a side,
    /// some 15-20 cm each): in lying snow the wheels press it down to grey slush in pairs of ruts that follow the lanes and
    /// the turns into the doors, and people tread paths across it; fresh snow fills them in again while it falls, and they
    /// stay until it melts. On a yard drying after rain the traffic's lanes dry first, paler and duller than the wet ground
    /// either side, as a road's do. VertexLit reads the map on the ground and on what is painted on it (_WfTrackTex).
    ///
    /// The map is drawn on the CPU (a segment a wheel from where it was to where it is, ten times a second) and uploaded
    /// only when it changed, five times a second at most; nothing at all is done while there is neither snow lying nor a
    /// drying yard (in the rain itself the yard is wet all over), and VertexLit reads it only then (_WF_TRACKS).
    /// </summary>
    public sealed partial class WorldView
    {
        const int TRACK_TEXELS = 1024;
        const float TRACK_RATE = 10;
        static readonly int ID_TRACK_TEX = Shader.PropertyToID("_WfTrackTex"), ID_TRACK_BOX = Shader.PropertyToID("_WfTrackBox"), ID_TRACK = Shader.PropertyToID("_WfTrack");

        /// <summary>The bench's switch (-wareflowBenchOff tracks): no tracks made or drawn.</summary>
        public static bool NoTracks;

        /// <summary>The pictures' switch (HudShot tracks:off): the tracks kept but not drawn, for a before and after of the same moment.</summary>
        public static bool HideTracks;

        Texture2D trackTex;
        byte[] trackPx;
        bool trackDirty, trackAny;
        float trackAt, trackFade, trackUploadAt;
        Vector4 trackBox;
        float trackScale;
        /// <summary>Where each wheel (or person) was at the last stamp: their transform and which of its wheels.</summary>
        readonly Dictionary<Transform, Vector3[]> trackLast = new Dictionary<Transform, Vector3[]>();
        readonly List<Transform> trackSeen = new List<Transform>();
        readonly List<Transform> trackGone = new List<Transform>();

        /// <summary>
        /// This frame's tracks (from WorldGraphics8): stamped while snow lies or the yard is wet, faded as fresh snow falls,
        /// cleared when both have gone; the shader's switch and how the ground shows them.
        /// </summary>
        void UpdateTracks(bool paused)
        {
            float snowLying = lying, wetGround = wet * (1 - lying);
            // (while it rains the yard is wet all over and any track is washed out at once: nothing to show, nothing done;
            // the drying lanes come once the rain stops)
            bool drying = wetGround > 0.05f && look.rain < 0.05f;
            bool want = !NoTracks && SiteFieldOn && fieldSize > 0 && (snowLying > 0.05f || drying);
            if (!drying) wetGround = 0;
            if (!want)
            {
                if (trackAny) ClearTracks();
                Shader.SetGlobalVector(ID_TRACK, Vector4.zero);
                TrackKeyword(false);
                return;
            }
            if (trackTex == null)
            {
                trackTex = new Texture2D(TRACK_TEXELS, TRACK_TEXELS, TextureFormat.R8, false, true)
                {
                    name = "WareFlow tracks", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave,
                };
                trackPx = new byte[TRACK_TEXELS * TRACK_TEXELS];
                trackTex.SetPixelData(trackPx, 0);
                trackTex.Apply(false, false);
            }
            // the map lies over the site field's box
            var box = new Vector4(fieldBox.x, fieldBox.y, 1 / fieldSize, 1 / fieldSize);
            if (box != trackBox)
            {
                trackBox = box;
                trackScale = TRACK_TEXELS / fieldSize;
                ClearTracks();
            }
            if (!paused && Time.unscaledTime - trackAt >= 1f / TRACK_RATE)
            {
                float dt = Mathf.Min(0.5f, Time.unscaledTime - trackAt);
                trackAt = Time.unscaledTime;
                StampTracks();
                // fresh snow fills the ruts in (a heavy fall in a minute or so of watching)
                float refill = look.snow * 0.025f;
                if (refill > 0.001f) FadeTracks(refill * dt);
            }
            // (uploaded at most five times a second: a wheel moves a few tens of centimetres between)
            if (trackDirty && Time.unscaledTime - trackUploadAt >= 0.2f)
            {
                trackUploadAt = Time.unscaledTime;
                trackTex.SetPixelData(trackPx, 0);
                trackTex.Apply(false, false);
                trackDirty = false;
            }
            Shader.SetGlobalTexture(ID_TRACK_TEX, trackTex);
            Shader.SetGlobalVector(ID_TRACK_BOX, trackBox);
            // x on; y how much snow lies (the ruts' slush), z how wet the ground is (the dried lanes)
            Shader.SetGlobalVector(ID_TRACK, HideTracks ? Vector4.zero : new Vector4(1, snowLying, wetGround, 0));
            TrackKeyword(!HideTracks);
        }

        static bool trackKeywordOn;

        /// <summary>VertexLit's tracks variant (_WF_TRACKS) on only while there are tracks to show: in fine weather no pixel pays for them.</summary>
        static void TrackKeyword(bool on)
        {
            if (on == trackKeywordOn) return;
            trackKeywordOn = on;
            if (on) Shader.EnableKeyword("_WF_TRACKS");
            else Shader.DisableKeyword("_WF_TRACKS");
        }

        void ClearTracks()
        {
            if (trackPx != null) System.Array.Clear(trackPx, 0, trackPx.Length);
            trackLast.Clear();
            trackDirty = trackPx != null;
            trackAny = false;
            trackFade = 0;
        }

        /// <summary>Every texel's track weakened by `amount` (0..1), spread over frames a byte at a time.</summary>
        void FadeTracks(float amount)
        {
            trackFade += amount * 255;
            int step = Mathf.FloorToInt(trackFade);
            // (a few levels at a time: each pass reads the whole map, so it runs a time or two a second, not every stamp)
            if (step < 4 || !trackAny) return;
            trackFade -= step;
            bool any = false;
            for (int i = 0; i < trackPx.Length; i++)
            {
                int v = trackPx[i];
                if (v == 0) continue;
                v = Mathf.Max(0, v - step);
                trackPx[i] = (byte)v;
                if (v > 0) any = true;
            }
            trackAny = any;
            trackDirty = true;
        }

        /// <summary>
        /// The wheels of every vehicle on the ground (by its shade: two axles near its ends, a wheel at each side) and every
        /// person, from where each was at the last stamp to where it is now.
        /// </summary>
        void StampTracks()
        {
            trackSeen.Clear();
            foreach (var v in forkliftViews.Values) Wheels(v.shade, 0.22f, 1f);
            foreach (var v in truckViews.Values)
                foreach (var t in v.shades) Wheels(t, 0.32f, 1f);
            if (tractorView != null)
                foreach (var t in tractorView.shades) Wheels(t, 0.32f, 1f);
            foreach (var c in staffCars.Values)
                if (c.centre != null && c.centre.gameObject.activeInHierarchy) Wheels(c.centre, 0.2f, 0.9f, c.length, TrafficModels.Width(c.kind));
            foreach (var t in traffic)
                if (t.root != null && t.root.gameObject.activeInHierarchy) Wheels(t.root, 0.2f, 0.9f, t.len, t.width, true);
            foreach (var p in personViews.Values) Feet(p.root);
            foreach (var d in drivers.Values) Feet(d.person.root);
            foreach (var w in walkers) Feet(w.pv.root);
            // (the office's visitors on their way in and out: WorldOffice8)
            foreach (var v in visitorViews.Values) Feet(v.root);
            // (whatever has gone forgets where it was)
            trackGone.Clear();
            foreach (var k in trackLast.Keys) if (!trackSeen.Contains(k)) trackGone.Add(k);
            foreach (var k in trackGone) trackLast.Remove(k);
        }

        /// <summary>
        /// One vehicle's four wheels: by its ground shade (GroundShade: its length + 1.2 m and width + 1.1 m in the scale),
        /// or its own `len` and `width` given; `front` for a road vehicle whose origin is its front bumper.
        /// </summary>
        void Wheels(Transform t, float tyre, float press, float len = 0, float width = 0, bool front = false)
        {
            if (t == null || !t.gameObject.activeInHierarchy) return;
            var fwd = t.rotation * Vector3.right;
            fwd.y = 0;
            if (fwd.sqrMagnitude < 1e-6f) return;
            fwd.Normalize();
            var side = new Vector3(-fwd.z, 0, fwd.x);
            if (len <= 0)
            {
                var s = t.localScale;
                len = Mathf.Max(0.8f, s.x - 1.2f);
                width = Mathf.Max(0.8f, s.z - 1.1f);
            }
            var mid = t.position - (front ? fwd * (len / 2) : Vector3.zero);
            // (inside the hall there is no snow and no rain: nothing to press)
            if (InBuildingBox(mid)) return;
            float ax = len * 0.36f, half = width / 2 - tyre / 2;
            var now = new[]
            {
                mid + fwd * ax + side * half, mid + fwd * ax - side * half,
                mid - fwd * ax + side * half, mid - fwd * ax - side * half,
            };
            Stamp(t, now, tyre, press);
        }

        /// <summary>A person's path (a tread some 30 cm wide, lighter than a wheel's: it takes many feet to tread a path).</summary>
        void Feet(Transform t)
        {
            if (t == null || !t.gameObject.activeInHierarchy) return;
            var p = t.position;
            if (p.y > 0.4f || InBuildingBox(p)) return;
            Stamp(t, new[] { p }, 0.3f, 0.35f);
        }

        void Stamp(Transform key, Vector3[] now, float width, float press)
        {
            trackSeen.Add(key);
            if (trackLast.TryGetValue(key, out var was) && was.Length == now.Length)
            {
                for (int i = 0; i < now.Length; i++)
                {
                    var a = was[i];
                    var b = now[i];
                    float d = (b - a).sqrMagnitude;
                    // (still: wait until it has moved a centimetre)
                    if (d < 1e-4f) continue;
                    // (jumped, as a vehicle placed somewhere new does: no track between; and only on the ground)
                    if (d <= 36 && b.y <= 0.6f) Segment(a, b, width, press);
                    was[i] = b;
                }
            }
            else trackLast[key] = (Vector3[])now.Clone();
        }

        /// <summary>A track from a to b (Unity's plan) `width` across, pressed to `press` (0..1) at its middle, soft at its edges.</summary>
        void Segment(Vector3 a, Vector3 b, float width, float press)
        {
            float s = trackScale;
            float ax = (a.x - trackBox.x) * s, az = (a.z - trackBox.y) * s, bx = (b.x - trackBox.x) * s, bz = (b.z - trackBox.y) * s;
            float r = Mathf.Max(0.75f, width * 0.5f * s);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, bx) - r - 1)), x1 = Mathf.Min(TRACK_TEXELS - 1, Mathf.CeilToInt(Mathf.Max(ax, bx) + r + 1));
            int z0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(az, bz) - r - 1)), z1 = Mathf.Min(TRACK_TEXELS - 1, Mathf.CeilToInt(Mathf.Max(az, bz) + r + 1));
            if (x0 > x1 || z0 > z1) return;
            float dx = bx - ax, dz = bz - az, ll = dx * dx + dz * dz;
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f - ax, pz = z + 0.5f - az;
                    float tRaw = ll > 1e-6f ? (px * dx + pz * dz) / ll : 1;
                    // (half open: the round at its start is the last segment's end, pressed already, so a wheel's track is
                    // as deep all along and not beaded at every stamp)
                    if (tRaw <= 0) continue;
                    float t = Mathf.Min(1, tRaw);
                    float ex = px - dx * t, ez = pz - dz * t;
                    float dist = Mathf.Sqrt(ex * ex + ez * ez);
                    float k = Mathf.Clamp01((r + 0.5f - dist) / 1.0f) * press;
                    if (k <= 0) continue;
                    int i = z * TRACK_TEXELS + x;
                    // (each pass presses a little more: a rut deepens as the traffic goes on using it)
                    int v = trackPx[i];
                    int want = Mathf.Min(255, v + Mathf.RoundToInt(k * 90));
                    if (want > v)
                    {
                        trackPx[i] = (byte)want;
                        trackDirty = true;
                        trackAny = true;
                    }
                }
        }
    }
}
