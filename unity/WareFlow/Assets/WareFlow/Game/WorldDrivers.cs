using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Truck drivers on foot at the doors (realism pass, November 2026; drawn only, the simulation is untouched). As a
    /// loading bay works, the driver does not sit in the cab: once the truck is on the door they climb down from the cab
    /// door on the driver's side, walk back along the trailer, take the wheel chock off its stand by the door, chock the
    /// trailer's leading rear wheel, and wait in the painted drivers' zone between the doors, clear of the vehicle, as UK
    /// sites ask of drivers (HSE: a safe place to wait, not in the cab). When the last pallet is on its way, they walk
    /// back, take the chock out, hang it on its stand and climb in. A truck that leaves sooner takes its driver with it.
    ///
    /// Everything follows from the truck's own state (when it docked, how many pallets are left), so a loaded game shows
    /// the same scene; the moment a driver set off back is the only thing the view remembers. Each driver is one person
    /// (WorldPeople's rig, a hi-vis vest and no hard hat) and one chock; the zones' paint and the chock stands are drawn
    /// with the apron (WorldOffice.BuildApron calls DriverZones).
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>A driver's walking pace (m per sim second): unhurried, a little under staff's.</summary>
        const float DRIVER_WALK = 1.3f;
        /// <summary>The drivers' zone: its centre from the door's axis and out from the wall, and its size.</summary>
        const float ZONE_DX = 4f, ZONE_DZ = 1.15f, ZONE_W = 1.4f, ZONE_D = 1.5f;
        /// <summary>The chock stand: from the door's axis and out from the wall.</summary>
        const float STAND_DX = 3.35f, STAND_DZ = 0.42f;
        /// <summary>The height of a chock hung on its stand.</summary>
        const float CHOCK_HUNG = 0.55f;
        const string DRIVER_VEST = "#e7ec3f";

        static Mesh chockMesh, standMesh;

        enum DriverAct { walk, stand, crouch, reach, wait }

        /// <summary>One step of a driver's routine: a walk along points, or an action held for a time.</summary>
        sealed class DriverStep
        {
            public DriverAct act;
            public List<Vector2> pts;
            public float len, dur;
            /// <summary>Where they stand and face during an action (plan, radians).</summary>
            public Vector2 at;
            public float face;
            /// <summary>What the chock does at this step's middle (an action) or end: "take" into the hand, "set" at the wheel, "lift" back into the hand, "hang" on the stand.</summary>
            public string chock;
            /// <summary>The cab door's sound at its start.</summary>
            public bool door;
        }

        sealed class DriverView
        {
            public PersonView person;
            public Transform chock;
            public string truckId;
            /// <summary>The truck's docking this visit is for (a new docking starts a new visit).</summary>
            public double dockedAt;
            /// <summary>Sim time the driver set off back to the cab (NaN until then).</summary>
            public double backAt = double.NaN;
            /// <summary>The routine's step reached last frame (out, then back), for the sounds at its steps.</summary>
            public int outStep = -1, backStep = -1;
            /// <summary>The stand of the door's chock (StandKey), shown empty while the driver has it.</summary>
            public string standKey;
            /// <summary>This visit's routine (Routine), worked out once.</summary>
            public (List<DriverStep> outward, List<DriverStep> back, Vector2 chockAt, float chockH, Vector2 stand, Vector2 zone)? routine;
        }

        readonly Dictionary<string, DriverView> drivers = new Dictionary<string, DriverView>();

        /// <summary>A wheel chock: a yellow rubber wedge, its curved face to the tyre, a black handle (built along +x, the face at -x).</summary>
        static Mesh ChockMesh()
        {
            if (chockMesh != null) return chockMesh;
            var b = new GeoBuilder { surface = Surface.Rubber };
            const string y = "#f0bd2a", dark = "#22262d";
            b.Block(0.34f, 0.04f, 0.22f, 0.02f, 0, 0, y);
            // the ramp up to the tyre and the face against it, stepped to round it
            b.Box(0.3f, 0.05f, 0.22f, 0.06f, 0.1f, 0, y, new GeoBuilder.PartOpts { rz = 0.52f });
            b.Box(0.05f, 0.2f, 0.22f, -0.12f, 0.1f, 0, y, new GeoBuilder.PartOpts { rz = 0.12f });
            b.Box(0.05f, 0.12f, 0.22f, -0.075f, 0.17f, 0, y, new GeoBuilder.PartOpts { rz = 0.5f });
            b.Box(0.12f, 0.02f, 0.03f, 0.08f, 0.2f, 0, dark);
            return chockMesh = b.Build("Wheel chock");
        }

        /// <summary>A chock stand: a short galvanised post on a base plate with a hook at its top (built at its foot).</summary>
        static Mesh StandMesh()
        {
            if (standMesh != null) return standMesh;
            var b = new GeoBuilder { surface = Surface.Metal };
            b.Block(0.22f, 0.02f, 0.22f, 0, 0, 0, "#8c939e");
            b.Block(0.06f, 0.92f, 0.06f, 0, 0.02f, 0, "#b6bcc4");
            b.Box(0.16f, 0.04f, 0.04f, 0.08f, 0.82f, 0, "#f2c230");
            b.Box(0.04f, 0.08f, 0.04f, 0.15f, 0.78f, 0, "#22262d");
            return standMesh = b.Build("Chock stand");
        }

        /// <summary>
        /// The drivers' zones and chock stands on the aprons (WorldOffice.BuildApron): a green box with a white border and
        /// DRIVERS on it between each door and the next on its driver's side, and the stand for that door's chock at its
        /// corner by the wall. `bays` are the doors' (x, wall z, direction of the yard from the wall).
        /// </summary>
        void DriverZones(GeoBuilder paint, List<(string label, float x, float z0, float z1, int dir)> bays)
        {
            standChocks.Clear();
            foreach (var b in bays)
            {
                // a truck backed onto a south door faces south, its driver's door (left-hand drive) on the east; north, west
                float side = b.dir > 0 ? 1 : -1;
                float cx = b.x + side * ZONE_DX, cz = b.z0 + b.dir * ZONE_DZ;
                paint.Outline(cx - ZONE_W / 2, Mathf.Min(cz - ZONE_D / 2, cz + ZONE_D / 2), cx + ZONE_W / 2, Mathf.Max(cz - ZONE_D / 2, cz + ZONE_D / 2), 0.08f, 0.037f, "#ffffff");
                paint.Flat(ZONE_W - 0.1f, ZONE_D - 0.1f, cx, 0.0355f, cz, "#2e9a5c");
                WorldText(siteRoot, "DRIVERS", 0.24f, "#ffffff", W(cx, 0.045, cz + b.dir * 0.3f), Quaternion.Euler(90, b.dir > 0 ? 0 : 180, 0), 0.95f);
                var stand = new GameObject($"Chock stand {b.label}").transform;
                stand.SetParent(siteRoot, false);
                stand.localPosition = W(b.x + side * STAND_DX, 0, b.z0 + b.dir * STAND_DZ);
                // the hook points along the wall, away from the door
                stand.localRotation = Quaternion.Euler(0, side > 0 ? 0 : 180, 0);
                MeshChild(stand, "stand", StandMesh(), VertexMaterial());
                // the door's chock hung on the hook by its handle while no driver has it
                var hung = MeshChild(stand, "chock", ChockMesh(), VertexMaterial());
                hung.localPosition = new Vector3(0.13f, CHOCK_HUNG + 0.05f, 0);
                hung.localRotation = Quaternion.Euler(0, 90, 90);
                standChocks[StandKey(b.dir, b.x)] = hung.gameObject;
            }
        }

        /// <summary>Each door's chock on its stand (by StandKey), hidden while a driver has it.</summary>
        readonly Dictionary<string, GameObject> standChocks = new Dictionary<string, GameObject>();

        static string StandKey(int dir, float x) => $"{dir}:{Mathf.RoundToInt(x * 10)}";

        /// <summary>Where a door's chock stand's hook holds a chock (plan x, z), for the dock a truck is on.</summary>
        static Vector2 StandAt(DockDef d, float side, int dir) => new Vector2((float)d.x + side * (STAND_DX + 0.12f), (float)d.wallZ + dir * STAND_DZ);

        /// <summary>The length of a polyline.</summary>
        static float Length(List<Vector2> pts)
        {
            float l = 0;
            for (int i = 1; i < pts.Count; i++) l += (pts[i] - pts[i - 1]).magnitude;
            return l;
        }

        /// <summary>The point and heading `d` along a polyline.</summary>
        static (Vector2 p, float h) Along(List<Vector2> pts, float d)
        {
            for (int i = 1; i < pts.Count; i++)
            {
                var seg = pts[i] - pts[i - 1];
                float l = seg.magnitude;
                if (d <= l || i == pts.Count - 1)
                {
                    float k = l > 1e-4f ? Mathf.Clamp01(d / l) : 1;
                    return (pts[i - 1] + seg * k, Mathf.Atan2(seg.y, seg.x));
                }
                d -= l;
            }
            return (pts[0], 0);
        }

        static DriverStep Walk(params Vector2[] pts)
        {
            var l = new List<Vector2>(pts);
            float len = Length(l);
            return new DriverStep { act = DriverAct.walk, pts = l, len = len, dur = len / DRIVER_WALK };
        }

        static DriverStep Act(DriverAct act, float dur, Vector2 at, Vector2 toward, string chock = null) =>
            new DriverStep { act = act, dur = dur, at = at, face = Mathf.Atan2(toward.y - at.y, toward.x - at.x), chock = chock };

        /// <summary>
        /// A docked truck's driver's routine, out (to the zone) and back (to the cab), from where its cab door, trailer wheel
        /// and door are; null when the truck is not on a door this view knows.
        /// </summary>
        (List<DriverStep> outward, List<DriverStep> back, Vector2 chockAt, float chockH, Vector2 stand, Vector2 zone)? Routine(GameState s, SiteLayout L, Truck t, TruckView v)
        {
            if (t.assignedDock == null || t.pts.Count < 2) return null;
            var d = L.docks.FindFirst(k => k.id == t.assignedDock);
            if (d == null) return null;
            var spec = Sim.Config.Vehicles.TRUCK_SPECS[t.kind];
            float hw = (float)spec.width / 2;
            var p0 = new Vector2((float)t.pts[0].x, (float)t.pts[0].z);
            var p1 = new Vector2((float)t.pts[1].x, (float)t.pts[1].z);
            float h = Mathf.Atan2(p0.y - p1.y, p0.x - p1.x);
            var fwd = new Vector2(Mathf.Cos(h), Mathf.Sin(h));
            // the driver's side: left of the way the cab faces (left-hand drive, right-hand traffic)
            var left = new Vector2(Mathf.Sin(h), -Mathf.Cos(h));
            int dir = d.side == DockSide.north ? -1 : 1;
            float side = Mathf.Sign(left.x) == 0 ? 1 : Mathf.Sign(left.x);
            float wall = (float)d.wallZ;
            // the cab door, at the back of the cab, and the step out beside it
            float cabBack = t.kind == TruckKind.van ? -0.95f + 0.7f : t.kind == TruckKind.box ? -1.25f + 0.6f : -1.75f + 0.8f;
            var door = p0 + fwd * cabBack + left * (hw + 0.35f);
            var outside = door + left * 0.35f;
            // the leading wheel of the rear axles (a semi's trailer's first axle), and the chock just ahead of it
            Vector2 axle, along;
            if (t.kind == TruckKind.semi && t.pts.Count >= 3)
            {
                var p2 = new Vector2((float)t.pts[2].x, (float)t.pts[2].z);
                var tf = (p1 - p2).normalized;
                if (tf.sqrMagnitude < 0.5f) tf = fwd;
                axle = p1 - tf * ((float)spec.links[1] - 0.55f);
                along = tf;
            }
            else
            {
                axle = p0 - fwd * (float)spec.links[0];
                along = fwd;
            }
            var tleft = new Vector2(along.y, -along.x);
            float track = hw - 0.22f;
            var chockAt = axle + along * (0.5f + 0.2f) + tleft * track;
            float chockH = Mathf.Atan2(along.y, along.x);
            var crouchAt = axle + along * (0.5f + 0.25f) + tleft * (hw + 0.42f);
            // the side of the truck the driver walks down, a little further out, and where it meets the door's apron
            var sideLine = tleft * (hw + 0.6f);
            var nearWall = new Vector2((float)d.x, wall + dir * 2.2f) + new Vector2(side * (hw + 0.6f), 0);
            var stand = StandAt(d, side, dir);
            var standFront = new Vector2(stand.x, wall + dir * (STAND_DZ + 0.6f));
            var zone = new Vector2((float)d.x + side * ZONE_DX, wall + dir * ZONE_DZ);
            var byWheel = crouchAt + sideLine * 0.1f;
            var outward = new List<DriverStep>
            {
                // the engine off and the cab door open: a moment in the cab, then down the steps
                new DriverStep { act = DriverAct.wait, dur = 4, at = door, face = h, door = true },
                Walk(door, outside, byWheel, nearWall, standFront),
                Act(DriverAct.reach, 1.4f, standFront, stand, "take"),
                Walk(standFront, nearWall, byWheel, crouchAt),
                Act(DriverAct.crouch, 2.6f, crouchAt, chockAt, "set"),
                Walk(crouchAt, byWheel, nearWall, zone),
            };
            var back = new List<DriverStep>
            {
                Walk(zone, nearWall, byWheel, crouchAt),
                Act(DriverAct.crouch, 2.2f, crouchAt, chockAt, "lift"),
                Walk(crouchAt, byWheel, nearWall, standFront),
                Act(DriverAct.reach, 1.2f, standFront, stand, "hang"),
                Walk(standFront, nearWall, byWheel, outside, door),
                new DriverStep { act = DriverAct.wait, dur = 0.8f, at = door, face = h + Mathf.PI, door = true },
            };
            return (outward, back, chockAt, chockH, stand, zone);
        }

        static float Duration(List<DriverStep> steps)
        {
            float t = 0;
            foreach (var s in steps) t += s.dur;
            return t;
        }

        /// <summary>Where the routine has a driver `tau` sim seconds in: the step, its point, heading and the distance walked in it.</summary>
        static (int step, Vector2 p, float h, float walked, float k) At(List<DriverStep> steps, float tau)
        {
            for (int i = 0; i < steps.Count; i++)
            {
                var s = steps[i];
                if (tau <= s.dur || i == steps.Count - 1)
                {
                    float k = s.dur > 0 ? Mathf.Clamp01(tau / s.dur) : 1;
                    if (s.act == DriverAct.walk)
                    {
                        var (p, h) = Along(s.pts, s.len * k);
                        return (i, p, h, s.len * k, k);
                    }
                    return (i, s.at, s.face, 0, k);
                }
                tau -= s.dur;
            }
            return (steps.Count - 1, Vector2.zero, 0, 0, 1);
        }

        /// <summary>Whether the chock is in the hand, at the wheel or on its stand after `step` at `k` of the way through it (out or back).</summary>
        static string ChockState(List<DriverStep> steps, int step, float k, bool back)
        {
            string state = back ? "wheel" : "stand";
            for (int i = 0; i <= step && i < steps.Count; i++)
            {
                var c = steps[i].chock;
                if (c == null) continue;
                // the action's middle is when it changes hands
                if (i == step && k < 0.5f) break;
                state = c == "take" || c == "lift" ? "hand" : c == "set" ? "wheel" : "stand";
            }
            return state;
        }

        /// <summary>The drivers of the trucks on their doors, this frame.</summary>
        readonly HashSet<string> standsInUse = new HashSet<string>();

        void SyncDrivers(GameState s, SiteLayout L)
        {
            seen.Clear();
            standsInUse.Clear();
            bool calm = GameSettings.Calm;
            foreach (var t in s.trucks.ValuesInPlace)
            {
                if (!Helpers.IsDockedStatus(t) || !truckViews.TryGetValue(t.id, out var tv)) continue;
                drivers.TryGetValue(t.id, out var dv);
                // the routine is worked out once a visit (the truck stands still on its door)
                var r = dv != null && dv.dockedAt == t.dockedAt && dv.routine != null ? dv.routine : Routine(s, L, t, tv);
                if (r == null) continue;
                var (outward, back, chockAt, chockH, _, zone) = r.Value;
                seen.Add(t.id);
                if (dv == null || dv.dockedAt != t.dockedAt)
                {
                    if (dv != null) DropDriver(dv);
                    dv = MakeDriver(s, t);
                    drivers[t.id] = dv;
                    var dd = L.docks.FindFirst(q => q.id == t.assignedDock);
                    if (dd != null) dv.standKey = StandKey(dd.side == DockSide.north ? -1 : 1, (float)dd.x);
                }
                dv.routine = r;
                double now = s.time;
                float outDur = Duration(outward);
                float tau = (float)(now - t.dockedAt);
                // back to the cab once the last pallet is on its way (never before they reached the zone)
                if (double.IsNaN(dv.backAt) && Sim.Systems.Appointments.PalletsLeft(s, t) <= 1 && t.status != TruckStatus.waiting)
                    dv.backAt = Math.Max(now, t.dockedAt + outDur);
                List<DriverStep> steps;
                float at;
                bool returning = !double.IsNaN(dv.backAt) && now >= dv.backAt;
                if (returning)
                {
                    steps = back;
                    at = (float)(now - dv.backAt);
                }
                else
                {
                    steps = outward;
                    at = Mathf.Min(tau, outDur + 1e4f);
                }
                var (step, p, h, walked, k) = At(steps, at);
                bool past = returning && at >= Duration(back);
                // sounds at the steps: the cab door as they climb down and back in, the chock at the wheel
                ref int last = ref returning ? ref dv.backStep : ref dv.outStep;
                if (step != last)
                {
                    if (last >= 0 || at < 1.5f)
                        for (int i = Math.Max(0, last + 1); i <= step; i++)
                        {
                            if (steps[i].door) LifeEvent(LifeSound.cabDoor, steps[i].at.x, steps[i].at.y);
                            if (steps[i].chock == "set" || steps[i].chock == "lift") LifeEvent(LifeSound.chock, chockAt.x, chockAt.y);
                        }
                    last = step;
                }
                var sp = steps[step];
                // in the cab (the first moment out, the last back) the driver is not on the apron
                bool inCab = sp.act == DriverAct.wait && sp.door && (returning ? k > 0.3f : k < 0.75f);
                var pv = dv.person;
                pv.root.gameObject.SetActive(!inCab && !past);
                if (!inCab && !past)
                {
                    // (at the end of the walk to the zone they stand there)
                    bool walking = sp.act == DriverAct.walk && k < 1;
                    float phase = walked * 4.2f;
                    float y = 0.02f;
                    // standing in the zone they look about, and now and then at the delivery note in their hand
                    float idle = 0;
                    if (sp.act == DriverAct.wait || (!returning && step == outward.Count - 1 && k >= 1))
                    {
                        idle = calm ? 0 : Mathf.Sin((float)now * 0.21f + NumberOf(t.id)) * 0.6f;
                    }
                    pv.root.localPosition = W(p.x, y, p.y);
                    if (sp.act == DriverAct.crouch) pv.root.localPosition += new Vector3(0, -0.41f * pv.scale, 0);
                    // at the end of the walk to the zone they turn to face the door they wait for
                    float face = h;
                    if (!returning && step == outward.Count - 1 && k >= 1) face = Mathf.Atan2(chockAt.y - zone.y, chockAt.x - zone.x) + idle;
                    pv.root.localRotation = Quaternion.Euler(0, face * Mathf.Rad2Deg, 0);
                    bool reading = !walking && sp.act != DriverAct.crouch && sp.act != DriverAct.reach && Mathf.Sin((float)now * 0.07f + NumberOf(t.id) * 1.7f) > 0.35f;
                    DriverPose(pv, sp.act, walking, phase, reading, calm ? 0 : Mathf.Sin((float)now * 1.3f));
                    // waiting in the zone: breathing, the weight from leg to leg, arms folded, the phone (WorldPeopleLife)
                    if (!calm && !walking && sp.act != DriverAct.crouch && sp.act != DriverAct.reach)
                    {
                        if (pv.seed == 0) pv.seed = LifeSeed(s.seed, t.id);
                        StandLife(pv, now, reading ? LifeMode.post : LifeMode.zone);
                    }
                }
                // the chock: on its stand (the stand shows it), in the hand, or at the wheel
                string cs = ChockState(steps, step, k, returning);
                if (past) cs = "stand";
                var ck = dv.chock;
                bool held = cs == "hand" && !inCab;
                if (ck.gameObject.activeSelf != (held || cs == "wheel")) ck.gameObject.SetActive(held || cs == "wheel");
                if (cs != "stand" && dv.standKey != null) standsInUse.Add(dv.standKey);
                if (held)
                {
                    var hand = pv.bones[(int)B.handR];
                    ck.position = hand.position + Vector3.down * 0.12f;
                    ck.rotation = Quaternion.Euler(0, pv.root.eulerAngles.y, 0);
                }
                else if (cs == "wheel")
                {
                    ck.localPosition = W(chockAt.x, 0.01, chockAt.y);
                    // the curved face to the tyre behind it
                    ck.localRotation = Quaternion.Euler(0, (chockH + Mathf.PI) * Mathf.Rad2Deg, 0);
                }
            }
            foreach (var kv in standChocks)
                if (kv.Value != null && kv.Value.activeSelf == standsInUse.Contains(kv.Key)) kv.Value.SetActive(!standsInUse.Contains(kv.Key));
            List<string> gone = null;
            foreach (var kv in drivers) if (!seen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    DropDriver(drivers[id]);
                    drivers.Remove(id);
                }
        }

        DriverView MakeDriver(GameState s, Truck t)
        {
            int n = NumberOf(t.id) + 7919;
            string skin = SKIN_TONES[People.PersonHash(s.seed ^ 0x51ed27, n) % (uint)SKIN_TONES.Length];
            string hair = HAIR_COLORS[People.PersonHash(s.seed ^ 0x2c6b1f, n) % (uint)HAIR_COLORS.Length];
            int style = (int)(People.PersonHash(s.seed ^ 0x6a09e6, n) % 4u);
            float scale = 0.95f + 0.1f * (People.PersonHash(s.seed ^ 0x3c6ef3, n) % 1000u) / 1000f;
            var pv = BuildPerson(dynamicRoot, $"Driver {t.id}", "driver", DRIVER_VEST, skin, hair, false, style, scale, false);
            var chock = MeshChild(dynamicRoot, $"Chock {t.id}", ChockMesh(), VertexMaterial());
            return new DriverView { person = pv, chock = chock, truckId = t.id, dockedAt = t.dockedAt };
        }

        void DropDriver(DriverView dv)
        {
            if (dv == null) return;
            if (dv.person != null) Drop(dv.person.root);
            Drop(dv.chock);
        }

        /// <summary>A driver's bones: walking, crouched at the wheel, reaching for the stand, or standing (reading the note in their hand).</summary>
        static void DriverPose(PersonView v, DriverAct act, bool walking, float phase, bool reading, float sway)
        {
            if (act == DriverAct.crouch)
            {
                var bn = v.bones;
                // down on their heels: thighs forward, shins folded back, feet flat; leaning in, hands to the wheel
                bn[(int)B.thighL].localRotation = Swing(1.45f);
                bn[(int)B.thighR].localRotation = Swing(1.3f);
                bn[(int)B.shinL].localRotation = Swing(-2.15f);
                bn[(int)B.shinR].localRotation = Swing(-2.0f);
                bn[(int)B.footL].localRotation = Swing(0.7f);
                bn[(int)B.footR].localRotation = Swing(0.7f);
                bn[(int)B.pelvis].localRotation = Quaternion.identity;
                bn[(int)B.chest].localRotation = Swing(0.5f);
                bn[(int)B.head].localRotation = Swing(0.25f);
                bn[(int)B.upperArmL].localRotation = Swing(0.55f);
                bn[(int)B.upperArmR].localRotation = Swing(0.95f);
                bn[(int)B.forearmL].localRotation = Swing(0.9f);
                bn[(int)B.forearmR].localRotation = Swing(0.35f);
                Hold(bn[(int)B.scanner], ref v.scanner, false);
                Hold(bn[(int)B.tablet], ref v.tablet, false);
                Hold(bn[(int)B.label], ref v.label, false);
                return;
            }
            if (act == DriverAct.reach)
            {
                Pose(v, false, false, false, false, false, null, 0, 0);
                v.bones[(int)B.upperArmR].localRotation = Swing(1.15f);
                v.bones[(int)B.forearmR].localRotation = Swing(0.25f);
                v.bones[(int)B.chest].localRotation = Swing(0.12f);
                return;
            }
            // walking or standing; standing they shift their weight now and then, and read the delivery note
            Pose(v, walking, false, false, false, false, reading && !walking ? WorkPose.check : (WorkPose?)null, phase, 0);
            if (!walking)
            {
                v.bones[(int)B.pelvis].localRotation = Quaternion.Euler(sway * 2.5f, 0, 0);
                v.bones[(int)B.head].localRotation = Quaternion.Euler(0, sway * 14f, 0) * Swing(reading ? 0.35f : 0);
            }
            // a driver carries no scanner
            Hold(v.bones[(int)B.scanner], ref v.scanner, false);
        }
    }
}
