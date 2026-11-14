using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>
    /// Staff on foot and forklift drivers (the original `render/layers/people.ts`, rebuilt): each person is one skinned
    /// mesh on a small rig of eighteen bones (pelvis, chest, head, upper arms, forearms, hands, thighs, shins, feet, and a
    /// bone each for the scanner, the tablet and the label they may hold), so they draw in one call and bend at the hips,
    /// knees, ankles, shoulders and elbows. The body is built to an adult's proportions (about 1.76 m, hips at 0.86 m,
    /// shoulders 0.38 m apart): boots with soles, trousers over shaped thighs and shins, a tapered torso, a neck, an oval
    /// head with a nose, ears, eyes and brows, hair in one of four styles, and on the floor a hi-vis vest in their role's
    /// colour with reflective bands and braces, gloves and a glossy hard hat with its peak and crown ridge; desk staff wear
    /// a shirt in their role's colour with a lanyard and no hat. Heights vary a little from person to person.
    ///
    /// Walkers walk heel to toe: hips swing, the knee folds through the swing and straightens for the heel strike, the foot
    /// stays near level, the arms swing against the legs with a soft elbow, the pelvis dips at each double support and the
    /// chest turns against the hips. Drivers sit with their hands on the wheel; someone on a break sits on a bench with
    /// their hands on their knees; desk staff sit with their forearms on the desk. At their posts they are posed from their
    /// work (WorkPoseOf): a checker with a docked truck at the door holds a tablet, and turns to scan each pallet a forklift
    /// brings out of or into the trailer; a sorter scans, labels and confirms the pallet on the bench, in step with the sort
    /// itself; with nothing to check they hold the scanner low at their side. The vests take the Vest colours setting
    /// (standard, or the colour-blind palette), and with reduced motion the scanning arm holds still.
    ///
    /// A person far enough out to be a few dozen pixels tall draws a lighter mesh on the same bones (LODGroup).
    /// Their material ignores the weather's wet and snow (so a hard hat never turns to a snowball).
    /// </summary>
    public sealed partial class WorldView
    {
        const float HIP = 0.86f;
        const float SHOULDER = HIP + 0.56f;
        const string SHIRT = "#2b3550", TROUSERS = "#30384a", BOOT = "#1d222c", SOLE = "#121419", EYE = "#1d222c", BELT = "#1a1d24";
        /// <summary>Work gloves (floor staff), the hard hat's shell and brim, the reflective tape, a desk shirt's sleeves.</summary>
        const string GLOVE = "#4a5262", HAT = "#fbfcfe", BRIM = "#dfe4ec", TAPE = "#e6edf7", DESK_SLEEVE = "#e9edf5";
        /// <summary>The reflective tape's glow after dark (low: it gives back the site's lamps, it is no lamp), the screens', the hat's gloss and the vest's top faces.</summary>
        const float TAPE_GLOW = 0.25f, SCREEN_GLOW = 0.5f, HAT_GLOSS = 0.55f, VEST_TOP = 1.12f;
        /// <summary>The screen height (a share of the screen) below which a person draws its lighter mesh.</summary>
        const float PERSON_LOD = 0.07f;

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

        // -------------------------------------------------------------------------------------------------------------
        // The rig

        enum B { pelvis, chest, head, upperArmL, forearmL, handL, upperArmR, forearmR, handR, thighL, shinL, footL, thighR, shinR, footR, scanner, tablet, label, phone, cup }

        const int BONES = 20;
        static readonly int[] BONE_PARENT = { -1, 0, 1, 1, 3, 4, 1, 6, 7, 0, 9, 10, 0, 12, 13, 8, 5, 5, 8, 8 };
        static readonly string[] BONE_NAME = { "pelvis", "chest", "head", "upper arm L", "forearm L", "hand L", "upper arm R", "forearm R", "hand R", "thigh L", "shin L", "foot L", "thigh R", "shin R", "foot R", "scanner", "tablet", "label", "phone", "cup" };
        const float SHOULDER_Z = 0.19f, ELBOW_Y = 1.105f, WRIST_Y = 0.855f, HIP_Z = 0.095f, KNEE_Y = 0.465f, ANKLE_Y = 0.085f;

        /// <summary>Each bone's joint at rest (standing, arms hanging), in the original's frame: x forward, y up, z to the right.</summary>
        static readonly Vector3[] BONE_AT =
        {
            new Vector3(0, HIP, 0), new Vector3(0, 1.08f, 0), new Vector3(0, 1.485f, 0),
            new Vector3(0, SHOULDER, -SHOULDER_Z), new Vector3(0, ELBOW_Y, -SHOULDER_Z - 0.01f), new Vector3(0, WRIST_Y, -SHOULDER_Z - 0.01f),
            new Vector3(0, SHOULDER, SHOULDER_Z), new Vector3(0, ELBOW_Y, SHOULDER_Z + 0.01f), new Vector3(0, WRIST_Y, SHOULDER_Z + 0.01f),
            new Vector3(0, HIP, -HIP_Z), new Vector3(0, KNEE_Y, -HIP_Z), new Vector3(0, ANKLE_Y, -HIP_Z),
            new Vector3(0, HIP, HIP_Z), new Vector3(0, KNEE_Y, HIP_Z), new Vector3(0, ANKLE_Y, HIP_Z),
            new Vector3(0, WRIST_Y, SHOULDER_Z + 0.01f), new Vector3(0, WRIST_Y, -SHOULDER_Z - 0.01f), new Vector3(0, WRIST_Y, -SHOULDER_Z - 0.01f),
            new Vector3(0, WRIST_Y, SHOULDER_Z + 0.01f), new Vector3(0, WRIST_Y, SHOULDER_Z + 0.01f),
        };

        /// <summary>A point of the original's frame in Unity's (z mirrored, as GeoBuilder.Build does it).</summary>
        static Vector3 U(Vector3 p) => new Vector3(p.x, p.y, -p.z);

        static Matrix4x4[] bindPoses;

        /// <summary>The bind poses: each bone at rest is a plain move from the model's origin (no turn), so its inverse is the move back.</summary>
        static Matrix4x4[] BindPoses()
        {
            if (bindPoses != null) return bindPoses;
            bindPoses = new Matrix4x4[BONES];
            for (int i = 0; i < BONES; i++) bindPoses[i] = Matrix4x4.Translate(-U(BONE_AT[i]));
            return bindPoses;
        }

        sealed class PersonView
        {
            public Transform root;
            public readonly Transform[] bones = new Transform[BONES];
            public string key;
            /// <summary>This person's height against the model's (0.94 to 1.06).</summary>
            public float scale = 1;
            /// <summary>Which accessories show: scanner, tablet, label, phone, cup (only a change touches their bones).</summary>
            public bool scanner = true, tablet = true, label = true, phone = true, cup = true;
            /// <summary>How far into their stride they are (0 standing, 1 walking), eased so they never snap in or out of a step (WorldPeopleLife).</summary>
            public float walkW;
            /// <summary>Who they are to the life layer (WorldPeopleLife): seeds their breathing, weight shifts and habits.</summary>
            public int seed;
            /// <summary>A forklift driver's eased look (WorldPeopleLife.DriverLook): head and chest yaw, head pitch, lean (degrees).</summary>
            public float lookYaw, lookPitch, chestYaw, lean;
            /// <summary>A checker scanning a pallet at the door (their scanner beeps as each scan starts: GameAudioWorld5).</summary>
            public bool scanning;
        }

        readonly Dictionary<string, PersonView> personViews = new Dictionary<string, PersonView>();
        static readonly Dictionary<string, Mesh> personMeshes = new Dictionary<string, Mesh>();

        static GeoBuilder.PartOpts PO(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0, float gloss = 0, float glow = 0, float sx = 0, float sy = 0, float sz = 0) =>
            new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top, gloss = gloss, glow = glow, sx = sx, sy = sy, sz = sz };

        /// <summary>A horizontal slice of a torso or a pair of trousers (GeoBuilder.Loft): `w` front to back, `d` across.</summary>
        static GeoBuilder.LoftSection S(float y, float w, float d, float r, float cx = 0) => new GeoBuilder.LoftSection(y, cx, w, d, r);

        /// <summary>
        /// A person's mesh in their clothes, skin and hair (cached by all of them): at rest, every part on its bone. `lod` 1
        /// is the lighter one, with fewer facets and without the face's small parts.
        /// </summary>
        static Mesh PersonMesh(string vest, string skin, string hair, bool desk, int style, int lod, bool hat = true, string trousers = null, string hatColour = null)
        {
            string key = $"person:{vest}:{skin}:{hair}:{desk}:{style}:{lod}{(hat ? "" : ":bare")}{(trousers == null ? "" : ":civ" + trousers)}{(hatColour == null ? "" : ":hat" + hatColour)}";
            // someone off the site (WorldTownsfolk): a jacket in `vest`, trousers of their own, bare hands, no badge or tape
            bool civ = trousers != null;
            string legs = civ ? trousers : TROUSERS;
            if (personMeshes.TryGetValue(key, out var hit) && hit != null) return hit;
            bool fine = lod == 0;
            int seg = fine ? 8 : 5;
            // cloth, rubber soles, a plastic hat and scanner; skin and hair stay as they are
            var b = new GeoBuilder { surface = Surface.Fabric };
            string sleeve = civ ? vest : desk ? DESK_SLEEVE : SHIRT;
            string hand = desk || civ ? skin : GLOVE;
            foreach (int side in new[] { -1, 1 })
            {
                float z = side * HIP_Z;
                bool left = side < 0;
                // the boot: a toe-capped shoe from heel to toe on a darker sole
                b.bone = (int)(left ? B.footL : B.footR);
                if (fine) b.CBox(0.26f, 0.085f, 0.1f, 0.03f, 0.05f, 0.056f, z, BOOT);
                else b.Box(0.26f, 0.085f, 0.1f, 0.05f, 0.056f, z, BOOT);
                if (fine) b.Sphere(1, 0.155f, 0.045f, z, BOOT, 6, 4, PO(sx: 0.05f, sy: 0.04f, sz: 0.05f));
                b.Box(0.255f, 0.018f, 0.1f, 0.045f, 0.009f, z, SOLE, new GeoBuilder.PartOpts { surface = Surface.Rubber });
                // the shin in its trouser leg, the boot's cuff round the ankle
                b.bone = (int)(left ? B.shinL : B.shinR);
                if (fine) b.Capsule(0.047f, 0.06f, 0.43f, seg, 0, 0.07f, z, legs);
                else b.Cyl(0.06f, 0.047f, 0.42f, seg, 0, 0.28f, z, legs);
                b.Cyl(0.056f, 0.058f, 0.09f, seg, 0.005f, 0.12f, z, BOOT);
                // the thigh, fuller at the top
                b.bone = (int)(left ? B.thighL : B.thighR);
                if (fine) b.Capsule(0.064f, 0.085f, 0.44f, seg, 0, 0.445f, z, legs);
                else b.Cyl(0.085f, 0.064f, 0.42f, seg, 0, 0.66f, z, legs);
            }
            // the trousers' seat and the belt
            b.bone = (int)B.pelvis;
            b.Loft(new[] { S(0.79f, 0.2f, 0.32f, 0.085f), S(0.9f, 0.215f, 0.34f, 0.09f), S(0.99f, 0.205f, 0.325f, 0.088f) }, fine ? 3 : 2, 0, 0, 0, legs);
            b.Loft(new[] { S(0.955f, 0.212f, 0.334f, 0.09f), S(0.99f, 0.21f, 0.332f, 0.09f) }, fine ? 3 : 2, 0, 0, 0, BELT, capBottom: false, capTop: false);
            // the torso: a vest over the shirt on the floor (its shoulders lit a touch brighter from above, but never past a
            // channel's full, which would shift the role's hue), a shirt in the role's colour at a desk
            b.bone = (int)B.chest;
            var vc = Palette.Hex(vest).linear;
            float vestTop = Mathf.Min(VEST_TOP, 1 / Mathf.Max(0.01f, Mathf.Max(vc.r, Mathf.Max(vc.g, vc.b))));
            b.Loft(new[]
            {
                S(0.96f, 0.2f, 0.315f, 0.085f), S(1.12f, 0.212f, 0.33f, 0.09f), S(1.29f, 0.235f, 0.36f, 0.1f),
                S(1.39f, 0.22f, 0.37f, 0.09f), S(1.445f, 0.17f, 0.3f, 0.07f), S(1.47f, 0.12f, 0.19f, 0.05f),
            }, fine ? 3 : 2, 0, 0, 0, vest, PO(top: desk || civ ? 0 : vestTop));
            if (civ)
            {
                // a jacket's open collar over a shirt
                b.Loft(new[] { S(1.44f, 0.135f, 0.2f, 0.06f), S(1.49f, 0.11f, 0.15f, 0.05f) }, fine ? 3 : 2, 0, 0, 0, "#e9e6df", capBottom: false);
            }
            else if (!desk)
            {
                // the shirt's collar at the vest's neck
                b.Loft(new[] { S(1.44f, 0.135f, 0.2f, 0.06f), S(1.49f, 0.11f, 0.15f, 0.05f) }, fine ? 3 : 2, 0, 0, 0, SHIRT, capBottom: false);
                // the reflective tape: two bands round the body and braces up the front, over the shoulders and down the back
                var tape = PO(glow: TAPE_GLOW);
                foreach (float y in new[] { 1.03f, 1.22f })
                {
                    float w = y < 1.1f ? 0.21f : 0.226f, d = y < 1.1f ? 0.326f : 0.348f;
                    b.Loft(new[] { S(y, w + 0.01f, d + 0.01f, 0.095f), S(y + 0.05f, w + 0.01f, d + 0.01f, 0.095f) }, fine ? 3 : 2, 0, 0, 0, TAPE, tape, false, false);
                }
                if (fine)
                    foreach (float z in new[] { -0.085f, 0.085f })
                    {
                        foreach (int s in new[] { -1, 1 }) b.Box(0.008f, 0.33f, 0.045f, s * 0.118f, 1.255f, z, TAPE, PO(rz: s * 0.03f, glow: TAPE_GLOW));
                        b.Box(0.2f, 0.008f, 0.045f, 0, 1.452f, z, TAPE, tape);
                    }
            }
            else
            {
                // the lanyard and its badge
                b.Box(0.012f, 0.28f, 0.018f, 0.118f, 1.3f, 0.035f, "#2554e8");
                b.Box(0.008f, 0.085f, 0.06f, 0.122f, 1.15f, 0.035f, "#f4f6fa");
            }
            b.surface = Surface.None;
            // the neck and the head: an oval skull with its jaw, nose, ears, eyes and brows
            b.bone = (int)B.head;
            b.Cyl(0.047f, 0.05f, 0.12f, seg, 0.005f, 1.49f, 0, skin);
            b.Sphere(1, 0.005f, 1.625f, 0, skin, fine ? 12 : 7, fine ? 8 : 5, PO(sx: 0.1f, sy: 0.115f, sz: 0.08f));
            if (fine) b.Sphere(1, 0.03f, 1.575f, 0, skin, 8, 6, PO(sx: 0.07f, sy: 0.058f, sz: 0.065f));
            if (fine)
            {
                b.Box(0.034f, 0.045f, 0.024f, 0.1f, 1.612f, 0, P.Shade(skin, 0.96), PO(rz: -0.25f));
                foreach (int s in new[] { -1, 1 })
                {
                    b.Sphere(1, -0.002f, 1.622f, s * 0.08f, P.Shade(skin, 0.92), 6, 5, PO(sx: 0.02f, sy: 0.032f, sz: 0.013f));
                    b.Box(0.012f, 0.016f, 0.024f, 0.093f, 1.645f, s * 0.034f, EYE);
                    b.Box(0.014f, 0.008f, 0.032f, 0.097f, 1.668f, s * 0.034f, hair);
                }
            }
            // hair: a cap of it round the back and top (under a hat it shows at the back and sides), and by style a bun, a
            // longer back or a close crop
            float hairScale = style == 2 ? 0.97f : 1;
            b.Sphere(1, -0.02f, 1.655f, 0, hair, fine ? 12 : 7, fine ? 8 : 5, PO(sx: 0.104f * hairScale, sy: 0.112f * hairScale, sz: 0.085f * hairScale));
            if (style == 1) b.Sphere(1, -0.115f, 1.63f, 0, hair, fine ? 8 : 5, fine ? 6 : 4, PO(sx: 0.045f, sy: 0.05f, sz: 0.045f));
            if (style == 3) b.Sphere(1, -0.07f, 1.53f, 0, hair, fine ? 8 : 5, fine ? 6 : 4, PO(sx: 0.055f, sy: 0.09f, sz: 0.075f));
            if (!desk && hat)
            {
                b.surface = Surface.Plastic;
                // the hard hat: a glossy shell shading down from a bright crown, its rim, the peak at the front, the ridge
                // (profiles run round anticlockwise in the radius-height plane: out along the bottom, up the side, in over the top)
                var shell = new List<Vector2> { new Vector2(0, 0.002f), new Vector2(0.133f, 0), new Vector2(0.131f, 0.02f), new Vector2(0.122f, 0.052f), new Vector2(0.105f, 0.083f), new Vector2(0.08f, 0.104f), new Vector2(0.045f, 0.115f), new Vector2(0, 0.118f) };
                b.Lathe(shell, fine ? 12 : 7, 0.008f, 1.695f, 0, hatColour ?? HAT, PO(ao: 0.82f, gloss: HAT_GLOSS, sx: 1.08f, sz: 0.9f));
                var rim = new List<Vector2> { new Vector2(0.12f, -0.004f), new Vector2(0.143f, -0.006f), new Vector2(0.143f, 0.003f), new Vector2(0.126f, 0.014f) };
                if (fine) b.Lathe(rim, 12, 0.008f, 1.695f, 0, BRIM, PO(sx: 1.08f, sz: 0.9f), 30);
                b.Sphere(1, 0.135f, 1.697f, 0, BRIM, fine ? 8 : 5, 3, PO(rz: -0.12f, sx: 0.06f, sy: 0.01f, sz: 0.085f));
                if (fine) b.CBox(0.2f, 0.022f, 0.032f, 0.008f, 0.005f, 1.808f, 0, hatColour ?? HAT, PO(gloss: HAT_GLOSS));
            }
            b.surface = Surface.Fabric;
            // the arms: a sleeve over the shoulder and down to the elbow, the forearm's sleeve, a glove or a bare hand
            foreach (int side in new[] { -1, 1 })
            {
                float z = side * (SHOULDER_Z + 0.01f);
                bool left = side < 0;
                b.bone = (int)(left ? B.upperArmL : B.upperArmR);
                if (fine) b.Capsule(0.048f, 0.062f, 0.35f, seg, 0, 1.085f, z, sleeve);
                else b.Cyl(0.062f, 0.048f, 0.33f, seg, 0, 1.26f, z, sleeve);
                b.Sphere(0.068f, 0, SHOULDER - 0.01f, side * (SHOULDER_Z - 0.005f), sleeve, fine ? 8 : 5, fine ? 6 : 4);
                b.bone = (int)(left ? B.forearmL : B.forearmR);
                if (fine) b.Capsule(0.039f, 0.049f, 0.28f, seg, 0, 0.845f, z, sleeve);
                else b.Cyl(0.049f, 0.039f, 0.27f, seg, 0, 0.98f, z, sleeve);
                b.bone = (int)(left ? B.handL : B.handR);
                if (fine) b.CBox(0.088f, 0.15f, 0.042f, 0.016f, 0.006f, WRIST_Y - 0.08f, z, hand);
                else b.Box(0.088f, 0.15f, 0.042f, 0.006f, WRIST_Y - 0.08f, z, hand);
                if (fine) b.Box(0.03f, 0.065f, 0.028f, 0.042f, WRIST_Y - 0.05f, z - side * 0.012f, hand, PO(rz: 0.35f));
            }
            // what they may hold: the scanner in the right hand, its screen lit at night; the tablet and a label in the left
            // (hung on bones of their own, which shrink to nothing while they are put away)
            float zr = SHOULDER_Z + 0.01f;
            b.surface = Surface.Plastic;
            b.bone = (int)B.scanner;
            b.Box(0.07f, 0.17f, 0.06f, 0.05f, WRIST_Y - 0.12f, zr, "#1d222c");
            b.Box(0.004f, 0.05f, 0.042f, 0.087f, WRIST_Y - 0.09f, zr, "#5fd38d", PO(glow: SCREEN_GLOW));
            b.Box(0.004f, 0.022f, 0.04f, 0.087f, WRIST_Y - 0.19f, zr, "#e2483e", PO(glow: SCREEN_GLOW));
            b.bone = (int)B.tablet;
            b.Box(0.014f, 0.27f, 0.2f, 0.03f, WRIST_Y - 0.12f, -zr + 0.04f, "#1d222c");
            b.Box(0.003f, 0.23f, 0.17f, 0.0385f, WRIST_Y - 0.12f, -zr + 0.04f, "#8fc3e8", PO(glow: SCREEN_GLOW));
            b.bone = (int)B.label;
            b.Box(0.004f, 0.14f, 0.1f, 0.03f, WRIST_Y - 0.1f, -zr + 0.02f, "#f4f6fa");
            // a phone in the right palm, its screen to the thumb's side (lit softly), and a mug of tea in the same hand
            // (each shown only while the life layer has them out: WorldPeopleLife)
            b.bone = (int)B.phone;
            b.Box(0.012f, 0.15f, 0.072f, 0.045f, WRIST_Y - 0.135f, zr - 0.012f, "#16181d");
            b.Box(0.003f, 0.13f, 0.06f, 0.0525f, WRIST_Y - 0.135f, zr - 0.012f, "#7fa8d8", PO(glow: SCREEN_GLOW));
            b.bone = (int)B.cup;
            b.Cyl(0.04f, 0.036f, 0.1f, fine ? 10 : 6, 0.075f, WRIST_Y - 0.17f, zr, "#f1efe9");
            if (fine) b.Cyl(0.034f, 0.034f, 0.004f, 10, 0.075f, WRIST_Y - 0.121f, zr, "#6b4a2e");
            var m = b.Build(key, true);
            m.bindposes = BindPoses();
            personMeshes[key] = m;
            return m;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Work poses

        enum WorkPose { ready, check, scan, label, confirm }

        /// <summary>The arms for each kind of work (radians): the right upper arm forward from hanging and its elbow's bend, then the left's.</summary>
        static readonly Dictionary<WorkPose, (float upperR, float elbowR, float upperL, float elbowL)> ARMS = new Dictionary<WorkPose, (float, float, float, float)>
        {
            [WorkPose.ready] = (0.1f, 0.45f, 0.04f, 0.18f),
            [WorkPose.check] = (0.12f, 0.35f, 0.32f, 1.25f),
            [WorkPose.scan] = (0.75f, 0.45f, 0.22f, 0.95f),
            [WorkPose.label] = (0.5f, 0.85f, 0.55f, 0.95f),
            [WorkPose.confirm] = (1.0f, 0.35f, 0.08f, 0.3f),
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

        PersonView MakePerson(GameState s, StaffMember m, bool desk, string key)
        {
            int n = NumberOf(m.id);
            string skin = SKIN_TONES[People.PersonHash(s.seed ^ 0x51ed27, n) % (uint)SKIN_TONES.Length];
            string hair = HAIR_COLORS[People.PersonHash(s.seed ^ 0x2c6b1f, n) % (uint)HAIR_COLORS.Length];
            int style = (int)(People.PersonHash(s.seed ^ 0x6a09e6, n) % 4u);
            string vest = desk ? Sim.Config.Staff.OFFICE_SHIRT[m.role] : GameSettings.VestColor(m.role);
            float scale = 0.94f + 0.12f * (People.PersonHash(s.seed ^ 0x3c6ef3, n) % 1000u) / 1000f;
            // a shift lead (round 7) wears a navy hard hat, told apart from above among the crew's white ones
            return BuildPerson(dynamicRoot, m.id, key, vest, skin, hair, desk, style, scale, hatColour: !desk && m.lead == true ? LEAD_HAT : null);
        }

        /// <summary>A person's rig and its two meshes (near and far, under a LODGroup), standing at rest under its parent.</summary>
        /// <summary>A shift lead's hard hat (round 7, Config.Leads).</summary>
        const string LEAD_HAT = "#22325a";

        static PersonView BuildPerson(Transform parent, string name, string key, string vest, string skin, string hair, bool desk, int style, float scale, bool hat = true, string trousers = null, string hatColour = null)
        {
            var v = new PersonView { key = key, scale = scale };
            v.root = new GameObject(name).transform;
            v.root.SetParent(parent, false);
            v.root.localScale = Vector3.one * v.scale;
            for (int i = 0; i < BONES; i++)
            {
                var t = new GameObject(BONE_NAME[i]).transform;
                int p = BONE_PARENT[i];
                t.SetParent(p < 0 ? v.root : v.bones[p], false);
                t.localPosition = U(BONE_AT[i]) - (p < 0 ? Vector3.zero : U(BONE_AT[p]));
                v.bones[i] = t;
            }
            var mat = PeopleMaterial();
            Renderer Skin(string name, Mesh mesh)
            {
                var go = new GameObject(name);
                go.transform.SetParent(v.root, false);
                var r = go.AddComponent<SkinnedMeshRenderer>();
                r.sharedMesh = mesh;
                r.bones = v.bones;
                r.rootBone = v.bones[(int)B.pelvis];
                r.sharedMaterial = mat;
                // generous bounds round the hips: a person never reaches more than a metre from them
                r.localBounds = new Bounds(Vector3.zero, new Vector3(2.4f, 2.4f, 2.4f));
                r.updateWhenOffscreen = false;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                r.receiveShadows = true;
                return r;
            }
            var near = Skin("person", PersonMesh(vest, skin, hair, desk, style, 0, hat, trousers, hatColour));
            var far = Skin("person far", PersonMesh(vest, skin, hair, desk, style, 1, hat, trousers, hatColour));
            var lod = v.root.gameObject.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(PERSON_LOD, new[] { near }), new LOD(0, new[] { far }) });
            lod.localReferencePoint = new Vector3(0, 0.9f, 0);
            lod.size = 1.9f;
            return v;
        }

        /// <summary>A bone turned forward (positive) or back about the axis across the body.</summary>
        static Quaternion Swing(float angle) => Quaternion.Euler(0, 0, angle * Mathf.Rad2Deg);

        /// <summary>Put an accessory away (its bone shrunk to nothing) or out.</summary>
        static void Hold(Transform bone, ref bool showing, bool show)
        {
            if (showing == show) return;
            showing = show;
            bone.localScale = show ? Vector3.one : Vector3.zero;
        }

        /// <summary>
        /// A person's bones posed: walking at stride `phase` (a full stride every 2π), seated (as a driver, at a desk or on a
        /// bench), at work in `pose` (the scanning arm nodded by `nod`), or standing. `stride` (0..1) is how far into a walk
        /// they are: the swing of the legs and arms grows from standing as they set off and dies away as they stop
        /// (WorldPeopleLife eases it), so nobody snaps from mid-stride to standing.
        /// </summary>
        static void Pose(PersonView v, bool walking, bool seated, bool driver, bool desk, bool bench, WorkPose? pose, float phase, float nod, float stride = 1)
        {
            float amp = walking ? Mathf.Clamp01(stride) : 0;
            float sw = Mathf.Sin(phase) * amp, cw = Mathf.Cos(phase);
            var bn = v.bones;
            // the legs
            float thighL, thighR, shinL, shinR, footL, footR;
            if (seated)
            {
                float t = driver ? 1.42f : 1.5f;
                float k = driver ? 1.25f : 1.5f;
                thighL = thighR = t;
                shinL = shinR = -k;
                footL = footR = k - t;
            }
            else if (walking)
            {
                // the hip swings the thigh; the knee folds through the swing (the leg coming forward) and straightens for
                // the heel strike; the ankle keeps the foot near level, toe up at the strike and pushing off behind
                const float HIP_SWING = 0.42f, KNEE = 0.95f;
                thighL = HIP_SWING * sw + 0.03f * (1 - amp);
                thighR = -HIP_SWING * sw + 0.03f * (1 - amp);
                shinL = -(0.06f + KNEE * amp * Mathf.Pow(Mathf.Max(0, cw), 1.6f));
                shinR = -(0.06f + KNEE * amp * Mathf.Pow(Mathf.Max(0, -cw), 1.6f));
                footL = -(thighL + shinL) * 0.75f + 0.12f * Mathf.Max(0, sw);
                footR = -(thighR + shinR) * 0.75f + 0.12f * Mathf.Max(0, -sw);
            }
            else
            {
                // standing: knees soft, weight even
                thighL = thighR = 0.03f;
                shinL = shinR = -0.06f;
                footL = footR = 0.03f;
            }
            bn[(int)B.thighL].localRotation = Swing(thighL);
            bn[(int)B.thighR].localRotation = Swing(thighR);
            bn[(int)B.shinL].localRotation = Swing(shinL);
            bn[(int)B.shinR].localRotation = Swing(shinR);
            bn[(int)B.footL].localRotation = Swing(footL);
            bn[(int)B.footR].localRotation = Swing(footR);
            // the hips and chest turn against each other with the stride; the chest leans a touch into the walk
            bn[(int)B.pelvis].localRotation = walking ? Quaternion.Euler(0, -5f * sw, 0) : Quaternion.identity;
            bn[(int)B.chest].localRotation = walking ? Quaternion.Euler(0, 8f * sw, 0) * Swing(0.05f * amp) : seated && !driver ? Swing(desk ? 0.12f : 0.06f) : Quaternion.identity;
            bn[(int)B.head].localRotation = walking ? Quaternion.Euler(0, -3f * sw, 0) : Quaternion.identity;
            // the arms: against the legs while walking, on the wheel at the wheel, on the knees on a bench, forearms on the
            // desk, by the work at a post (the scanning arm nods with the sim clock, so it holds when the game is paused,
            // and not at all with reduced motion)
            float upL, elL, upR, elR;
            if (driver) { upL = upR = 0.6f; elL = elR = 0.95f; }
            else if (desk) { upL = upR = 0.42f; elL = elR = 1.15f; }
            else if (bench) { upL = upR = 0.62f; elL = elR = 0.5f; }
            else if (pose != null)
            {
                var a = ARMS[pose.Value];
                upR = a.upperR + nod; elR = a.elbowR; upL = a.upperL; elL = a.elbowL;
            }
            else if (walking)
            {
                upL = -0.34f * sw + 0.02f * (1 - amp); upR = 0.34f * sw + 0.02f * (1 - amp);
                elL = 0.14f + 0.08f * amp + 0.32f * Mathf.Max(0, -sw);
                elR = 0.14f + 0.08f * amp + 0.32f * Mathf.Max(0, sw);
            }
            else { upL = upR = 0.02f; elL = elR = 0.14f; }
            bn[(int)B.upperArmL].localRotation = Swing(upL);
            bn[(int)B.upperArmR].localRotation = Swing(upR);
            bn[(int)B.forearmL].localRotation = Swing(elL);
            bn[(int)B.forearmR].localRotation = Swing(elR);
            // a scanner in hand at work; a tablet while checking a load; a label while labelling
            Hold(bn[(int)B.scanner], ref v.scanner, pose != null);
            Hold(bn[(int)B.tablet], ref v.tablet, pose == WorkPose.check);
            Hold(bn[(int)B.label], ref v.label, pose == WorkPose.label);
            // (the phone and the mug come out only in the life layer's habits: WorldPeopleLife puts them in hand)
            Hold(bn[(int)B.phone], ref v.phone, false);
            Hold(bn[(int)B.cup], ref v.cup, false);
        }

        void SyncPeopleModels(GameState s, float alpha)
        {
            seen.Clear();
            var L = GetLayout(s);
            float seatDx = (float)Walkways.BreakDx(L);
            bool calm = GameSettings.Calm;
            // the vest's colour is in the model: a change of Vest colours (Settings) makes everyone on the floor again
            GameSettings.SyncVestPalette();
            string floorKey = GameSettings.VestPalette == "distinct" ? "floor:distinct" : "floor";
            float dtReal = Mathf.Min(0.1f, Time.unscaledDeltaTime);
            // the sim's clock between its last two ticks, so a climb aboard moves every frame
            double now = s.time + alpha * Sim.Config.Balance.TICK;
            foreach (var m in s.staff.ValuesInPlace)
            {
                if (m.status == StaffStatus.offsite) continue;
                float x, y, z, h;
                bool seated = false, desk = false, bench = false, driver = false;
                // in the office at work (round 7): dressed for the office wherever the office's day takes them in the block,
                // walking at its pace (OfficeDay)
                bool officeClothes = false;
                bool? officeStepping = null;
                double officeStride = 0;
                // climbing onto or off a forklift: where they are on the way up (WorldPeopleLife.Climb)
                Climb climb = null;
                if (m.post is PostForklift pc && (m.status == StaffStatus.boarding || m.status == StaffStatus.alighting) && s.forklifts[pc.id] != null && !calm)
                    climb = ClimbOf(s, L, m, s.forklifts[pc.id], alpha, now);
                if (climb != null)
                {
                    x = climb.x; z = climb.z; h = climb.h;
                    y = (float)FLOOR_Y + climb.y;
                }
                else if (m.post is PostOffice && m.status == StaffStatus.working)
                {
                    var od = Sim.Systems.OfficeDay.At(s, m, now);
                    x = (float)od.x; z = (float)od.z; h = (float)od.heading;
                    officeClothes = true;
                    if (od.atDesk)
                    {
                        y = (float)OfficeDesks.OFFICE_BLOCK.floorY + 0.5f;
                        seated = desk = true;
                    }
                    else
                    {
                        // a meeting room chair or a kitchen stool (seat 0.47 m), or on their feet
                        y = (float)OfficeDesks.OFFICE_BLOCK.floorY + (od.seated ? 0.47f : 0);
                        seated = bench = od.seated;
                        officeStepping = od.walking;
                        officeStride = od.stride;
                    }
                }
                else if (m.post is PostForklift pf && (m.status == StaffStatus.working || m.status == StaffStatus.handover) && s.forklifts[pf.id]?.driverId == m.id)
                {
                    var f = s.forklifts[pf.id];
                    float fx = (float)(f.prevX + (f.x - f.prevX) * alpha), fz = (float)(f.prevZ + (f.z - f.prevZ) * alpha);
                    h = (float)(f.prevHeading + MathUtil.WrapAngle(f.heading - f.prevHeading) * alpha);
                    // the seat is 0.38 m behind the forklift's centre; the hips go on its cushion
                    x = fx - Mathf.Cos(h) * 0.38f; z = fz - Mathf.Sin(h) * 0.38f;
                    y = (float)FLOOR_Y + VehicleModels.FORKLIFT_SEAT_Y;
                    seated = driver = true;
                }
                else if (m.post is PostBreak pb && m.status == StaffStatus.idle && m.speed <= 0.05 && Walkways.BREAK_SEATS.TryGetValue(pb.slot % Walkways.BREAK_SLOTS.Length, out var seat)
                         && MathUtil.Hypot(m.x - Walkways.BREAK_SLOTS[pb.slot % Walkways.BREAK_SLOTS.Length].x - seatDx, m.z - Walkways.BREAK_SLOTS[pb.slot % Walkways.BREAK_SLOTS.Length].z) <= 0.35)
                {
                    x = (float)m.x; z = (float)m.z; h = (float)seat.heading;
                    y = (float)(FLOOR_Y + seat.y);
                    seated = bench = true;
                }
                else
                {
                    x = (float)(m.prevX + (m.x - m.prevX) * alpha);
                    z = (float)(m.prevZ + (m.z - m.prevZ) * alpha);
                    h = (float)(m.prevHeading + MathUtil.WrapAngle(m.heading - m.prevHeading) * alpha);
                    y = m.indoor ? (float)FLOOR_Y : OfficeDesks.InOfficeBlock(new Vec2(m.x, m.z)) ? (float)OfficeDesks.OFFICE_BLOCK.floorY : 0.02f;
                    // at a start-of-shift briefing the crew turns to its lead at the board (round 8: WorldOffice8)
                    h = BriefingFacing(s, L, m, x, z, h);
                }
                seen.Add(m.id);
                bool deskMesh = desk || officeClothes;
                string key = deskMesh ? "desk" : m.lead == true ? floorKey + ":lead" : floorKey;
                if (personViews.TryGetValue(m.id, out var v) && v.key != key)
                {
                    Drop(v.root);
                    personViews.Remove(m.id);
                    v = null;
                }
                if (v == null)
                {
                    v = MakePerson(s, m, deskMesh, key);
                    personViews[m.id] = v;
                }
                if (v.seed == 0) v.seed = LifeSeed(s.seed, m.id);
                if (climb != null)
                {
                    // the climb poses them itself (standing at the foot, seated at the top)
                    v.walkW = 0;
                    v.root.localPosition = new Vector3(x, y, -z);
                    v.root.localRotation = Quaternion.Euler(0, h * Mathf.Rad2Deg, 0);
                    PoseClimb(v, climb);
                    continue;
                }
                // seated, the hips go on the seat (y is the seat's height); standing, the feet go on the floor
                if (seated) y -= HIP * v.scale;
                bool stepping = !seated && (officeStepping ?? m.speed > 0.05);
                // into their stride as they set off, out of it as they stop (a quarter of a second each way)
                v.walkW = seated ? 0 : Mathf.MoveTowards(v.walkW, stepping ? 1 : 0, dtReal * (stepping ? 4.5f : 3.5f));
                if (calm) v.walkW = stepping ? 1 : 0;
                bool walking = !seated && v.walkW > 0.01f;
                float stride = v.walkW * v.walkW * (3 - 2 * v.walkW);
                // the gait: a full stride (two steps) every 1.5 m walked
                float phase = (float)(officeStepping != null ? officeStride : m.stride) * 4.2f;
                float sw = Mathf.Sin(phase) * stride;
                // at their post: posed from their work, turned to face the pallet they scan (never while walking or sitting)
                var work = seated || stepping ? null : WorkPoseOf(s, m) ?? BriefingPose(s, m);
                float turn = work != null ? TurnTowards(h, x, z, work.Value.face) : 0;
                // the pelvis is highest over a straight stance leg and dips as both feet touch
                float bob = walking ? (0.012f - 0.03f * sw * sw) * v.scale * stride : 0;
                v.root.localPosition = new Vector3(x, y + bob, -z);
                v.root.localRotation = Quaternion.Euler(0, (h + turn) * Mathf.Rad2Deg, 0);
                var pose = work?.pose;
                // a checker's scanner beeps as they scan each pallet at the door (the sort bench's scans are the simulation's own)
                bool scanning = pose == WorkPose.scan && m.role == StaffRole.checker;
                if (scanning && !v.scanning) LifeEvent(LifeSound.scanBeep, x, z);
                v.scanning = scanning;
                float nod = pose == WorkPose.scan && !calm ? Mathf.Sin((float)(s.time * SCAN_RATE) + NumberOf(m.id)) * SCAN_NOD : 0;
                Pose(v, walking, seated, driver, desk, bench, pose, phase, nod, stride);
                // the life in them (WorldPeopleLife): a driver's eyes on the way they go and on the forks; breathing, the
                // weight from foot to foot and the habits of someone standing about; the tea, the phone and the talk at the
                // break table; the typing at a desk
                if (!calm)
                {
                    if (driver) DriverLook(s, v, s.forklifts[((PostForklift)m.post).id], alpha, dtReal);
                    else if (bench) SeatedLife(v, now, LifeMode.bench);
                    else if (desk) SeatedLife(v, now, LifeMode.desk);
                    else if (!stepping) StandLife(v, now, pose != null ? LifeMode.post : m.status == StaffStatus.waiting ? LifeMode.waiting : LifeMode.idle, 1 - stride);
                }
                // on the floor they keep an eye on a forklift driving close by (WorldVehicleSignals)
                if (!seated && !calm) GlanceAtForklifts(s, m.id, v, x, z, h + turn, m.indoor, !stepping && pose == null);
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
