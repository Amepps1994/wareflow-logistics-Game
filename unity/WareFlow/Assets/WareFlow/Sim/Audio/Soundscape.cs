using System;
using System.Collections.Generic;
using WareFlow.Sim.Layout;

namespace WareFlow.Sim.Audio
{
    /// <summary>Where the sound is heard from: the camera's look-at point on the ground, its zoom, yaw, and how far inside.</summary>
    public sealed class ListenerView
    {
        /// <summary>Camera look-at point on the ground (the plan's x east, z south).</summary>
        public double x, z;
        /// <summary>Camera zoom (1 ≈ default view, larger is closer).</summary>
        public double zoom = 1;
        /// <summary>The camera's yaw (the original CameraRig.yaw, radians): which way is screen-right on the ground, for panning. Front-on when missing.</summary>
        public double? yaw;
        /// <summary>How far the view is inside the warehouse (0 outside, 1 looking into it with the roof lifted away).</summary>
        public double? indoor;
    }

    /// <summary>The soundscape's tuning (the original's SOUNDSCAPE).</summary>
    public static class SOUNDSCAPE
    {
        /// <summary>Full level within this distance (m) of the look-at point…</summary>
        public const double near = 15;
        /// <summary>…fading to nothing at this distance.</summary>
        public const double far = 70;
        public const double ambienceBase = 0.35;
        /// <summary>Extra ambience at the widest zoom.</summary>
        public const double ambienceWide = 0.25;
        /// <summary>Voices of each kind at once (one loop source each).</summary>
        public const int voices = 3;
        /// <summary>A vehicle below this weight gets no voice of its own.</summary>
        public const double voiceFloor = 0.08;
        /// <summary>How much a vehicle with a voice still adds to the bed.</summary>
        public const double voiced = 0.3;
        /// <summary>Metres from the look-at point to the edge of the stereo field at zoom 1 (the field shrinks as the view zooms in).</summary>
        public const double panReach = 46;
        /// <summary>How much of the rain on the yard is still heard fully inside, and how much of the roof's drumming outside.</summary>
        public const double rainIndoor = 0.45;
        public const double roofOutdoor = 0.25;
        /// <summary>Each moving load's share of the conveyor loop, and the most the loop reaches however many there are.</summary>
        public const double conveyorPerLoad = 0.22;
        public const double conveyorMax = 0.6;
    }

    public enum VoiceKind { engine, forklift }

    /// <summary>One vehicle heard on its own: where it is, how loud, how fast its engine runs, and where it sits across the screen.</summary>
    public sealed class Voice
    {
        public VoiceKind kind;
        public string id;
        public double x, z;
        /// <summary>0..1</summary>
        public double gain;
        /// <summary>Playback rate of the loop: 1 is the recording's pitch.</summary>
        public double pitch;
        /// <summary>-1 (left) .. 1 (right).</summary>
        public double pan;
    }

    /// <summary>What the view should sound like: the bed's loop levels and the vehicles heard on their own.</summary>
    public sealed class SoundscapeMix
    {
        public LoopLevels levels;
        public List<Voice> voices;
    }

    /// <summary>
    /// The soundscape (the original `audio/soundscape.ts`): what the view on screen should sound like. Pure (state +
    /// camera in, levels and voices out) so it runs in tests.
    ///
    /// Two layers:
    /// - The bed: continuous loops whose levels follow the view.
    ///   engine: trucks with their engines running, near the camera. Moving trucks count fully, trucks idling at the gate
    ///   or in staging a little less, trucks at a dock (refrigeration units and idling while the crew works) least.
    ///   forklift: forklifts that are driving or lifting, near the camera; louder when zoomed in, since they are small
    ///   and inside the building.
    ///   ambience: the yard's background, always there, a little louder when zoomed out over the whole site.
    ///   rain and roof: the rain on the yard, and the rain drumming on the warehouse's metal roof, which takes over as
    ///   the view goes inside (the roof lifted away over the building): the same weather, heard from under it.
    ///   conveyor: the rollers running under loads on the conveyors near the view, held low so a large hub's lines never
    ///   drown the rest.
    /// - The voices: the few loudest vehicles of each kind near the look-at point get a loop of their own, panned to
    ///   where they are on screen and pitched by their speed, so a forklift crossing the view is heard crossing it and a
    ///   truck pulling away is heard working harder. A vehicle with a voice counts for less in the bed, which keeps
    ///   carrying the distant mass.
    ///
    /// Contributions fall off with distance from the camera's look-at point (full within 15 m, gone by 70 m) and grow as
    /// the camera zooms in. Sums are soft-saturated, so ten trucks are louder than one but never clip. When the game is
    /// paused nothing moves, so engines and forklifts fall silent and only the ambience remains.
    /// </summary>
    public static class Soundscape
    {
        /// <summary>Engine weight per truck status (0 = engine off or truck not on the map).</summary>
        static double EngineWeight(TruckStatus status)
        {
            switch (status)
            {
                case TruckStatus.approaching:
                case TruckStatus.movingToDock:
                case TruckStatus.docking:
                case TruckStatus.leaving:
                case TruckStatus.inTransit:
                    return 1;
                case TruckStatus.waitingAtGate: return 0.6;
                case TruckStatus.queued: return 0.5;
                case TruckStatus.waiting: return 0.35;
                case TruckStatus.loading: return 0.3;
                case TruckStatus.unloading: return 0.3;
                default: return 0;
            }
        }

        /// <summary>Truck statuses in which the engine is only idling (a lower, steadier note).</summary>
        static bool Idling(TruckStatus status) =>
            status == TruckStatus.waitingAtGate || status == TruckStatus.queued || status == TruckStatus.waiting || status == TruckStatus.loading || status == TruckStatus.unloading;

        static double Clamp01(double v) => Math.Max(0, Math.Min(1, v));

        static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(hi, v));

        /// <summary>1 within `near`, smoothly down to 0 at `far`.</summary>
        public static double Falloff(double d)
        {
            if (d <= SOUNDSCAPE.near) return 1;
            if (d >= SOUNDSCAPE.far) return 0;
            double t = (d - SOUNDSCAPE.near) / (SOUNDSCAPE.far - SOUNDSCAPE.near);
            return 1 - t * t * (3 - 2 * t);
        }

        /// <summary>Closer views are louder: about 1 at the default zoom, 0.55 fully zoomed out, 1.4 zoomed right in.</summary>
        public static double ZoomGain(double zoom) => Math.Max(0.5, Math.Min(1.4, 0.35 + 0.58 * zoom));

        static double Saturate(double x) => 1 - JsMath.Exp(-x);

        /// <summary>
        /// Where a point on the ground sits across the screen: -1 at the left edge of the stereo field, 1 at the right, 0
        /// under the look-at point. Screen-right on the ground is (sin yaw, -cos yaw), as the camera rig pans.
        /// </summary>
        public static double PanOf(double x, double z, ListenerView view)
        {
            double yaw = view.yaw ?? Math.PI / 4;
            double across = (x - view.x) * JsMath.Sin(yaw) - (z - view.z) * JsMath.Cos(yaw);
            return Clamp(across / (SOUNDSCAPE.panReach / Math.Max(0.42, view.zoom)), -1, 1);
        }

        struct Contribution
        {
            public VoiceKind kind;
            public string id;
            public double x, z;
            /// <summary>Weight × falloff: how much it adds before the zoom gain.</summary>
            public double w;
            public double pitch;
        }

        /// <summary>The pitch of a truck's engine: a low idle at rest, rising with road speed (TRUCK speeds reach about 9 m/s).</summary>
        public static double EnginePitch(TruckStatus status, double speed)
        {
            if (Idling(status)) return 0.84;
            return 0.94 + 0.24 * Clamp01(Math.Abs(speed) / 9);
        }

        /// <summary>The pitch of a forklift's motor: a steady note for a lift, rising with travel speed (about 3 m/s flat out).</summary>
        public static double ForkliftPitch(double speed, bool lifting)
        {
            if (Math.Abs(speed) <= 0.3) return lifting ? 0.96 : 1;
            return 0.9 + 0.32 * Clamp01(Math.Abs(speed) / 3);
        }

        /// <summary>Every vehicle that makes a sound, with its weight for the view.</summary>
        static List<Contribution> Contributions(GameState s, ListenerView view)
        {
            var o = new List<Contribution>();
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!t.spawned || t.pts.Count == 0) continue;
                double w = EngineWeight(t.status);
                if (w == 0) continue;
                double x = 0;
                double z = 0;
                foreach (var p in t.pts)
                {
                    x += p.x;
                    z += p.z;
                }
                x /= t.pts.Count;
                z /= t.pts.Count;
                o.Add(new Contribution { kind = VoiceKind.engine, id = t.id, x = x, z = z, w = w * Falloff(JsMath.Hypot(x - view.x, z - view.z)), pitch = EnginePitch(t.status, t.speed) });
            }
            foreach (var f in s.forklifts.ValuesInPlace)
            {
                bool driving = Math.Abs(f.speed) > 0.3;
                bool lifting = Math.Abs(f.fork - f.prevFork) > 1e-3;
                if (!driving && !lifting) continue;
                o.Add(new Contribution { kind = VoiceKind.forklift, id = f.id, x = f.x, z = f.z, w = (driving ? 0.8 : 0.45) * Falloff(JsMath.Hypot(f.x - view.x, f.z - view.z)), pitch = ForkliftPitch(f.speed, lifting) });
            }
            return o;
        }

        /// <summary>
        /// The bed's ambience and rain for the view (`rainfall` 0..1 is the rain on screen, which carries on through a
        /// pause: the sky does not stop): the rain on the yard gives way to the drumming on the roof as the view goes inside.
        /// </summary>
        static void Background(LoopLevels into, ListenerView view, double rainfall)
        {
            double wide = Clamp01((1.1 - view.zoom) / (1.1 - 0.42));
            double rain = Clamp01(rainfall);
            double inside = Clamp01(view.indoor ?? 0);
            into.ambience = Clamp01(SOUNDSCAPE.ambienceBase + SOUNDSCAPE.ambienceWide * wide);
            into.rain = rain * 0.9 * (1 - (1 - SOUNDSCAPE.rainIndoor) * inside);
            into.roof = rain * (SOUNDSCAPE.roofOutdoor + (1 - SOUNDSCAPE.roofOutdoor) * inside);
        }

        /// <summary>
        /// The conveyors' rollers for the view: each load moving on a line near the look-at point adds its share, soft-
        /// saturated and held to SOUNDSCAPE.conveyorMax, louder zoomed in. Silent when nothing on the lines moves.
        /// </summary>
        public static double ConveyorLevel(GameState s, ListenerView view)
        {
            var docks = Conveyors.ConveyorDocks(s.docks);
            if (docks.Count == 0) return 0;
            var net = Conveyors.ConveyorNetOf(Site.GetLayout(s), docks);
            if (net == null) return 0;
            double sum = 0;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (!(p.loc is PalletOnConveyor c) || c.s == c.ps) continue;
                if (c.seg == null || !net.segments.TryGetValue(c.seg, out var seg) || seg == null) continue;
                var at = Conveyors.PointAt(seg, c.s);
                sum += SOUNDSCAPE.conveyorPerLoad * Falloff(JsMath.Hypot(at.x - view.x, at.z - view.z));
            }
            return Math.Min(SOUNDSCAPE.conveyorMax, Saturate(sum * ZoomGain(view.zoom)));
        }

        /// <summary>The bed's engine and forklift levels from contributions, each weighted by `share` (1 for all of it).</summary>
        static void BedLevels(LoopLevels into, List<Contribution> list, double zg, Func<Contribution, double> share)
        {
            double engine = 0;
            double forklift = 0;
            foreach (var c in list)
            {
                if (c.kind == VoiceKind.engine) engine += c.w * share(c);
                else forklift += c.w * share(c);
            }
            into.engine = Clamp01(Saturate(engine * 1.5 * zg));
            into.forklift = Clamp01(Saturate(forklift * 1.4 * zg * zg));
        }

        /// <summary>
        /// Loop levels for the view with every vehicle in the bed (no voices); `rainfall` is how hard it is raining (0..1,
        /// from the weather on screen: the world passes what it draws, so Settings → Weather off is silent too).
        /// </summary>
        public static LoopLevels LoopLevels(GameState s, ListenerView view, bool paused, double rainfall = 0)
        {
            var lv = new LoopLevels();
            if (!paused)
            {
                BedLevels(lv, Contributions(s, view), ZoomGain(view.zoom), _ => 1);
                lv.conveyor = ConveyorLevel(s, view);
            }
            Background(lv, view, rainfall);
            return lv;
        }

        /// <summary>
        /// The whole soundscape for the view: the loudest few vehicles of each kind as voices of their own, panned and
        /// pitched, and the bed under them with those vehicles turned down in it.
        /// </summary>
        public static SoundscapeMix Of(GameState s, ListenerView view, bool paused, double rainfall = 0)
        {
            var levels = new LoopLevels();
            var voices = new List<Voice>();
            if (paused)
            {
                Background(levels, view, rainfall);
                return new SoundscapeMix { levels = levels, voices = voices };
            }
            double zg = ZoomGain(view.zoom);
            var all = Contributions(s, view);
            var voiced = new HashSet<string>();
            foreach (var kind in new[] { VoiceKind.engine, VoiceKind.forklift })
            {
                var pick = new List<Contribution>();
                foreach (var c in all) if (c.kind == kind && c.w >= SOUNDSCAPE.voiceFloor) pick.Add(c);
                pick.StableSort((a, b) => b.w - a.w);
                for (int i = 0; i < pick.Count && i < SOUNDSCAPE.voices; i++)
                {
                    var c = pick[i];
                    voiced.Add(c.id);
                    double gain = Clamp01(c.w * (kind == VoiceKind.engine ? zg : zg * zg));
                    voices.Add(new Voice { kind = kind, id = c.id, x = c.x, z = c.z, gain = gain, pitch = c.pitch, pan = PanOf(c.x, c.z, view) });
                }
            }
            BedLevels(levels, all, zg, c => voiced.Contains(c.id) ? SOUNDSCAPE.voiced : 1);
            levels.conveyor = ConveyorLevel(s, view);
            Background(levels, view, rainfall);
            return new SoundscapeMix { levels = levels, voices = voices };
        }
    }
}
