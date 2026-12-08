using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The round 8 challenges' own set-up (Config/Challenges: spot, fill): spot work switched on, and the general racks
    /// filled with the running clients' stock, as a promotion's stocking-up would leave them. Which positions fill and with
    /// which product is hashed from the seed and the position's id (never the game's random stream), so a seed always
    /// starts the same.
    /// </summary>
    public static class ChallengeFeatures8
    {
        /// <summary>Set up what a round 8 challenge starts with (after ChallengeSystem.Create has made the site and its run).</summary>
        public static void Prepare(GameState s, ChallengeDef d)
        {
            if (d.spot) SpotWork.Set(s, true);
            if (d.fill != null) Fill(s, d.fill.Value);
        }

        /// <summary>Fill empty general rack positions with pallets of the running clients' goods until `share` of them are taken.</summary>
        public static void Fill(GameState s, double share)
        {
            var L = Layout.Site.GetLayout(s);
            var skus = new List<string>();
            foreach (var sku in s.activeSkus) if (OverflowStore.Storable(sku) && Products.Product(sku).storage == StorageType.general) skus.Add(sku);
            if (skus.Count == 0) return;
            var general = new List<string>();
            int taken = 0;
            foreach (var id in L.rackSlotIds)
            {
                if (L.slots[id].zone != SlotZone.general) continue;
                general.Add(id);
                if (!Helpers.SlotFree(s, id)) taken++;
            }
            int want = (int)System.Math.Ceiling(general.Count * share);
            int saved = s.rng;
            var made = new List<Pallet>();
            foreach (var id in general)
            {
                if (taken >= want) break;
                if (!Helpers.SlotFree(s, id)) continue;
                string sku = skus[System.Math.Min(skus.Count - 1, (int)System.Math.Floor(Roll(s.seed, id, 1) * skus.Count))];
                var p = Factories.CreatePallet(s, sku, new PalletInSlot(id));
                // in a day or two ago, so the oldest stock is what goes first
                p.receivedAt = s.time - Roll(s.seed, id, 2) * 2 * Balance.DAY_SIM_SECONDS;
                s.slots[id].palletId = p.id;
                made.Add(p);
                taken++;
            }
            s.rng = saved;
            foreach (var p in made) p.variant = Roll(s.seed, p.id, 3);
        }

        static double Roll(int seed, string id, int salt)
        {
            unchecked
            {
                int h = seed ^ 0x6c62272e;
                foreach (char ch in id ?? "") h = h * 31 + ch;
                return WarningSystem.Roll(h, 88, salt);
            }
        }
    }
}
