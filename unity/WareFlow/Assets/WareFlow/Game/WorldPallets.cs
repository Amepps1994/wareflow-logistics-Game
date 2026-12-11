using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;

namespace WareFlow.Game
{
    /// <summary>
    /// The pallets in the world (the original `render/layers/pallets.ts`): each a wooden pallet with its load in its
    /// style and look (CargoModels), tinted with its product's colour (reddened when damaged), as much of it as the pallet
    /// still holds; mail and parcels in roll cages of their own. Placed where the simulation has them, across the forks
    /// or the rack's depth, with a soft shade under it on whatever it stands on.
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class PalletView
        {
            public Transform root, load;
            /// <summary>The soft shade on what it stands on (hidden while it rides on the forks).</summary>
            public Transform shade;
            public MeshRenderer loadRenderer;
            /// <summary>What its load is drawn as: the style, the look, how many pieces show and the tint.</summary>
            public LoadStyle style;
            public int look, pieces;
            public string colour;
            /// <summary>
            /// The slot place it was last drawn standing in (the pallet's own PalletInSlot, which the simulation replaces
            /// whenever it moves), with the units and damage it was drawn with: while all three hold, nothing about it can
            /// have changed and its frame is skipped (audit 2.10: a busy site's hundreds of stored pallets were looked up and
            /// had their transforms written every frame).
            /// </summary>
            public object restLoc;
            /// <summary>The layout it was placed from (a slot's place is the layout's).</summary>
            public object restLayout;
            public double restUnits;
            public bool restDamaged;
        }

        readonly Dictionary<string, PalletView> palletViews = new Dictionary<string, PalletView>();
        static readonly Dictionary<string, Material> tints = new Dictionary<string, Material>();
        static Mesh palletShadeMesh;
        static Material palletShadeMat;

        /// <summary>
        /// The soft shade right under a pallet (the original's `palletShadow` texture on a 1.74 by 1.6 m plane): the
        /// pallet's 1.2 by 1.0 m footprint at full strength, blurred over the canvas's 6 px (8 cm across, 7.5 along) to
        /// nothing a little past it. A grid whose every point takes the fade across times the fade along, as a blurred
        /// rectangle's do (a Gaussian's share at -2.5, -1, 0, 1 and 2.5 of its spread from the edge).
        /// </summary>
        static Mesh PalletShadeMesh()
        {
            if (palletShadeMesh != null) return palletShadeMesh;
            // the canvas's rectangle (88 by 80 of its 128 px) and blur (6 px) on the plane
            float hx = 88f / 128 * 1.74f / 2, sx = 6f / 128 * 1.74f;
            float hz = 80f / 128 * 1.6f / 2, sz = 6f / 128 * 1.6f;
            float[] steps = { 2.5f, 1, 0, -1, -2.5f };
            float[] fades = { 0, 0.159f, 0.5f, 0.841f, 1 };
            var xs = new List<(float at, float a)>();
            var zs = new List<(float at, float a)>();
            for (int k = 0; k < steps.Length; k++)
            {
                xs.Add((-(hx + steps[k] * sx), fades[k]));
                zs.Add((-(hz + steps[k] * sz), fades[k]));
            }
            for (int k = steps.Length - 1; k >= 0; k--)
            {
                xs.Add((hx + steps[k] * sx, fades[k]));
                zs.Add((hz + steps[k] * sz, fades[k]));
            }
            var v = new List<Vector3>();
            var c = new List<Color>();
            var tris = new List<int>();
            foreach (var (z, az) in zs)
                foreach (var (x, ax) in xs)
                {
                    v.Add(new Vector3(x, 0, z));
                    c.Add(new Color(1, 1, 1, ax * az));
                }
            int n = xs.Count;
            for (int j = 0; j + 1 < zs.Count; j++)
                for (int i = 0; i + 1 < n; i++)
                {
                    int a = j * n + i, b = a + 1, d = a + n, e = d + 1;
                    tris.AddRange(new[] { a, d, b, b, d, e });
                }
            palletShadeMesh = new Mesh { name = "Pallet shade" };
            palletShadeMesh.SetVertices(v);
            palletShadeMesh.SetColors(c);
            palletShadeMesh.SetTriangles(tris, 0);
            palletShadeMesh.RecalculateBounds();
            return palletShadeMesh;
        }

        /// <summary>
        /// The shade's colour and strength: the canvas's rgba(20, 22, 26, 0.5), whose colour the original took as linear
        /// (the texture has no colour space), so here the sRGB hex of those linear values. After the floor and its paint.
        /// </summary>
        static Material PalletShadeMaterial() => palletShadeMat != null ? palletShadeMat : palletShadeMat = Overlay("#4f535a", 0.5f, 2);

        /// <summary>The vertex-colour material tinted (a product's colour, the white of a cage), one per colour.</summary>
        static Material Tinted(string hex)
        {
            if (tints.TryGetValue(hex, out var m) && m != null) return m;
            m = new Material(VertexMaterial()) { name = $"WareFlow tint {hex}" };
            m.SetColor("_BaseColor", Palette.Hex(hex));
            // wet in the rain but only a dusting of snow, so a load's colour (and a damaged one's red) still shows
            m.SetFloat("_Weather", 0.5f);
            tints[hex] = m;
            return m;
        }

        static readonly Color DAMAGED = Palette.Hex("#e86a5c");

        /// <summary>The tints worked out so far, by the product's colour (null: a load in its own colours, white) and damage.</summary>
        static readonly Dictionary<(string hex, bool damaged), string> loadColours = new Dictionary<(string, bool), string>();

        static string LoadColour(Pallet p, Product pr)
        {
            string hex = CargoModels.OwnColour(pr.style) ? null : Products.SKU_COLORS.TryGetValue(p.sku, out var h) ? h : "#d6a96d";
            // the same few colours over and over, every frame: each worked out once
            if (loadColours.TryGetValue((hex, p.damaged), out var known)) return known;
            var c = hex == null ? Color.white : Palette.Hex(hex);
            if (p.damaged) c = Color.Lerp(c, DAMAGED, 0.55f);
            return loadColours[(hex, p.damaged)] = "#" + ColorUtility.ToHtmlStringRGB(c).ToLowerInvariant();
        }

        struct CargoSpot
        {
            public float x, y, z, heading, along;
        }

        /// <summary>
        /// Where a pallet aboard a truck stands in its load space (the original's `truckCargoSpot`), while its doors are
        /// open at a dock: two abreast from the front wall back, in loading order (an inbound truck's last-loaded pallet
        /// nearest the doors), spaced to fill the box, each shortened along its length when the rows are tighter than a
        /// pallet. Null when the truck is shut or on the move (the box hides its load then).
        /// </summary>
        static CargoSpot? TruckCargoSpot(Truck t, string palletId, float alpha)
        {
            if (!(t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting) || t.doors <= 0.01 || t.pts.Count < 2) return null;
            int i = t.cargo.IndexOf(palletId);
            if (i < 0) return null;
            int n = t.cargo.Count;
            int slot = t.direction == TruckDirection.inbound ? n - 1 - i : i;
            var ls = VehicleModels.LoadSpaceOf(t.kind);
            bool semi = t.kind == TruckKind.semi && t.pts.Count >= 3;
            var o = Pt(t.pts, t.prevPts, semi ? 1 : 0, alpha);
            var behind = Pt(t.pts, t.prevPts, semi ? 2 : 1, alpha);
            float h = Mathf.Atan2(o.y - behind.y, o.x - behind.x);
            int rows = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(t.capacity, n) / 2f));
            float room = ls.front - 0.08f - (ls.rear + 0.14f);
            float spacing = Mathf.Min(1.24f, room / rows);
            float along = ls.front - 0.08f - (slot / 2 + 0.5f) * spacing;
            float across = (slot % 2 == 1 ? 1 : -1) * 0.53f;
            float c = Mathf.Cos(h), sn = Mathf.Sin(h);
            return new CargoSpot { x = o.x + along * c - across * sn, y = ls.bed + 0.006f, z = o.y + along * sn + across * c, heading = h, along = Mathf.Min(1, (spacing - 0.04f) / 1.2f) };
        }

        void SyncPalletModels(GameState s, SiteLayout L, float alpha)
        {
            seen.Clear();
            foreach (var p in s.pallets.ValuesInPlace)
            {
                // aboard a truck standing open at its dock it shows in the load space; otherwise the box hides it
                CargoSpot? aboard = null;
                if (p.loc is PalletOnTruck pt)
                {
                    if (!(s.trucks[pt.truckId] is Truck truck) || !((aboard = TruckCargoSpot(truck, p.id, alpha)).HasValue)) continue;
                }
                // still sliding down its chute into the cage (the hub's chute bank draws it)
                if (hubHidden.Contains(p.id)) continue;
                // standing where it stood last frame, as it was: drawn already
                if (p.loc is PalletInSlot && palletViews.TryGetValue(p.id, out var rest) && ReferenceEquals(rest.restLoc, p.loc) && ReferenceEquals(rest.restLayout, L) && rest.restUnits == p.units && rest.restDamaged == p.damaged)
                {
                    seen.Add(p.id);
                    continue;
                }
                var wp = aboard.HasValue ? default : Helpers.PalletWorldPos(s, L, p, alpha);
                if (!aboard.HasValue && !wp.visible) continue;
                var pr = Products.Product(p.sku);
                seen.Add(p.id);
                bool cage = CargoModels.IsCage(pr.style);
                var look = CargoModels.LoadOf(pr.style, p.variant, cage ? 1 : p.units / pr.unitsPerPallet);
                string colour = LoadColour(p, pr);
                if (!palletViews.TryGetValue(p.id, out var v))
                {
                    v = new PalletView();
                    v.root = new GameObject(p.id).transform;
                    v.root.SetParent(dynamicRoot, false);
                    if (!cage) MeshChild(v.root, "pallet", CargoModels.PalletMesh(), VertexMaterial());
                    v.load = MeshChild(v.root, "load", CargoModels.LoadMesh(pr.style, look.look, look.pieces), Tinted(colour));
                    v.loadRenderer = v.load.GetComponent<MeshRenderer>();
                    // its shade a centimetre over what it stands on, under its bottom boards
                    v.shade = Child(v.root, "shade", PalletShadeMesh(), PalletShadeMaterial());
                    v.shade.localPosition = new Vector3(0, 0.01f, 0);
                    (v.style, v.look, v.pieces, v.colour) = (pr.style, look.look, look.pieces, colour);
                    palletViews[p.id] = v;
                }
                else if (v.style != pr.style || v.look != look.look || v.pieces != look.pieces || v.colour != colour)
                {
                    v.load.GetComponent<MeshFilter>().sharedMesh = CargoModels.LoadMesh(pr.style, look.look, look.pieces);
                    v.loadRenderer.sharedMaterial = Tinted(colour);
                    (v.style, v.look, v.pieces, v.colour) = (pr.style, look.look, look.pieces, colour);
                }
                v.load.localScale = new Vector3(1, look.squash, 1);
                // shaded standing on the floor, a rack's deck or a trailer's floor; not on the forks
                bool shaded = !(p.loc is PalletOnForklift);
                if (v.shade.gameObject.activeSelf != shaded) v.shade.gameObject.SetActive(shaded);
                if (aboard is CargoSpot cs)
                {
                    // along the truck's length, a touch of jitter, shortened to its row
                    v.root.localPosition = W(cs.x, cs.y, cs.z);
                    v.root.localRotation = Quaternion.Euler(0, (float)((cs.heading - (p.variant - 0.5) * 0.03) * Mathf.Rad2Deg), 0);
                    v.root.localScale = new Vector3(cs.along, 1, 1);
                    continue;
                }
                if (v.root.localScale.x != 1) v.root.localScale = Vector3.one;
                // pallets sit across the forks and the rack's depth: turned a quarter from the heading, with a little
                // jitter from the pallet's own variation seed
                double yaw = wp.heading + System.Math.PI / 2 - (p.variant - 0.5) * 0.06;
                var at = new Vector3((float)wp.x, (float)wp.y, (float)-wp.z);
                var turn = Quaternion.Euler(0, (float)(yaw * Mathf.Rad2Deg), 0);
                // on the forks it tilts back with the mast, about the same pivot, so it never leaves them
                if (p.loc is PalletOnForklift pf && mastTilt.TryGetValue(pf.forkliftId, out var mt) && mt.a != 0 && s.forklifts[pf.forkliftId] is Forklift fk)
                {
                    float fx = (float)(fk.prevX + (fk.x - fk.prevX) * alpha), fz = (float)(fk.prevZ + (fk.z - fk.prevZ) * alpha);
                    float fh = (float)(fk.prevHeading + MathUtil.WrapAngle(fk.heading - fk.prevHeading) * alpha);
                    float c = Mathf.Cos(fh), sn = Mathf.Sin(fh);
                    float dx = (float)wp.x - fx, dz = (float)wp.z - fz;
                    float along = dx * c + dz * sn, lat = -dx * sn + dz * c;
                    var (a2, u2) = TiltedForkPoint(along, (float)wp.y - (float)Sim.Layout.Site.FLOOR_Y, mt.a);
                    at = W(fx + c * a2 - sn * lat, Sim.Layout.Site.FLOOR_Y + u2, fz + sn * a2 + c * lat);
                    var h = Heading(fh);
                    turn = h * Quaternion.Euler(0, 0, mt.a * Mathf.Rad2Deg) * Quaternion.Inverse(h) * turn;
                }
                v.root.localPosition = at;
                v.root.localRotation = turn;
                v.restLoc = p.loc is PalletInSlot ? p.loc : null;
                v.restLayout = L;
                v.restUnits = p.units;
                v.restDamaged = p.damaged;
            }
            List<string> gone = null;
            foreach (var kv in palletViews) if (!seen.Contains(kv.Key)) (gone ??= new List<string>()).Add(kv.Key);
            if (gone != null)
                foreach (var id in gone)
                {
                    Drop(palletViews[id].root);
                    palletViews.Remove(id);
                }
        }
    }
}
