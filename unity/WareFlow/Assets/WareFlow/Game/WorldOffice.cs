using System;
using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Layout.OfficeDesks;
using static WareFlow.Sim.Layout.Site;
using PLACES = WareFlow.Sim.Systems.OfficeDay.PLACES;

namespace WareFlow.Game
{
    /// <summary>
    /// The site's own buildings beside the yard and the paint on the dock aprons (the original `render/layers/site.ts`
    /// and `render/layers/apron.ts`). The office block stands empty and grey until the company rents it; rented a floor at
    /// a time, its cladding and trim take the company's colours, its door gets a sign, its rooms are furnished and more of
    /// its windows are lit after dark. Its walls facing the camera drop to a sill and its first floor and roof lift away
    /// with the warehouse's cutaway. The car park's bays follow its upgrade level, with each person's car in a bay while they are on\r
    /// site (on the kerb outside the gate when the car park is full; WorldCarPark drives them in and out); pedestrian barriers rail the yard's footpaths.
    /// Each dock door gets its bay painted on the apron, with its number read from the yard.
    /// </summary>
    public sealed partial class WorldView
    {
        enum OfficeSideId { N, S, E, W }

        sealed class OfficeSide
        {
            public OfficeSideId side;
            public Transform solid, details;
            public float cut;
        }

        Transform siteRoot;
        string siteKey;
        readonly List<OfficeSide> officeSides = new List<OfficeSide>();
        /// <summary>Each side's cutaway when the block was last built again (by OfficeSideId), for the new one to start from.</summary>
        readonly float[] officeCutKept = new float[4];
        Transform officeUpper;
        float officeUpperCut;
        static Material glowMat;
        /// <summary>The cutaway the warehouse is opening to (0 or 1), which the office block follows.</summary>
        float cutTarget;

        static GeoBuilder.PartOpts Op(float rx = 0, float ry = 0, float rz = 0, float ao = 0, float top = 0, float gloss = 0, float glow = 0) =>
            new GeoBuilder.PartOpts { rx = rx, ry = ry, rz = rz, ao = ao, top = top, gloss = gloss, glow = glow };

        /// <summary>
        /// The office's surface tags (GeoBuilder's gloss and glow in the vertex alpha): glass glossy. After dark the lit windows, the door lamp, screens, server lights and ceiling
        /// strips are drawn with the glow material, whose warm light (about 1.5 at night, after the tone map) already
        /// passes the bloom's threshold; their own glow tags add only a hint of each part's colour on top (a blue screen,
        /// a green server lamp), none on the windows, so nothing glows twice over. The sign over the door (not on the glow
        /// material) glows faintly in its own white.
        /// </summary>
        const float OFFICE_GLASS = 0.85f;
        const float WINDOW_GLOW = 0, LAMP_GLOW = 0.3f, SIGN_PLATE_GLOW = 0.3f, SCREEN_GLOW_OFFICE = 0.25f, CEILING_GLOW = 0.1f, SERVER_GLOW = 0.35f;

        /// <summary>The vertex-colour material that glows after dark (lit windows, screens, ceiling lights).</summary>
        static Material GlowMaterial() => glowMat != null ? glowMat : glowMat = MakeVertexMaterial("WareFlow glow", 0.3f, 0);


        // ------------------------------------------------------------------ text painted on the world

        static Font font;
        static Material textMat;

        /// <summary>The overlay material with the font's glyphs, hidden behind what stands in front as everything else is.</summary>
        static Material TextMaterial()
        {
            if (textMat != null) return textMat;
            textMat = Overlay("#ffffff", 1, 1);
            textMat.name = "WareFlow text";
            textMat.SetTexture("_MainTex", font.material.mainTexture);
            return textMat;
        }

        /// <summary>
        /// Words lying flat or standing on a wall: Unity's built-in font as a text mesh, `height` metres from the top of a
        /// capital to the baseline. Lying flat, the text reads upright to someone looking north (or south, `flip`).
        /// </summary>
        static Transform WorldText(Transform parent, string text, float height, string hex, Vector3 at, Quaternion rotation, float opacity = 1, bool bold = true)
        {
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var go = new GameObject($"Text {text}");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localRotation = rotation;
            var tm = go.AddComponent<TextMesh>();
            tm.font = font;
            tm.text = text;
            tm.fontSize = 96;
            // a text mesh's capital stands about 0.7 of its character size times its font size over ten
            tm.characterSize = height / (0.7f * 9.6f);
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            // the overlay shader takes vertex colours as they are (linear), and the glyphs' coverage from the font's texture
            var c = Palette.Hex(hex).linear;
            c.a = opacity;
            tm.color = c;
            font.RequestCharactersInTexture(text, tm.fontSize, tm.fontStyle);
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = TextMaterial();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go.transform;
        }

        // ------------------------------------------------------------------ cars

        /// <summary>Each person's car: parked while they are on site, driving in before their shift and away after it (WorldCarPark).</summary>
        void SyncCars(GameState s) => SyncStaffCars(s);

        // ------------------------------------------------------------------ building it

        /// <summary>What the site's buildings and paint are built from: the site, the office and car park levels, the barriers, the building and its doors.</summary>
        static string SiteKey(GameState s, SiteLayout L)
        {
            var ids = new List<string>();
            foreach (var d in L.docks) ids.Add(d.id);
            ids.Sort(StringComparer.Ordinal);
            return $"{s.siteId}:{s.upgrades.Get(UpgradeId.siteOffice)}:{s.upgrades.Get(UpgradeId.carPark)}:{(s.upgrades.Get(UpgradeId.pedestrianBarriers) > 0 ? 1 : 0)}:{L.building.x1}:{string.Join(",", ids)}:{ReceptionWall(s)}";
        }

        /// <summary>The certificate schemes a reception can show, in the order they hang (Config.Accreditation), and the colour of each one's band.</summary>
        static readonly (string id, string colour)[] CERTIFICATES = { ("iso9001", "#2554e8"), ("brcgs", "#37a24b"), ("tapa", "#22325a"), ("gdp", "#11a58c"), ("adr", "#f08a24") };

        /// <summary>The most trophies the reception counter shows.</summary>
        const int TROPHIES_SHOWN = 4;

        /// <summary>
        /// What hangs in the reception (round 7) as one number: a bit for each certificate the site holds now
        /// (CERTIFICATES), and the trophies the company has won (up to TROPHIES_SHOWN) above them. 0 before the office is rented.
        /// </summary>
        static int ReceptionWall(GameState s)
        {
            if (s.upgrades.Get(UpgradeId.siteOffice) <= 0) return 0;
            int bits = 0;
            for (int i = 0; i < CERTIFICATES.Length; i++)
                if (Sim.Systems.AccreditationSystem.Holds(s, CERTIFICATES[i].id)) bits |= 1 << i;
            int cups = Math.Min(TROPHIES_SHOWN, s.progress?.league?.trophies?.Count ?? 0);
            return bits | cups << CERTIFICATES.Length;
        }

        // what the site key was last made from (checked every frame): the key is made again only when one of them changes
        string siteKeyNow, siteKeySite;
        SiteLayout siteKeyLayout;
        double siteKeyEdge;
        int siteKeyOffice, siteKeyCarPark, siteKeyWall;
        bool siteKeyBarriers;
        /// <summary>The reception's wall as the office was last built (ReceptionWall).</summary>
        int officeWall;

        /// <summary>SiteKey now, without its list and strings every frame (a layout never changes once made: the same layout has the same doors).</summary>
        string SiteKeyNow(GameState s, SiteLayout L)
        {
            int office = s.upgrades.Get(UpgradeId.siteOffice), carPark = s.upgrades.Get(UpgradeId.carPark);
            bool barriers = s.upgrades.Get(UpgradeId.pedestrianBarriers) > 0;
            int wall = ReceptionWall(s);
            if (siteKeyNow != null && s.siteId == siteKeySite && ReferenceEquals(L, siteKeyLayout) && L.building.x1 == siteKeyEdge && office == siteKeyOffice && carPark == siteKeyCarPark && barriers == siteKeyBarriers && wall == siteKeyWall)
                return siteKeyNow;
            (siteKeySite, siteKeyLayout, siteKeyEdge) = (s.siteId, L, L.building.x1);
            (siteKeyOffice, siteKeyCarPark, siteKeyBarriers, siteKeyWall) = (office, carPark, barriers, wall);
            return siteKeyNow = SiteKey(s, L);
        }

        void SyncSiteBuildings(GameState s, SiteLayout L)
        {
            string key = SiteKeyNow(s, L);
            if (key == siteKey && siteRoot != null) return;
            siteKey = key;
            if (siteRoot != null) Destroy(siteRoot.gameObject);
            // the office block's cutaway kept as it stands, as the warehouse's is (it never snaps shut and eases open again)
            foreach (var o in officeSides) officeCutKept[(int)o.side] = o.cut;
            officeSides.Clear();
            siteRoot = new GameObject("Site buildings").transform;
            siteRoot.SetParent(transform, false);
            int level = Math.Max(0, Math.Min(Office.OFFICE_LEVELS.Count, s.upgrades.Get(UpgradeId.siteOffice)));
            officeWall = ReceptionWall(s);
            BuildOffice(level);
            BuildCarPark(s.upgrades.Get(UpgradeId.carPark));
            if (s.upgrades.Get(UpgradeId.pedestrianBarriers) > 0) BuildBarriers(L);
            BuildApron(L);
        }

        /// <summary>Painted bays for every row the car park has at this level.</summary>
        void BuildCarPark(double level)
        {
            var g = new GeoBuilder();
            float CL = (float)CarPark.CAR.length, CW = (float)CarPark.CAR.width;
            foreach (var bay in CarPark.CarParkBays(level))
            {
                bool along = Math.Abs(Math.Cos(bay.heading)) > 0.5;
                float w = along ? CL + 0.5f : CW + 0.4f;
                float d = along ? CW + 0.4f : CL + 0.5f;
                g.Outline((float)bay.x - w / 2, (float)bay.z - d / 2, (float)bay.x + w / 2, (float)bay.z + d / 2, 0.1f, 0.034f, P.laneWhite);
            }
            if (!g.Empty) OwnedChild(siteRoot, "Car park bays", g.Build("car park"), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Yellow guard rails along the yard's footpaths on the side the traffic passes (config/safety.ts).</summary>
        void BuildBarriers(SiteLayout L)
        {
            var g = new GeoBuilder();
            const string yellow = "#f2b63a", black = "#2b2f36";
            void Rail(float ax, float az, float bx, float bz)
            {
                float len = Mathf.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (len < 1) return;
                float ux = (bx - ax) / len, uz = (bz - az) / len;
                float ry = -Mathf.Atan2(uz, ux);
                float mx = (ax + bx) / 2, mz = (az + bz) / 2;
                g.Box(len, 0.07f, 0.07f, mx, 1.05f, mz, yellow, Op(ry: ry));
                g.Box(len, 0.06f, 0.06f, mx, 0.6f, mz, yellow, Op(ry: ry));
                int n = Math.Max(1, (int)Math.Round(len / 2));
                for (int i = 0; i <= n; i++)
                {
                    float t = (float)i / n;
                    g.Box(0.09f, 1.1f, 0.09f, ax + ux * len * t, 0.55f, az + uz * len * t, yellow, Op(ry: ry));
                }
                foreach (var (px, pz) in new[] { (ax, az), (bx, bz) })
                {
                    g.Box(0.12f, 0.34f, 0.5f, px + ux * 0.1f, 0.84f, pz + uz * 0.1f, black, Op(ry: ry));
                    g.Box(0.13f, 0.12f, 0.5f, px + ux * 0.1f, 0.84f, pz + uz * 0.1f, yellow, Op(ry: ry));
                }
            }
            float pxs = (float)Walkways.FootpathX(L);
            const float off = 0.85f;
            Rail(pxs - off, 26.2f, pxs - off, -15.4f);
            Rail(pxs - 1.2f, -16.6f + off, (float)L.building.x1 + 1.6f, -16.6f + off);
            Rail(31.0f - off, (float)LANES.gateZ - 2.4f, 31.0f - off, (float)LANES.gateZ + 2.6f);
            OwnedChild(siteRoot, "Pedestrian barriers", g.Build("barriers"), VertexMaterial());
        }

        /// <summary>A door's bay on an apron: from the wall (z0) to the apron's far edge (z1); the yard lies at `dir` z from the wall.</summary>
        void BuildApron(SiteLayout L)
        {
            if (L.docks.Count == 0) return;
            var g = new GeoBuilder();
            var guides = new HashSet<string>();
            var bays = new List<(string label, float x, float z0, float z1, int dir)>();
            foreach (var d in L.docks)
            {
                if (d.side == DockSide.north) bays.Add(($"IN {d.number}", (float)d.x, (float)HUB.northApronZ0, (float)HUB.northApronZ1, -1));
                else bays.Add((d.number.ToString(), (float)d.x, (float)APRON.z0, (float)APRON.z1, 1));
            }
            // a guide line each side of every bay; bays side by side on one apron share the one between them (the line
            // starts past the drivers' zone where one is painted over it: DriverZones)
            var zones = new HashSet<string>();
            foreach (var b in bays) zones.Add($"{b.dir}:{b.x + (b.dir > 0 ? 4 : -4)}");
            foreach (var b in bays)
                foreach (float gx in new[] { b.x - 4, b.x + 4 })
                {
                    if (!guides.Add($"{b.dir}:{gx}")) continue;
                    float from = zones.Contains($"{b.dir}:{gx}") ? 2.15f : 0.3f;
                    g.Line(gx, b.z0 + b.dir * from, gx, b.z1 - b.dir * 0.6f, 0.16f, 0.035f, P.laneYellow);
                }
            // the drivers' zones and the wheel chocks' stands (WorldDrivers)
            DriverZones(g, bays);
            foreach (var b in bays)
            {
                g.Line(b.x - 1.6f, b.z0 + b.dir * 0.3f, b.x - 1.6f, b.z0 + b.dir * 6, 0.1f, 0.036f, "#ffffff");
                g.Line(b.x + 1.6f, b.z0 + b.dir * 0.3f, b.x + 1.6f, b.z0 + b.dir * 6, 0.1f, 0.036f, "#ffffff");
            }
            OwnedChild(siteRoot, "Apron paint", g.Build("apron"), VertexMaterial()).GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // the wear in each bay: tyre tracks and grime on the concrete, under the paint, running from the door (the
            // top of the texture towards the wall)
            var wear = new List<Quad>();
            foreach (var b in bays) wear.Add(new Quad(b.x, b.z0 + b.dir * (0.3f + 5.5f), 3.4f, 11, b.dir > 0 ? Mathf.PI : 0));
            DecalChild(siteRoot, "Bay wear", wear, 0.03f, Decal(WearTextures.TyreMarks()), false);
            // the bay's number near the apron's far edge, read from the yard's side like every other label
            foreach (var b in bays)
                WorldText(siteRoot, b.label, 1.3f, "#ffffff", W(b.x, 0.05, b.z1 - b.dir * 2.2f), Quaternion.Euler(90, b.dir > 0 ? 0 : 180, 0), 0.9f);
        }

        void BuildOffice(int level)
        {
            float x0 = (float)OFFICE_BLOCK.x0, x1 = (float)OFFICE_BLOCK.x1, z0 = (float)OFFICE_BLOCK.z0, z1 = (float)OFFICE_BLOCK.z1;
            float H = (float)OFFICE_BLOCK.height, floorY = (float)OFFICE_BLOCK.floorY, upperY = (float)OFFICE_BLOCK.upperY;
            bool rented = level > 0;
            float cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
            const float T = 0.25f;
            // an empty block is clad in grey with grey trim, like the end of a warehouse the company has not grown into
            string wall = rented ? P.office : P.wallGreyLight;
            string trim = rented ? P.officeTrim : P.roofTrimGrey;
            string frame = rented ? P.officeTrim : P.roofGrey;
            string mullion = rented ? P.trimNavy : P.roofTrimGrey;
            var door = Walkways.WALK.officeDoor;
            float dx = (float)door.x, dzc = (float)door.z;
            var baseG = new GeoBuilder();
            baseG.Block(x1 - x0 + 1, floorY, z1 - z0 + 1, cx, 0, cz, P.curb);
            // the ground floor inside: carpet once rented, bare concrete before
            baseG.Flat(x1 - x0 - 2 * T, z1 - z0 - 2 * T, cx, floorY + 0.012f, cz, rented ? "#c9d2e3" : "#dfe3ea");
            // the step outside the door
            baseG.Block(1.8f, 0.2f, 1.4f, dx, 0, z1 + 0.7f, P.curb);
            OwnedChild(siteRoot, "Office base", baseG.Build("office base"), VertexMaterial());
            new ContactShadows().Around(x0 - 0.5f, z0 - 0.5f, x1 + 0.5f, z1 + 0.5f, 2.0f, 0.28f, 0.045f).Build(siteRoot, "Office contact shadows");
            // windows: the floors the company rents are lit after dark (a corner of the ground floor, the whole floor, both floors)
            var rw = Rng(5);
            double LitShare(int floor, float x, float z)
            {
                if (level == 0) return 0;
                if (floor == 1) return level >= 3 ? 0.68 : 0;
                if (level >= 2) return 0.68;
                return Math.Sqrt((x - dx) * (x - dx) + (z - dzc) * (z - dzc)) < 6 ? 0.8 : 0;
            }
            var walls = new Dictionary<OfficeSideId, (GeoBuilder g, GeoBuilder d, GeoBuilder lit)>();
            foreach (OfficeSideId sd in Enum.GetValues(typeof(OfficeSideId))) walls[sd] = (new GeoBuilder(), new GeoBuilder(), new GeoBuilder());
            // the long walls run over the corners; the short ones fit between them
            walls[OfficeSideId.S].g.Block(x1 - x0, H, T, cx, floorY, z1 - T / 2, wall, Op(ao: 0.84f));
            walls[OfficeSideId.N].g.Block(x1 - x0, H, T, cx, floorY, z0 + T / 2, wall, Op(ao: 0.84f));
            walls[OfficeSideId.W].g.Block(T, H, z1 - z0 - 2 * T, x0 + T / 2, floorY, cz, wall, Op(ao: 0.84f));
            walls[OfficeSideId.E].g.Block(T, H, z1 - z0 - 2 * T, x1 - T / 2, floorY, cz, wall, Op(ao: 0.84f));
            const float GLASS_H = 2.1f;
            void Glazing(OfficeSideId side, float nx, float nz, float wx, float wz, float y, bool lit)
            {
                var w = walls[side];
                bool horiz = nz != 0;
                void Place(GeoBuilder into, float outw, float h, float wide, float yy, float off, string color, float ao = 0, float gloss = 0, float glow = 0) =>
                    into.Box(horiz ? wide : 0.05f, h, horiz ? 0.05f : wide, wx + nx * outw + (horiz ? off : 0), yy, wz + nz * outw + (horiz ? 0 : off), color, Op(ao: ao, gloss: gloss, glow: glow));
                // a lit pane glows after dark (its gloss is the glow's), a dark one is glossy glass
                if (lit) Place(w.lit, 0.03f, GLASS_H, 2.32f, y + GLASS_H / 2, 0, P.window, 0.72f, glow: WINDOW_GLOW);
                else Place(w.d, 0.03f, GLASS_H, 2.32f, y + GLASS_H / 2, 0, P.window, 0.72f, gloss: OFFICE_GLASS);
                foreach (float off in new[] { -1.16f, -0.58f, 0, 0.58f, 1.16f }) Place(w.d, 0.075f, GLASS_H + 0.06f, 0.06f, y + GLASS_H / 2, off, mullion);
                foreach (float yy in new[] { y, y + GLASS_H }) Place(w.d, 0.075f, 0.06f, 2.4f, yy, 0, mullion);
                Place(w.d, 0.09f, 0.05f, 2.4f, y - 0.04f, 0, frame);
            }
            float[] floors = { 1.0f, 4.3f };
            for (int floor = 0; floor < 2; floor++)
            {
                float y = floors[floor];
                for (float z = z0 + 1.5f; z < z1 - 0.5f; z += 2.4f) Glazing(OfficeSideId.W, -1, 0, x0, z + 0.6f, y, rw() < LitShare(floor, x0, z + 0.6f));
                for (float x = x0 + 1.4f; x < x1 - 0.6f; x += 2.4f)
                {
                    // no window where the door is
                    if (floor == 0 && Math.Abs(x + 0.5f - dx) < 1.6f) continue;
                    Glazing(OfficeSideId.S, 0, 1, x + 0.5f, z1, y, rw() < LitShare(floor, x + 0.5f, z1));
                }
                for (float z = z0 + 1.5f; z < z1 - 0.5f; z += 2.4f) Glazing(OfficeSideId.E, 1, 0, x1, z + 0.6f, y, rw() < LitShare(floor, x1, z + 0.6f));
            }
            // a band round the block between the floors, in the company's blue once rented
            string band = rented ? P.wallBlue : P.wallGrey;
            walls[OfficeSideId.S].d.Box(x1 - x0 + 0.32f, 0.12f, 0.16f, cx, 3.2f, z1 + 0.08f, band);
            walls[OfficeSideId.N].d.Box(x1 - x0 + 0.32f, 0.12f, 0.16f, cx, 3.2f, z0 - 0.08f, band);
            walls[OfficeSideId.W].d.Box(0.16f, 0.12f, z1 - z0, x0 - 0.08f, 3.2f, cz, band);
            walls[OfficeSideId.E].d.Box(0.16f, 0.12f, z1 - z0, x1 + 0.08f, 3.2f, cz, band);
            // the door on the south face, by the car park: frame, glazing, a lamp over it and a canopy on two posts
            var S = walls[OfficeSideId.S];
            float dz = z1 + 0.02f;
            S.d.Block(1.3f, 2.3f, 0.08f, dx, 0.2f, dz, P.trimNavy);
            S.d.Box(0.5f, 1.6f, 0.05f, dx - 0.3f, 1.4f, dz + 0.04f, P.window, Op(gloss: OFFICE_GLASS));
            S.d.Box(0.5f, 1.6f, 0.05f, dx + 0.3f, 1.4f, dz + 0.04f, P.window, Op(gloss: OFFICE_GLASS));
            S.lit.Box(0.3f, 0.08f, 0.12f, dx, 2.44f, z1 + 0.14f, "#eef2f8", Op(glow: LAMP_GLOW));
            // inside, the green fire exit sign over the door, lit once the office is rented (round 7); it goes with the wall
            // when the cutaway drops it
            if (rented) S.lit.Box(0.6f, 0.18f, 0.03f, dx, 2.5f, z1 - T - 0.03f, "#2fa84f", Op(glow: SCREEN_GLOW_OFFICE));
            S.d.Block(1.9f, 0.1f, 1.2f, dx, 2.55f, z1 + 0.6f, rented ? P.wallBlueDark : P.wallGreyDark);
            foreach (int sgn in new[] { -1, 1 }) S.d.Block(0.08f, 2.35f, 0.08f, dx + sgn * 0.85f, 0.2f, z1 + 1.1f, "#9aa5b7");
            if (rented)
            {
                // the company's flag beside the entrance
                S.d.Cyl(0.15f, 0.18f, 0.1f, 10, x0 + 1.2f, 0.05f, z1 + 1.6f, "#9aa5b7");
                S.d.Cyl(0.035f, 0.045f, 5.6f, 8, x0 + 1.2f, 2.9f, z1 + 1.6f, "#c7ced9");
                S.d.Box(0.9f, 0.55f, 0.02f, x0 + 1.68f, 5.35f, z1 + 1.6f, P.wallBlue);
            }
            foreach (OfficeSideId sd in Enum.GetValues(typeof(OfficeSideId)))
            {
                var part = new OfficeSide { side = sd, cut = officeCutKept[(int)sd], solid = new GameObject($"Office wall {sd}").transform, details = new GameObject($"Office details {sd}").transform };
                part.solid.SetParent(siteRoot, false);
                part.details.SetParent(siteRoot, false);
                officeSides.Add(part);
                OwnedChild(part.solid, "wall", walls[sd].g.Build($"office wall {sd}"), CladdingMaterial());
                if (!walls[sd].d.Empty) OwnedChild(part.details, "details", walls[sd].d.Build($"office details {sd}"), VertexMaterial());
                if (!walls[sd].lit.Empty) OwnedChild(part.details, "lit", walls[sd].lit.Build($"office lit {sd}"), GlowMaterial());
            }
            // the first floor and the roof: they lift away with the cutaway
            var up = new GeoBuilder();
            up.Box(x1 - x0 - 2 * T, 0.2f, z1 - z0 - 2 * T, cx, upperY, cz, "#e4e8f0");
            up.Block(x1 - x0 + 0.3f, 0.4f, z1 - z0 + 0.3f, cx, H + floorY - 0.2f, cz, trim);
            foreach (float hx in new[] { x0 + 3, x0 + 6 })
            {
                up.Block(1.6f, 1.1f, 1.2f, hx, H + floorY + 0.2f, z0 + 4, P.hvac);
                up.Cyl(0.42f, 0.42f, 0.05f, 12, hx, H + floorY + 1.325f, z0 + 4, P.hvacDark);
            }
            officeUpper = new GameObject("Office upper floor and roof").transform;
            officeUpper.SetParent(siteRoot, false);
            OwnedChild(officeUpper, "upper", up.Build("office upper"), RoofMaterial());
            if (rented)
            {
                Furnish(level);
                // the company's sign over the door, on the band between the floors
                var sd = officeSides.Find(o => o.side == OfficeSideId.S).details;
                var plate = new GeoBuilder();
                plate.Box(2.6f, 0.65f, 0.04f, dx, 3.5f, z1 + 0.18f, "#ffffff", Op(glow: SIGN_PLATE_GLOW));
                OwnedChild(sd, "sign", plate.Build("office sign"), VertexMaterial());
                WorldText(sd, "WareFlow", 0.26f, P.wallBlue, W(dx, 3.58f, z1 + 0.21f), Quaternion.identity);
                WorldText(sd, "Site office", 0.13f, "#5b6785", W(dx, 3.33f, z1 + 0.21f), Quaternion.identity, 1, false);
            }
        }

        /// <summary>
        /// The ground floor the company rents, fitted out room by room (layout/officeDesks OFFICE_ROOMS): reception,
        /// desk pods, the manager's glass office, the IT room, the meeting room and the kitchenette, furnished as the
        /// office levels rent them. Screens and ceiling lights glow after dark.
        /// </summary>
        void Furnish(int level)
        {
            float x0 = (float)OFFICE_BLOCK.x0, x1 = (float)OFFICE_BLOCK.x1, upperY = (float)OFFICE_BLOCK.upperY;
            float y = (float)OFFICE_BLOCK.floorY;
            var g = new GeoBuilder();
            var glow = new GeoBuilder();
            const float H = 2.4f;
            void Partition(double ax, double az, double bx, double bz, bool glass, double? at = null, double gap = 1.1)
            {
                bool horiz = Math.Abs(az - bz) < 1e-3;
                var runs = new List<(double a, double b)>();
                double lo = horiz ? Math.Min(ax, bx) : Math.Min(az, bz);
                double hi = horiz ? Math.Max(ax, bx) : Math.Max(az, bz);
                if (at == null) runs.Add((lo, hi));
                else
                {
                    runs.Add((lo, at.Value - gap / 2));
                    runs.Add((at.Value + gap / 2, hi));
                }
                foreach (var (a, b) in runs)
                {
                    float len = (float)(b - a);
                    if (len <= 0.05f) continue;
                    float mid = (float)(a + b) / 2;
                    float px = horiz ? mid : (float)ax;
                    float pz = horiz ? (float)az : mid;
                    if (glass)
                    {
                        g.Block(horiz ? len : 0.06f, 0.9f, horiz ? 0.06f : len, px, y, pz, "#d9e0ee", Op(ao: 0.9f));
                        g.Box(horiz ? len : 0.04f, H - 0.95f, horiz ? 0.04f : len, px, y + 0.9f + (H - 0.95f) / 2, pz, "#b9d2fb", Op(gloss: OFFICE_GLASS));
                    }
                    else g.Block(horiz ? len : 0.06f, H - 0.05f, horiz ? 0.06f : len, px, y, pz, "#e4e8f0", Op(ao: 0.88f));
                    g.Box(horiz ? len + 0.1f : 0.1f, 0.08f, horiz ? 0.1f : len + 0.1f, px, y + H, pz, "#f4f7fd");
                    foreach (double e in new[] { a, b }) g.Block(0.12f, H, 0.12f, horiz ? (float)e : (float)ax, y, horiz ? (float)az : (float)e, "#7d879a");
                }
            }
            var man = OFFICE_ROOMS.manager;
            var it = OFFICE_ROOMS.it;
            var meet = OFFICE_ROOMS.meeting;
            var kit = OFFICE_ROOMS.kitchen;
            var rec = OFFICE_ROOMS.reception;
            // the manager's office and the meeting room are glazed; the IT room and the kitchen have solid walls
            Partition(man.x1, man.z0, man.x1, man.z1, true, OFFICE_DESKS[4].z);
            Partition(man.x0, man.z1, man.x1, man.z1, true);
            Partition(it.x0, it.z0, it.x0, it.z1, false, OFFICE_DESKS[5].z);
            Partition(it.x0, it.z1, it.x1, it.z1, false);
            Partition(meet.x0, meet.z0, meet.x0, meet.z1, true, (meet.z0 + meet.z1) / 2);
            Partition(meet.x0, meet.z0, meet.x1, meet.z0, true);
            Partition(meet.x0, meet.z1, meet.x1, meet.z1, true);
            Partition(kit.x0, kit.z0, kit.x0, kit.z1, false, (kit.z0 + kit.z1) / 2);
            Partition(kit.x0, kit.z0, kit.x1, kit.z0, false);
            var ppl = OFFICE_ROOMS.people;
            if (level >= 3)
            {
                // the people office (round 7): glazed to the corridor, its door at the aisle behind the chairs, a solid wall
                // to the pods (the filing cabinets stand against its far side); the manager's glass is its north wall
                Partition(ppl.x1, ppl.z0, ppl.x1, ppl.z1, true, PEOPLE_AISLE_Z);
                Partition(ppl.x0, ppl.z1, ppl.x1, ppl.z1, false);
                // the HR advisor's visitor chair across the desk, a cabinet, a first-aid box and the safety board on the
                // south wall, and a plant in the corner
                var hrDesk = OFFICE_DESKS[7];
                g.Block(0.42f, 0.45f, 0.42f, (float)hrDesk.x, y, (float)hrDesk.z - 1.55f, "#3864f0");
                g.Box(0.42f, 0.4f, 0.06f, (float)hrDesk.x, y + 0.65f, (float)hrDesk.z - 1.78f, "#3864f0");
                g.Block(0.9f, 1.1f, 0.42f, (float)ppl.x0 + 0.55f, y, (float)ppl.z0 + 0.95f, "#c7ced9", Op(ao: 0.9f, ry: Mathf.PI / 2));
                float wz = (float)ppl.z1 - 0.06f;
                g.Box(0.3f, 0.3f, 0.1f, (float)ppl.x0 + 0.7f, y + 1.45f, wz, "#2f9e44");
                g.Box(0.18f, 0.05f, 0.012f, (float)ppl.x0 + 0.7f, y + 1.45f, wz - 0.055f, "#ffffff");
                g.Box(0.05f, 0.18f, 0.012f, (float)ppl.x0 + 0.7f, y + 1.45f, wz - 0.055f, "#ffffff");
                g.Box(1.1f, 0.75f, 0.03f, (float)ppl.x0 + 2.5f, y + 1.5f, wz, "#2f9e44");
                foreach (var (px, py, c) in new[] { (-0.32f, 0.12f, "#ffffff"), (0.0f, 0.15f, "#fff3b0"), (0.3f, 0.1f, "#ffffff"), (-0.15f, -0.17f, "#ffffff"), (0.22f, -0.16f, "#ffd33d") })
                    g.Box(0.22f, 0.28f, 0.01f, (float)ppl.x0 + 2.5f + px, y + 1.5f + py, wz - 0.022f, c);
                g.Cyl(0.2f, 0.16f, 0.4f, 10, (float)ppl.x0 + 0.45f, y + 0.2f, (float)ppl.z1 - 0.45f, "#c8473d");
                g.Sphere(0.32f, (float)ppl.x0 + 0.45f, y + 0.66f, (float)ppl.z1 - 0.45f, "#37a24b", 8, 6);
            }
            // a low glass screen with planters between the reception and the desks
            g.Block((float)(rec.x1 - rec.x0) - 1.2f, 0.5f, 0.3f, (float)(rec.x0 + rec.x1) / 2 - 0.6f, y, (float)rec.z0, "#7d879a", Op(ao: 0.88f));
            g.Box((float)(rec.x1 - rec.x0) - 1.3f, 0.7f, 0.04f, (float)(rec.x0 + rec.x1) / 2 - 0.6f, y + 0.85f, (float)rec.z0, "#b9d2fb", Op(gloss: OFFICE_GLASS));
            for (int k = 0; k < 4; k++) g.Sphere(0.2f, (float)rec.x0 + 0.5f + k * 1.0f, y + 0.66f, (float)rec.z0, "#37a24b", 8, 6);
            // a desk with its chair: the person sits at (desk.x, desk.z) facing `heading`; the desk, screen and divider in front
            void DeskAt(OfficeDesk desk, bool divider, int i)
            {
                float h = (float)desk.heading;
                float fx = Mathf.Cos(h), fz = Mathf.Sin(h), rx = -Mathf.Sin(h), rz = Mathf.Cos(h);
                (float x, float z) At(float a, float b) => ((float)desk.x + fx * a + rx * b, (float)desk.z + fz * a + rz * b);
                void Piece(GeoBuilder into, float wF, float hgt, float dR, float a, float b, float yy, string color, bool top = false, float glowing = 0)
                {
                    var p = At(a, b);
                    into.Box(wF, hgt, dR, p.x, yy, p.z, color, Op(ry: -h, top: top ? 1 : 0, glow: glowing));
                }
                Piece(g, 0.72f, 0.04f, 1.5f, 0.62f, 0, y + 0.72f, "#e8d3b0", true);
                foreach (float b in new[] { -0.7f, 0.7f }) Piece(g, 0.66f, 0.7f, 0.04f, 0.62f, b, y + 0.35f, "#9aa5b7");
                Piece(g, 0.06f, 0.3f, 0.06f, 0.84f, 0, y + 0.91f, "#2b2f3a");
                Piece(g, 0.04f, 0.42f, 0.66f, 0.86f, 0, y + 1.24f, "#1d222c");
                Piece(glow, 0.02f, 0.36f, 0.6f, 0.83f, 0, y + 1.24f, i % 2 == 1 ? "#9ec1ff" : "#b9d2fb", glowing: SCREEN_GLOW_OFFICE);
                Piece(g, 0.18f, 0.02f, 0.46f, 0.5f, 0, y + 0.77f, "#3a414f");
                Piece(g, 0.22f, 0.01f, 0.3f, 0.48f, 0.5f, y + 0.765f, "#f4f6fa");
                Piece(g, 0.1f, 0.08f, 0.1f, 0.52f, -0.5f, y + 0.78f, "#e14b3f");
                Piece(g, 0.48f, 0.08f, 0.48f, 0, 0, y + 0.46f, "#2d3a5c");
                Piece(g, 0.08f, 0.5f, 0.46f, -0.26f, 0, y + 0.75f, "#2d3a5c");
                var c = At(0, 0);
                g.Cyl(0.03f, 0.03f, 0.4f, 6, c.x, y + 0.22f, c.z, "#7d879a");
                g.Cyl(0.26f, 0.26f, 0.04f, 10, c.x, y + 0.04f, c.z, "#3a414f");
                if (divider) Piece(g, 0.04f, 1.2f, 1.6f, 1.2f, 0, y + 0.6f, "#b9c6dd");
            }
            int desks = Office.OfficeDesks(level);
            for (int i = 0; i < desks && i < OFFICE_DESKS.Length; i++)
            {
                var d = OFFICE_DESKS[i];
                DeskAt(d, d.room == DeskRoom.pod && d.heading == 0, i);
            }
            // a drawer pedestal at the end of the pod and a printer with a paper tray by the corridor, north of the meeting
            // room's door (both out of the ways the office walks: OfficeDay)
            g.Block(0.42f, 0.62f, 0.5f, 37.55f, y, 16.1f, "#c7ced9", Op(ao: 0.9f));
            float prx = (float)PLACES.printer.x, prz = (float)PLACES.printer.z;
            g.Block(0.6f, 0.9f, 0.5f, prx, y, prz, "#e9edf5", Op(ao: 0.9f));
            g.Box(0.5f, 0.06f, 0.42f, prx, y + 0.93f, prz, "#3a414f");
            g.Box(0.04f, 0.02f, 0.3f, prx - 0.31f, y + 0.82f, prz, "#f4f6fa");
            glow.Box(0.02f, 0.05f, 0.08f, prx - 0.31f, y + 0.72f, prz + 0.15f, "#5fd38d", Op(glow: SERVER_GLOW));
            // two filing cabinets against the people office's south wall, their drawers to the aisle (the accountants file there)
            foreach (float off in new[] { -0.28f, 0.28f })
            {
                float fx = (float)PLACES.filing.x + off, fz = (float)PLACES.filing.z;
                g.Block(0.5f, 1.32f, 0.52f, fx, y, fz, "#9aa5b7", Op(ao: 0.88f));
                for (int k = 0; k < 4; k++)
                {
                    g.Box(0.46f, 0.012f, 0.012f, fx, y + 0.33f + k * 0.32f, fz + 0.265f, "#6b7487");
                    g.Box(0.12f, 0.025f, 0.02f, fx, y + 0.22f + k * 0.32f, fz + 0.27f, "#d9e0ee");
                }
            }
            // the noticeboard on the kitchenette's corridor wall: the rota, the safety notices, a card or two
            {
                float nx = (float)PLACES.notices.x, nz = (float)PLACES.notices.z;
                g.Box(0.03f, 0.74f, 0.9f, nx, y + 1.55f, nz, "#7d5a3a");
                g.Box(0.02f, 0.66f, 0.82f, nx - 0.015f, y + 1.55f, nz, "#c49a6c");
                foreach (var (dz, dy, w, hh, c) in new[] { (-0.24f, 0.08f, 0.26f, 0.36f, "#ffffff"), (0.06f, 0.12f, 0.22f, 0.3f, "#e8f0ff"), (0.29f, 0.05f, 0.18f, 0.22f, "#fff3b0"), (0.08f, -0.2f, 0.3f, 0.16f, "#ffffff"), (-0.27f, -0.21f, 0.16f, 0.16f, "#2f9e44") })
                    g.Box(0.01f, hh, w, nx - 0.03f, y + 1.55f + dy, nz + dz, c);
            }
            // the fire point beside the entrance's corridor: a water and a CO2 extinguisher on their stand, the sign above them
            {
                float fx = (float)PLACES.firePoint.x, fz = (float)PLACES.firePoint.z;
                g.Block(0.22f, 0.04f, 0.5f, fx - 0.08f, y, fz, "#3a414f");
                foreach (var (dz, body) in new[] { (-0.12f, "#d1342f"), (0.12f, "#d1342f") })
                {
                    g.Cyl(0.075f, 0.075f, 0.52f, 10, fx - 0.08f, y + 0.3f, fz + dz, body);
                    g.Box(0.11f, 0.06f, 0.11f, fx - 0.08f, y + 0.6f, fz + dz, dz < 0 ? "#f4f6fa" : "#1d222c");
                }
                g.Box(0.02f, 0.3f, 0.3f, fx + 0.06f, y + 1.35f, fz, "#d1342f");
                g.Box(0.01f, 0.12f, 0.12f, fx + 0.045f, y + 1.35f, fz, "#ffffff");
            }
            // the reception: a counter facing the door, visitor chairs, a plant and the live dashboard on the wall
            {
                const float cx = 36.0f, cz = 19.6f;
                g.Block(2.4f, 1.05f, 0.6f, cx, y, cz, "#2d3a5c", Op(ao: 0.9f));
                g.Box(2.46f, 0.05f, 0.66f, cx, y + 1.075f, cz, "#f4f6fa");
                g.Box(0.6f, 0.04f, 0.9f, cx, y + 0.76f, cz + 0.05f, "#e8d3b0");
                g.Box(0.04f, 0.3f, 0.44f, cx - 0.5f, y + 1.3f, cz - 0.1f, "#1d222c");
                glow.Box(0.02f, 0.26f, 0.4f, cx - 0.47f, y + 1.3f, cz - 0.1f, "#b9d2fb", Op(glow: SCREEN_GLOW_OFFICE));
                g.Box(0.3f, 0.02f, 0.22f, cx + 0.7f, y + 1.11f, cz - 0.12f, "#f4f6fa");
                foreach (float vz in new[] { 20.1f, 21.0f })
                {
                    g.Block(0.46f, 0.44f, 0.46f, x0 + 0.7f, y, vz, "#3864f0");
                    g.Box(0.06f, 0.4f, 0.46f, x0 + 0.5f, y + 0.66f, vz, "#3864f0");
                }
                g.Block(0.6f, 0.4f, 0.5f, x0 + 1.5f, y, 20.55f, "#e8d3b0");
                g.Cyl(0.22f, 0.17f, 0.42f, 10, x0 + 0.6f, y + 0.21f, 18.9f, "#c8473d");
                g.Sphere(0.36f, x0 + 0.6f, y + 0.72f, 18.9f, "#37a24b", 8, 6);
                g.Box(0.05f, 0.8f, 1.4f, x0 + 0.32f, y + 1.9f, 19.6f, "#1d222c");
                glow.Box(0.02f, 0.72f, 1.3f, x0 + 0.355f, y + 1.9f, 19.6f, "#5a7ff0", Op(glow: SCREEN_GLOW_OFFICE));
                g.Box(1.6f, 0.4f, 0.04f, cx, y + 2.0f, (float)rec.z0 + 0.1f, "#2554e8");
            }
            // the kitchenette's counter (a kettle, the coffee machine, a microwave), the fridge and the water cooler, from the
            // first level (the office goes there for a coffee: OfficeDay)
            {
                float kx = (float)kit.x1 - 0.35f, kzm = (float)(kit.z0 + kit.z1) / 2;
                g.Block(0.6f, 0.9f, 2.4f, kx, y, kzm, "#e8d3b0", Op(ao: 0.9f));
                g.Box(0.64f, 0.05f, 2.44f, kx, y + 0.92f, kzm, "#f4f6fa");
                g.Block(0.5f, 0.3f, 0.4f, kx, y + 0.95f, (float)kit.z1 - 0.6f, "#2b2f3a");
                g.Cyl(0.09f, 0.08f, 0.22f, 10, kx, y + 1.06f, (float)kit.z0 + 0.7f, "#e9edf5");
                g.Block(0.34f, 0.44f, 0.38f, kx + 0.05f, y + 0.95f, kzm + 0.15f, "#3a414f");
                g.Box(0.02f, 0.12f, 0.16f, kx - 0.13f, y + 1.25f, kzm + 0.15f, "#1d222c");
                glow.Box(0.01f, 0.03f, 0.03f, kx - 0.145f, y + 1.3f, kzm + 0.2f, "#e14b3f", Op(glow: SERVER_GLOW));
                g.Block(0.6f, 1.8f, 0.65f, (float)kit.x0 + 0.5f, y, (float)kit.z1 - 0.5f, "#f4f6fa", Op(ao: 0.9f));
                g.Cyl(0.18f, 0.2f, 1.0f, 10, (float)kit.x0 + 0.5f, y + 0.5f, (float)kit.z0 + 0.55f, "#e9edf5");
                g.Cyl(0.14f, 0.14f, 0.4f, 10, (float)kit.x0 + 0.5f, y + 1.2f, (float)kit.z0 + 0.55f, "#b9d2fb");
            }
            // the reception (round 7): the certificates the site holds framed on a rail over the glass screen behind the
            // counter, and the trophies the company has won on the counter's end (WorldView.ReceptionWall)
            {
                int bits = officeWall & ((1 << CERTIFICATES.Length) - 1), cups = officeWall >> CERTIFICATES.Length;
                float rz = (float)rec.z0 + 0.06f;
                if (bits != 0)
                {
                    foreach (float px in new[] { (float)rec.x0 + 0.35f, 36.65f }) g.Block(0.05f, 0.65f, 0.05f, px, y + 1.2f, rz, "#7d879a");
                    g.Box(36.65f - (float)rec.x0 - 0.3f, 0.04f, 0.05f, ((float)rec.x0 + 0.35f + 36.65f) / 2, y + 1.83f, rz, "#7d879a");
                    int k = 0;
                    for (int i = 0; i < CERTIFICATES.Length; i++)
                    {
                        if ((bits & 1 << i) == 0) continue;
                        float fx = (float)rec.x0 + 0.75f + k++ * 0.6f;
                        g.Box(0.36f, 0.42f, 0.025f, fx, y + 1.56f, rz, "#c9a24a");
                        g.Box(0.31f, 0.37f, 0.01f, fx, y + 1.56f, rz + 0.016f, "#f8f9fc");
                        g.Box(0.31f, 0.07f, 0.008f, fx, y + 1.7f, rz + 0.022f, CERTIFICATES[i].colour);
                        g.Box(0.2f, 0.012f, 0.006f, fx, y + 1.58f, rz + 0.022f, "#9aa5b7");
                        g.Box(0.16f, 0.012f, 0.006f, fx, y + 1.54f, rz + 0.022f, "#9aa5b7");
                        g.Cyl(0.035f, 0.035f, 0.008f, 10, fx + 0.09f, y + 1.43f, rz + 0.022f, "#d4a531", Op(rx: Mathf.PI / 2));
                    }
                }
                for (int i = 0; i < cups; i++)
                {
                    // a cup on a dark plinth along the counter's east end
                    float tx = 37.0f - i * 0.22f, tz = 19.72f, ty = y + 1.1f;
                    g.Block(0.12f, 0.06f, 0.12f, tx, ty, tz, "#2b2f3a");
                    g.Cyl(0.02f, 0.025f, 0.08f, 8, tx, ty + 0.1f, tz, "#d4a531", Op(gloss: 0.7f));
                    g.Cyl(0.07f, 0.035f, 0.13f, 10, tx, ty + 0.205f, tz, "#d4a531", Op(gloss: 0.7f));
                }
            }
            if (level >= 2)
            {
                // the meeting room: a table, six chairs, a whiteboard and a wall screen
                float mx = (float)(meet.x0 + meet.x1) / 2 + 0.2f, mz = (float)(meet.z0 + meet.z1) / 2;
                g.Box(1.3f, 0.05f, 2.6f, mx, y + 0.74f, mz, "#f4f6fa");
                g.Block(0.14f, 0.72f, 0.14f, mx, y, mz - 0.9f, "#7d879a");
                g.Block(0.14f, 0.72f, 0.14f, mx, y, mz + 0.9f, "#7d879a");
                foreach (int sx in new[] { -1, 1 })
                    foreach (float sz in new[] { -0.85f, 0, 0.85f }) g.Block(0.42f, 0.45f, 0.42f, mx + sx * 1.0f, y, mz + sz, "#3864f0");
                g.Box(0.04f, 1.1f, 2.2f, (float)meet.x1 - 0.06f, y + 1.6f, mz, "#f4f6fa");
                g.Box(0.06f, 0.06f, 2.3f, (float)meet.x1 - 0.07f, y + 1.02f, mz, "#9aa5b7");
                g.Box(1.2f, 0.7f, 0.04f, mx, y + 1.9f, (float)meet.z0 + 0.07f, "#1d222c");
                glow.Box(1.1f, 0.62f, 0.02f, mx, y + 1.9f, (float)meet.z0 + 0.1f, "#5a7ff0", Op(glow: SCREEN_GLOW_OFFICE));
                // the kitchenette's round table and its two stools
                g.Cyl(0.4f, 0.4f, 0.04f, 12, 42.2f, y + 0.74f, 20.2f, "#f4f6fa");
                g.Block(0.1f, 0.72f, 0.1f, 42.2f, y, 20.2f, "#7d879a");
                foreach (float sx in new[] { -0.6f, 0.6f }) g.Block(0.4f, 0.45f, 0.4f, 42.2f + sx, y, 20.2f, "#c8473d");
            }
            if (level >= 3)
            {
                // the manager's office: a cabinet, a visitor's chair, and a screen of the yard on the wall
                g.Block(1.2f, 0.8f, 0.45f, (float)man.x0 + 0.9f, y, (float)man.z0 + 0.5f, "#c7ced9", Op(ao: 0.9f));
                g.Block(0.42f, 0.45f, 0.42f, (float)OFFICE_DESKS[4].x, y, (float)OFFICE_DESKS[4].z + 1.5f, "#3864f0");
                g.Box(1.4f, 0.8f, 0.04f, (float)man.x0 + 2.5f, y + 1.9f, (float)man.z0 + 0.07f, "#1d222c");
                glow.Box(1.3f, 0.72f, 0.02f, (float)man.x0 + 2.5f, y + 1.9f, (float)man.z0 + 0.1f, "#9ec1ff", Op(glow: SCREEN_GLOW_OFFICE));
                g.Cyl(0.22f, 0.17f, 0.42f, 10, (float)man.x1 - 0.5f, y + 0.21f, (float)man.z1 - 0.5f, "#c8473d");
                g.Sphere(0.36f, (float)man.x1 - 0.5f, y + 0.72f, (float)man.z1 - 0.5f, "#37a24b", 8, 6);
                // the IT room: three server racks with their lights on, a cable tray and a spares shelf
                for (int k = 0; k < 3; k++)
                {
                    float rxk = (float)it.x0 + 0.9f + k * 0.9f;
                    g.Block(0.7f, 2.0f, 0.8f, rxk, y, (float)it.z0 + 0.6f, "#1d222c", Op(ao: 0.9f));
                    for (int u = 0; u < 6; u++) glow.Box(0.5f, 0.04f, 0.02f, rxk, y + 0.4f + u * 0.26f, (float)it.z0 + 1.01f, u % 2 == 1 ? "#5fd38d" : "#9ec1ff", Op(glow: SERVER_GLOW));
                }
                g.Box(0.1f, 0.06f, (float)(it.x1 - it.x0) - 1.0f, (float)it.x0 + 0.5f, y + 2.25f, (float)(it.z0 + it.z1) / 2, "#9aa5b7", Op(ry: Mathf.PI / 2));
                g.Block(0.8f, 1.6f, 0.4f, (float)it.x1 - 0.6f, y, (float)it.z1 - 0.4f, "#9aa5b7", Op(ao: 0.9f));
            }
            // ceiling lights: strips under the first floor, over the corridor and the rooms
            foreach (float lz in new[] { 6.4f, 11.3f, 16.2f, 20.2f }) glow.Box(x1 - x0 - 3, 0.04f, 0.3f, (x0 + x1) / 2, upperY - 0.13f, lz, "#f4f6fa", Op(glow: CEILING_GLOW));
            OwnedChild(siteRoot, "Office furniture", g.Build("office furniture"), VertexMaterial());
            var lit = OwnedChild(siteRoot, "Office screens and lights", glow.Build("office glow"), GlowMaterial());
            lit.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>The office block's cutaway each frame: walls facing the camera drop to a sill, the first floor and roof lift away.</summary>
        void UpdateOffice(GameState s, float dt, Vector3 camForward)
        {
            if (officeUpper == null) return;
            // the office block opens up with the warehouse, and when someone at a desk there is selected
            bool atDesk = selection?.kind == EntityKind.staff && s.staff[selection.id]?.post is PostOffice;
            float cut = atDesk ? 1 : cutTarget;
            float k = 1 - Mathf.Exp(-dt * 7);
            float H = (float)OFFICE_BLOCK.height, floorY = (float)OFFICE_BLOCK.floorY;
            float cxv = camForward.x, czv = -camForward.z;
            foreach (var w in officeSides)
            {
                float nx = w.side == OfficeSideId.E ? 1 : w.side == OfficeSideId.W ? -1 : 0;
                float nz = w.side == OfficeSideId.S ? 1 : w.side == OfficeSideId.N ? -1 : 0;
                bool facing = -(nx * cxv + nz * czv) > 0.18f;
                float t = facing ? cut : 0;
                w.cut += (t - w.cut) * k;
                if (Mathf.Abs(t - w.cut) < 0.002f) w.cut = t;
                // scaled about the ground: the sill is a metre above the floor
                w.solid.localScale = new Vector3(1, 1 - (1 - (floorY + 1.0f) / (H + floorY)) * w.cut, 1);
                bool show = w.cut < 0.35f;
                if (w.details.gameObject.activeSelf != show) w.details.gameObject.SetActive(show);
            }
            officeUpperCut += (cut - officeUpperCut) * k;
            if (Mathf.Abs(cut - officeUpperCut) < 0.002f) officeUpperCut = cut;
            officeUpper.gameObject.SetActive(officeUpperCut < 0.985f);
            officeUpper.localPosition = new Vector3(0, officeUpperCut * 6, 0);
        }
    }
}
