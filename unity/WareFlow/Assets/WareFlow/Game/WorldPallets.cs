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

        void SyncPalletModels(GameState s, SiteLayout L, float alpha)
        {
            seen.Clear();
            foreach (var p in s.pallets.ValuesInPlace)
            {
                // aboard a truck the box hides it (the load space through an open rear comes later)
                if (p.loc is PalletOnTruck) continue;
                // still sliding down its chute into the cage (the hub's chute bank draws it)
                if (hubHidden.Contains(p.id)) continue;
                var wp = Helpers.PalletWorldPos(s, L, p, alpha);
                if (!wp.visible) continue;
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
                // pallets sit across the forks and the rack's depth: turned a quarter from the heading, with a little
                // jitter from the pallet's own variation seed
                double yaw = wp.heading + System.Math.PI / 2 - (p.variant - 0.5) * 0.06;
                v.root.localPosition = new Vector3((float)wp.x, (float)wp.y, (float)-wp.z);
                v.root.localRotation = Quaternion.Euler(0, (float)(yaw * Mathf.Rad2Deg), 0);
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
