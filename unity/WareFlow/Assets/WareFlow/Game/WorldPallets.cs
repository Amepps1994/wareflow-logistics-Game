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
    /// or the rack's depth.
    /// </summary>
    public sealed partial class WorldView
    {
        sealed class PalletView
        {
            public Transform root, load;
            public MeshRenderer loadRenderer;
            public string key;
        }

        readonly Dictionary<string, PalletView> palletViews = new Dictionary<string, PalletView>();
        static readonly Dictionary<string, Material> tints = new Dictionary<string, Material>();

        /// <summary>The vertex-colour material tinted (a product's colour, the white of a cage), one per colour.</summary>
        static Material Tinted(string hex)
        {
            if (tints.TryGetValue(hex, out var m) && m != null) return m;
            m = new Material(VertexMaterial()) { name = $"WareFlow tint {hex}" };
            m.SetColor("_BaseColor", Palette.Hex(hex));
            tints[hex] = m;
            return m;
        }

        static readonly Color DAMAGED = Palette.Hex("#e86a5c");

        static string LoadColour(Pallet p, Product pr)
        {
            var c = CargoModels.OwnColour(pr.style) ? Color.white : Palette.Hex(Products.SKU_COLORS.TryGetValue(p.sku, out var hex) ? hex : "#d6a96d");
            if (p.damaged) c = Color.Lerp(c, DAMAGED, 0.55f);
            return "#" + ColorUtility.ToHtmlStringRGB(c).ToLowerInvariant();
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
                var wp = aboard.HasValue ? default : Helpers.PalletWorldPos(s, L, p, alpha);
                if (!aboard.HasValue && !wp.visible) continue;
                var pr = Products.Product(p.sku);
                seen.Add(p.id);
                bool cage = CargoModels.IsCage(pr.style);
                var look = CargoModels.LoadOf(pr.style, p.variant, cage ? 1 : p.units / pr.unitsPerPallet);
                string colour = LoadColour(p, pr);
                string key = $"{pr.style}:{look.look}:{look.pieces}:{colour}";
                if (!palletViews.TryGetValue(p.id, out var v))
                {
                    v = new PalletView();
                    v.root = new GameObject(p.id).transform;
                    v.root.SetParent(dynamicRoot, false);
                    if (!cage) MeshChild(v.root, "pallet", CargoModels.PalletMesh(), VertexMaterial());
                    v.load = MeshChild(v.root, "load", CargoModels.LoadMesh(pr.style, look.look, look.pieces), Tinted(colour));
                    v.loadRenderer = v.load.GetComponent<MeshRenderer>();
                    v.key = key;
                    palletViews[p.id] = v;
                }
                else if (v.key != key)
                {
                    v.load.GetComponent<MeshFilter>().sharedMesh = CargoModels.LoadMesh(pr.style, look.look, look.pieces);
                    v.loadRenderer.sharedMaterial = Tinted(colour);
                    v.key = key;
                }
                v.load.localScale = new Vector3(1, look.squash, 1);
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
