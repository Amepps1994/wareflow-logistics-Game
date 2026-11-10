using System;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.KeyAccounts;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// Key accounts (Config.KeyAccounts): the clients whose work the forklifts take first at the same urgency
    /// (TaskSystem.EffectivePriority reads KeyBoost). Naming one is the player's choice, kept on the contract; a site
    /// with none dispatches exactly as before.
    /// </summary>
    public static class KeyAccountSystem
    {
        /// <summary>Key accounts this site may name: KEY.base, one more per account manager in the office, up to KEY.max.</summary>
        public static int Slots(GameState s)
        {
            int managers = s.staffing?.office != null && s.staffing.office.TryGetValue(OfficeRole.sales, out var n) ? n : 0;
            return Math.Min(KEY.max, KEY.@base + KEY.perAccountManager * managers);
        }

        public static int Named(GameState s)
        {
            int n = 0;
            foreach (var c in s.contracts.active.ValuesInPlace) if (c.status == ContractStatus.active && c.key == true) n++;
            return n;
        }

        /// <summary>What a shipment's jobs gain in dispatch: KEY.boost for a key account's, nothing otherwise.</summary>
        public static double KeyBoost(GameState s, Shipment sh)
        {
            if (sh == null || string.IsNullOrEmpty(sh.contractId)) return 0;
            var c = s.contracts.active[sh.contractId];
            return c != null && c.key == true && c.status == ContractStatus.active ? KEY.boost : 0;
        }

        /// <summary>Name a client a key account, or stop: within the site's slots.</summary>
        public static ServiceResult SetKey(SimContext ctx, string contractId, bool on)
        {
            var s = ctx.s;
            var c = s.contracts.active[contractId ?? ""];
            if (c == null || c.status != ContractStatus.active) return new ServiceResult { ok = false, message = "That contract has ended." };
            if ((c.key == true) == on) return new ServiceResult { ok = false, message = on ? $"{c.client} is a key account already." : $"{c.client} is not a key account." };
            if (on && Named(s) >= Slots(s))
                return new ServiceResult { ok = false, message = $"{Format.Plural(Slots(s), "key account")} at most here{(Slots(s) < KEY.max ? ": each account manager in the office (Staff tab) adds one" : "")}. Drop one first." };
            c.key = on ? true : (bool?)null;
            return new ServiceResult
            {
                ok = true,
                message = on ? $"{c.client} is a key account: its picks, loads and unloads go ahead of other clients' work." : $"{c.client} is back in line with the other clients.",
            };
        }
    }
}
