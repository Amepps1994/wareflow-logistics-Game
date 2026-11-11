using System.Collections.Generic;
using WareFlow.Sim.Config;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The round 7 challenges' own set-up (Config/Challenges: express, stock): every running client's share of express
    /// orders, and storage part empty, as a stock take that found pallets missing would leave it. Which pallets go is hashed
    /// from the seed and the pallet's id (never the game's random stream), so a seed always starts the same.
    /// </summary>
    public static class ChallengeFeatures7
    {
        /// <summary>Set up what a round 7 challenge starts with (after ChallengeSystem.Create has made the site and its run).</summary>
        public static void Prepare(GameState s, ChallengeDef d)
        {
            if (d.express != null)
                foreach (var c in s.contracts.active.Values)
                {
                    // a term's own copy, so no other record that shares it changes
                    c.terms = c.terms.Copy();
                    c.terms.expressShare = d.express.Value;
                }
            if (d.stock != null) Thin(s, d.stock.Value);
        }

        /// <summary>Leave about `share` of the free pallets in storage (not reserved for an order nor moving): the rest are gone.</summary>
        public static void Thin(GameState s, double share)
        {
            var L = Layout.Site.GetLayout(s);
            var gone = new List<Pallet>();
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (!(p.loc is PalletInSlot ps) || L.slots[ps.slotId]?.kind != SlotKind.rack) continue;
                if (!string.IsNullOrEmpty(p.shipmentId) || !string.IsNullOrEmpty(p.taskId)) continue;
                if (Roll(s.seed, p.id) >= share) gone.Add(p);
            }
            foreach (var p in gone)
            {
                var slot = s.slots[((PalletInSlot)p.loc).slotId];
                if (slot != null && slot.palletId == p.id) slot.palletId = null;
                s.pallets.Remove(p.id);
            }
        }

        static double Roll(int seed, string id)
        {
            unchecked
            {
                int h = seed;
                foreach (char ch in id ?? "") h = h * 31 + ch;
                return WarningSystem.Roll(h, 77, 7);
            }
        }
    }
}
