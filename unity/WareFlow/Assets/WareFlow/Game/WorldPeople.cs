using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Staff on foot and forklift drivers (the original `render/layers/people.ts`): low-poly people with a face and hair
    /// of their own (from their staff number), a white hard hat and a hi-vis vest in their role's colour on the floor,
    /// shirt sleeves and a lanyard at a desk in the office. Walkers swing their legs and arms and bob with each step; a
    /// driver sits on every crewed forklift with both hands on the wheel; someone on a break sits on a bench. At their posts
    /// they are posed from their work (WorkPoseOf): a checker with a docked truck at the door holds a tablet, and turns to
    /// scan each pallet a forklift brings out of or into the trailer; a sorter scans, labels and confirms the pallet on the
    /// bench, in step with the sort itself; with nothing to check they hold the scanner low at their side. The vests take
    /// the Vest colours setting (standard, or the colour-blind palette), and with reduced motion the scanning arm holds still.
    ///
    /// Seen from the tactical camera's height, people are mostly hats and shoulders, so those carry the look: a glossy hard
    /// hat whose crown is the brightest thing on them, a vest whose top faces catch more light, reflective braces over the
    /// shoulders and bands round the body that glow faintly after dark, gloved hands, and a scanner or tablet screen lit
    /// at night. Their material ignores the weather's wet and snow (so a hard hat never turns to a snowball).
    /// </summary>
    public sealed partial class WorldView
    {
        const float HIP = 0.86f;
        const float SHOULDER = HIP + 0.56f;
        const string SHIRT = "#2b3550", TROUSERS = "#30384a", BOOT = "#1d222c", EYE = "#1d222c";
        /// <summary>Work gloves (floor staff), the hard hat's shell and brim, and the reflective tape.</summary>
        const string GLOVE = "#4a5262", HAT = "#fbfcfe", BRIM = "#dfe4ec", TAPE = "#e6edf7";
        /// <summary>The reflective tape's glow after dark (low: it gives back the site's lamps, it is no lamp), the screens', the hat's gloss and the vest's top faces.</summary>
        const float TAPE_GLOW = 0.25f, SCREEN_GLOW = 0.5f, HAT_GLOSS = 0.55f, VEST_TOP = 1.12f;

        static Material peopleMat;

        /// <summary>
        /// The vertex-colour material for people: VertexLit as everything else, with its weather surface off (_Weather 0), as
        /// the snow and wet on up-facing surfaces would whiten their heads and shoulders.
        /// </summary>
        static Material PeopleMaterial()
        {
            if (peopleMat != null) return peopleMat;
            peopleMat = MakeVertexMaterial("WareFlow people", 0.3f, 0);
            peopleMat.SetFloat("_Weather", 0);
            return peopleMat;
        }
        static readonly string[] SKIN_TONES = { "#f3d2b3", "#e6b98f", "#c99a73", "#b07d55", "#8a5a3a", "#5e3b26" };
        static readonly string[] HAIR_COLORS = { "#1d1b1a", "#3a2a20", "#5a3d27", "#8a5a2b", "#b98a4a", "#d8c39a", "#7e7e7e", "#2a2f3d" };

        sealed class PersonView
        {
            public Transform root, legL, legR, seated, armL, armR, scanner, tablet, label;
            public string key;
        }

        readonly Dictionary<string, PersonView> personViews = new Dictionary<string, PersonView>();
        static readonly Dictionary<string, Mesh> personMeshes = new Dictionary<string, Mesh>();

        static Mesh Cached(string key, System.Action<GeoBuilder> build)
        {
            if (personMeshes.TryGetValue(key, out var m)) return m;
            var b = new GeoBuilder();
            build(b);
            m = b.Build(key);
            personMeshes[key] = m;
            return m;
        }

        static void Eyes(GeoBuilder b)
        {
            foreach (float z in new[] { -0.045f, 0.045f }) b.Box(0.035f, 0.035f, 0.04f, 0.11f, HIP + 0.79f, z, EYE);
        }

        /// <summary>
        /// Someone's torso and head: vest (or shirt at a desk), hat and hair band (or a full head of hair), face, and on a vest
        /// the reflective tape: two bands round the body and braces up the front, over the shoulders and down the back.
        /// </summary>
        static Mesh Torso(string vest, string skin, string hair, bool desk) => Cached($"torso:{vest}:{skin}:{hair}:{desk}", b =>
        {
            // the vest's shoulders brighter from above, but never past a channel's full (which would shift the role's hue)
            var vc = Palette.Hex(vest).linear;
            float vestTop = Mathf.Min(VEST_TOP, 1 / Mathf.Max(0.01f, Mathf.Max(vc.r, Mathf.Max(vc.g, vc.b))));
            b.RBox(0.3f, 0.6f, 0.47f, 0.07f, 0, HIP + 0.31f, 0, vest, new GeoBuilder.PartOpts { top = desk ? 0 : vestTop });
            b.Box(0.1f, 0.08f, 0.1f, 0, HIP + 0.64f, 0, skin);
            b.Sphere(0.125f, 0, HIP + 0.78f, 0, skin, 10, 8);
            Eyes(b);
            if (desk)
            {
                b.Sphere(0.134f, -0.02f, HIP + 0.815f, 0, hair, 10, 6, new GeoBuilder.PartOpts { top = 1 });
                foreach (float z in new[] { -0.29f, 0.29f })
                {
                    b.Box(0.13f, 0.3f, 0.12f, 0, HIP + 0.42f, z, "#e9edf5");
                    b.Box(0.32f, 0.1f, 0.1f, -0.16f, HIP + 0.24f, z * 0.85f, "#e9edf5");
                    b.Box(0.09f, 0.08f, 0.09f, -0.33f, HIP + 0.24f, z * 0.8f, skin);
                }
                b.Box(0.02f, 0.3f, 0.02f, 0.16f, HIP + 0.4f, 0.04f, "#2554e8");
                b.Box(0.02f, 0.1f, 0.07f, 0.165f, HIP + 0.22f, 0.04f, "#f4f6fa");
                return;
            }
            b.Cyl(0.132f, 0.128f, 0.07f, 12, -0.015f, HIP + 0.775f, 0, hair);
            // the hat: a glossy shell shading down from a bright crown (its fake AO), on a brim a shade darker
            b.Sphere(0.145f, 0, HIP + 0.84f, 0, HAT, 12, 6, new GeoBuilder.PartOpts { ao = 0.8f, gloss = HAT_GLOSS });
            b.Cyl(0.165f, 0.165f, 0.025f, 14, 0, HIP + 0.83f, 0, BRIM);
            b.Box(0.09f, 0.02f, 0.17f, 0.19f, HIP + 0.828f, 0, BRIM);
            var tape = new GeoBuilder.PartOpts { glow = TAPE_GLOW };
            b.Box(0.315f, 0.06f, 0.485f, 0, HIP + 0.17f, 0, TAPE, tape);
            b.Box(0.315f, 0.05f, 0.485f, 0, HIP + 0.4f, 0, TAPE, tape);
            foreach (float z in new[] { -0.13f, 0.13f })
            {
                // the braces: up the vest's flat front and back, and over the flat of each shoulder
                foreach (int s in new[] { -1, 1 }) b.Box(0.008f, 0.34f, 0.05f, s * 0.154f, HIP + 0.37f, z, TAPE, tape);
                b.Box(0.17f, 0.008f, 0.05f, 0, HIP + 0.613f, z, TAPE, tape);
            }
        });

        static Mesh Leg() => Cached("leg", b =>
        {
            b.Box(0.17f, HIP - 0.08f, 0.16f, 0, -(HIP - 0.08f) / 2, 0, TROUSERS);
            b.Box(0.27f, 0.09f, 0.17f, 0.04f, -HIP + 0.045f, 0, BOOT);
        });

        static Mesh SeatedLegs() => Cached("seated legs", b =>
        {
            foreach (float z in new[] { -0.11f, 0.11f })
            {
                b.Box(0.46f, 0.14f, 0.16f, 0.2f, HIP - 0.05f, z, TROUSERS);
                b.Box(0.16f, 0.3f, 0.16f, 0.5f, HIP - 0.27f, z, TROUSERS);
                b.Box(0.27f, 0.08f, 0.17f, 0.55f, HIP - 0.46f, z, BOOT);
            }
        });

        /// <summary>An arm of someone on the floor (desk staff have theirs in the torso): the sleeve and a gloved hand.</summary>
        static Mesh Arm() => Cached("arm", b =>
        {
            b.RBox(0.13f, 0.5f, 0.12f, 0.04f, 0, -0.26f, 0, SHIRT);
            b.Box(0.1f, 0.09f, 0.09f, 0.01f, -0.55f, 0, GLOVE);
        });

        static Mesh Scanner() => Cached("scanner", b =>
        {
            b.Box(0.08f, 0.16f, 0.06f, 0.07f, -0.53f, 0, "#1d222c");
            b.Box(0.05f, 0.05f, 0.02f, 0.07f, -0.47f, 0.035f, "#5fd38d", new GeoBuilder.PartOpts { glow = SCREEN_GLOW });
        });

        /// <summary>A tablet held flat in the left hand, its screen lit, for checking a truck's load off its list.</summary>
        static Mesh Tablet() => Cached("tablet", b =>
        {
            b.Box(0.2f, 0.02f, 0.27f, 0.12f, -0.56f, 0.06f, "#1d222c");
            b.Box(0.17f, 0.004f, 0.23f, 0.12f, -0.548f, 0.06f, "#8fc3e8", new GeoBuilder.PartOpts { glow = SCREEN_GLOW });
        });

        /// <summary>A shipping label held in the left hand, about to go on the pallet.</summary>
        static Mesh LabelSheet() => Cached("label", b => b.Box(0.1f, 0.004f, 0.14f, 0.08f, -0.6f, 0.02f, "#f4f6fa"));

        enum WorkPose { ready, check, scan, label, confirm }

        /// <summary>The arms (right, left; radians forward from hanging) for each kind of work.</summary>
        static readonly Dictionary<WorkPose, (float right, float left)> ARMS = new Dictionary<WorkPose, (float, float)>
        {
            [WorkPose.ready] = (0.18f, 0),
            [WorkPose.check] = (0.32f, 1.0f),
            [WorkPose.scan] = (0.95f, 0.25f),
            [WorkPose.label] = (0.62f, 0.82f),
            [WorkPose.confirm] = (1.18f, 0.1f),
        };

        /// <summary>How far someone at their post turns to face the pallet they scan (radians each way, at most), and the scanning arm's nod.</summary>
        const float TURN_MAX = 1.2f, SCAN_NOD = 0.12f, SCAN_RATE = Mathf.PI * 2;

        /// <summary>
        /// What a checker or sorter at their post is doing (the original's `workPose`), from the game's own state alone, and
        /// where they look while they scan (a point on the plan, or none to keep facing as they stand); null for anyone
        /// else. A dock checker with no truck docked at their door is ready; with one docked, checking the load on the
        /// tablet, and scanning while a forklift on that truck's work is at the door with a pallet on its forks or taking one
        /// (turned to it); at a conveyor door, scanning while the crew lift the load onto the conveyor. A sorter with a
        /// pallet on the bench scans, then labels, then confirms, in step with the sort's own timer.
        /// </summary>
        static (WorkPose pose, Vector2? face)? WorkPoseOf(GameState s, StaffMember m)
        {
            if (m.status != StaffStatus.working) return null;
            if (m.role == StaffRole.checker && m.post is PostDock pd)
            {
                var d = s.docks[pd.id];
                var t = d != null && !string.IsNullOrEmpty(d.truckId) ? s.trucks[d.truckId] : null;
                if (d == null || t == null || !(t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting)) return (WorkPose.ready, null);
                if (d.conveyor == DockConveyor.fitted) return (t.status == TruckStatus.unloading ? WorkPose.scan : WorkPose.check, null);
                foreach (var f in s.forklifts.ValuesInPlace)
                {
                    var k = !string.IsNullOrEmpty(f.taskId) ? s.tasks[f.taskId] : null;
                    if (k == null || k.truckId != t.id || f.z < DOCK_WALL_Z - 3.6 || MathUtil.Hypot(f.x - m.x, f.z - m.z) > 4.6) continue;
                    bool handling = f.status == ForkliftStatus.pickingUp || f.status == ForkliftStatus.droppingOff || !string.IsNullOrEmpty(f.carried);
                    if (handling) return (WorkPose.scan, new Vector2((float)(f.x + System.Math.Cos(f.heading) * Sim.Config.FORKLIFT.reach), (float)(f.z + System.Math.Sin(f.heading) * Sim.Config.FORKLIFT.reach)));
                }
                return (WorkPose.check, null);
            }
            if (m.role == StaffRole.sorter && m.post is PostSort)
            {
                if (string.IsNullOrEmpty(m.sorting) || m.speed > 0.05 || s.pallets[m.sorting] == null) return (WorkPose.ready, null);
                double k = (s.time - m.timer) / (Sim.Config.Staff.STAFF.sortSeconds / Sim.Systems.StaffSystem.SortPace(s, m));
                return (k < 0.35 ? WorkPose.scan : k < 0.8 ? WorkPose.label : WorkPose.confirm, null);
            }
            return null;
        }

        /// <summary>The turn (radians, at most TURN_MAX either way) from heading h at (x, z) towards a point, for someone at their post.</summary>
        static float TurnTowards(float h, float x, float z, Vector2? face)
        {
            if (face == null) return 0;
            float d = Mathf.Atan2(face.Value.y - z, face.Value.x - x) - h;
            while (d > Mathf.PI) d -= Mathf.PI * 2;
            while (d < -Mathf.PI) d += Mathf.PI * 2;
            return Mathf.Clamp(d, -TURN_MAX, TURN_MAX);
        }

        static int NumberOf(string id) => int.TryParse(id.Length > 3 ? id.Substring(3) : "", out var n) ? n : 0;

        /// <summary>A limb's pivot (in the person's model frame, the original's x forward, z across) placed in Unity's frame.</summary>
        static Transform Pivot(Transform parent, string name, float x, float y, float z)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = new Vector3(x, y, -z);
            return t;
        }

        PersonView MakePerson(GameState s, StaffMember m, bool desk, string key)
        {
            int n = NumberOf(m.id);
            string skin = SKIN_TONES[People.PersonHash(s.seed ^ 0x51ed27, n) % (uint)SKIN_TONES.Length];
            string hair = HAIR_COLORS[People.PersonHash(s.seed ^ 0x2c6b1f, n) % (uint)HAIR_COLORS.Length];
            string vest = desk ? Sim.Config.Staff.OFFICE_SHIRT[m.role] : GameSettings.VestColor(m.role);
            var v = new PersonView { key = key };
            v.root = new GameObject(m.id).transform;
            v.root.SetParent(dynamicRoot, false);
            var mat = PeopleMaterial();
            MeshChild(v.root, "torso", Torso(vest, skin, hair, desk), mat);
            v.legL = Pivot(v.root, "leg L", 0, HIP, -0.11f);
            MeshChild(v.legL, "leg", Leg(), mat);
            v.legR = Pivot(v.root, "leg R", 0, HIP, 0.11f);
            MeshChild(v.legR, "leg", Leg(), mat);
            v.seated = MeshChild(v.root, "seated", SeatedLegs(), mat);
            v.armL = Pivot(v.root, "arm L", 0, SHOULDER, -0.29f);
            MeshChild(v.armL, "arm", Arm(), mat);
            v.armR = Pivot(v.root, "arm R", 0, SHOULDER, 0.29f);
            MeshChild(v.armR, "arm", Arm(), mat);
            v.scanner = MeshChild(v.armR, "scanner", Scanner(), mat);
            v.tablet = MeshChild(v.armL, "tablet", Tablet(), mat);
            v.label = MeshChild(v.armL, "label", LabelSheet(), mat);
            return v;
        }

        /// <summary>A limb swung forward by `angle` radians about the axis across the body (the original's +z).</summary>
        static Quaternion Swing(float angle) => Quaternion.Euler(0, 0, angle * Mathf.Rad2Deg);

        void SyncPeopleModels(GameState s, float alpha)
        {
            seen.Clear();
            var L = GetLayout(s);
            float seatDx = (float)Walkways.BreakDx(L);
            bool calm = GameSettings.Calm;
            // the vest's colour is in the model: a change of Vest colours (Settings) makes everyone on the floor again
            GameSettings.SyncVestPalette();
            string floorKey = GameSettings.VestPalette == "distinct" ? "floor:distinct" : "floor";
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.status == StaffStatus.offsite) continue;
                float x, y, z, h;
                bool seated = false, desk = false, bench = false;
                if (m.post is PostOffice && m.status == StaffStatus.working)
                {
                    x = (float)m.x; z = (float)m.z; h = (float)m.heading;
                    y = (float)OfficeDesks.OFFICE_BLOCK.floorY + 0.5f - HIP;
                    seated = desk = true;
                }
                else if (m.post is PostForklift pf && (m.status == StaffStatus.working || m.status == StaffStatus.handover) && s.forklifts[pf.id]?.driverId == m.id)
                {
                    var f = s.forklifts[pf.id];
                    float fx = (float)(f.prevX + (f.x - f.prevX) * alpha), fz = (float)(f.prevZ + (f.z - f.prevZ) * alpha);
                    h = (float)(f.prevHeading + MathUtil.WrapAngle(f.heading - f.prevHeading) * alpha);
                    // the seat is 0.38 m behind the forklift's centre; the hips go on its cushion
                    x = fx - Mathf.Cos(h) * 0.38f; z = fz - Mathf.Sin(h) * 0.38f;
                    y = (float)FLOOR_Y + VehicleModels.FORKLIFT_SEAT_Y - HIP;
                    seated = true;
                }
                else if (m.post is PostBreak pb && m.status == StaffStatus.idle && m.speed <= 0.05 && Walkways.BREAK_SEATS.TryGetValue(pb.slot % Walkways.BREAK_SLOTS.Length, out var seat)
                         && MathUtil.Hypot(m.x - Walkways.BREAK_SLOTS[pb.slot % Walkways.BREAK_SLOTS.Length].x - seatDx, m.z - Walkways.BREAK_SLOTS[pb.slot % Walkways.BREAK_SLOTS.Length].z) <= 0.35)
                {
                    x = (float)m.x; z = (float)m.z; h = (float)seat.heading;
                    y = (float)(FLOOR_Y + seat.y) - HIP;
                    seated = bench = true;
                }
                else
                {
                    x = (float)(m.prevX + (m.x - m.prevX) * alpha);
                    z = (float)(m.prevZ + (m.z - m.prevZ) * alpha);
                    h = (float)(m.prevHeading + MathUtil.WrapAngle(m.heading - m.prevHeading) * alpha);
                    y = m.indoor ? (float)FLOOR_Y : OfficeDesks.InOfficeBlock(new Vec2(m.x, m.z)) ? (float)OfficeDesks.OFFICE_BLOCK.floorY : 0.02f;
                }
                seen.Add(m.id);
                string key = desk ? "desk" : floorKey;
                if (personViews.TryGetValue(m.id, out var v) && v.key != key)
                {
                    Drop(v.root);
                    personViews.Remove(m.id);
                    v = null;
                }
                if (v == null)
                {
                    v = MakePerson(s, m, desk, key);
                    personViews[m.id] = v;
                }
                bool walking = !seated && m.speed > 0.05;
                float phase = Mathf.Sin((float)m.stride * 4.2f);
                float swing = walking ? phase * 0.55f : 0;
                // at their post: posed from their work, turned to face the pallet they scan (never while walking or sitting)
                var work = seated || walking ? null : WorkPoseOf(s, m);
                float turn = work != null ? TurnTowards(h, x, z, work.Value.face) : 0;
                v.root.localPosition = new Vector3(x, y + (walking ? Mathf.Abs(phase) * 0.02f : 0), -z);
                v.root.localRotation = Quaternion.Euler(0, (h + turn) * Mathf.Rad2Deg, 0);
                v.seated.gameObject.SetActive(seated && !desk);
                v.legL.gameObject.SetActive(!seated);
                v.legR.gameObject.SetActive(!seated);
                v.legL.localRotation = Swing(swing);
                v.legR.localRotation = Swing(-swing);
                v.armL.gameObject.SetActive(!desk);
                v.armR.gameObject.SetActive(!desk);
                // the right arm lifts the scanner (with a small nod while scanning, from the sim clock, so it holds when the
                // game is paused, and none with reduced motion); a tablet in the other hand while checking a load, a label while labelling
                var pose = work?.pose;
                float nod = pose == WorkPose.scan && !calm ? Mathf.Sin((float)(s.time * SCAN_RATE) + NumberOf(m.id)) * SCAN_NOD : 0;
                float armL = seated ? (bench ? 0.8f : 1.05f) : pose != null ? ARMS[pose.Value].left : -swing * 0.6f;
                float armR = seated ? (bench ? 0.8f : 1.05f) : pose != null ? ARMS[pose.Value].right + nod : swing * 0.6f;
                v.armL.localRotation = Swing(armL);
                v.armR.localRotation = Swing(armR);
                if (v.scanner.gameObject.activeSelf != (pose != null)) v.scanner.gameObject.SetActive(pose != null);
                if (v.tablet.gameObject.activeSelf != (pose == WorkPose.check)) v.tablet.gameObject.SetActive(pose == WorkPose.check);
                if (v.label.gameObject.activeSelf != (pose == WorkPose.label)) v.label.gameObject.SetActive(pose == WorkPose.label);
            }
            List<string> gone = null;
            foreach (var kv in personViews) if (!seen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    Drop(personViews[id].root);
                    personViews.Remove(id);
                }
        }
    }
}
