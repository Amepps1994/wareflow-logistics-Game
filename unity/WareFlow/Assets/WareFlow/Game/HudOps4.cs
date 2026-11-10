using System;
using System.Linq;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Systems;

namespace WareFlow.Game
{
    /// <summary>
    /// The batch pictures' steps for the realistic operations pass (HudShotHooks "ops:…"; Editor/HudShot): the game runs on
    /// until the routine is under way, then the thing doing it is selected, so its panel says what is being done.
    /// "ops:securing" (a truck being locked onto its door), "ops:release" (one being let go, a loaded order first),
    /// "ops:check" (a forklift on its pre-use check), "ops:break" (someone on their rest break), "ops:parked" (a forklift
    /// parked for its operator's break), "ops:frozen" (a stored pallet taken out as frozen goods for the picture: the
    /// pallet's clock is real, its product is set for the shot). What came of each to the log.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Run the game on a tick at a time (at most `limit`) until `found` names something; null if nothing came.</summary>
        string ShotUntil(Func<GameState, string> found, int limit = 60000)
        {
            for (int i = 0; i < limit; i++)
            {
                var hit = found(runner.Net.Active.state);
                if (hit != null) return hit;
                runner.FastForward(1);
            }
            return null;
        }

        void ShotOps4(string arg)
        {
            var s0 = runner.Net.Active.state;
            string id = null;
            var kind = EntityKind.truck;
            switch (arg)
            {
                case "securing":
                    id = ShotUntil(s => s.trucks.Values.FirstOrDefault(t => DockLock.Securing(s, t) && s.time - t.dockedAt > 1.5)?.id);
                    break;
                case "release":
                    id = ShotUntil(s => s.trucks.Values.FirstOrDefault(t => t.releaseAt != null && t.direction == TruckDirection.outbound && s.time + 6 < t.releaseAt.Value)?.id);
                    break;
                case "check":
                    kind = EntityKind.forklift;
                    id = ShotUntil(s => s.forklifts.Values.FirstOrDefault(f => PreUseCheck.Checking(s, f) && f.checkUntil.Value - s.time > 12)?.id);
                    break;
                case "break":
                    kind = EntityKind.staff;
                    id = ShotUntil(s => s.staff?.Values.FirstOrDefault(m => StaffSystem.OnBreak(s, m) && m.status == StaffStatus.idle)?.id);
                    break;
                case "parked":
                    kind = EntityKind.forklift;
                    id = ShotUntil(s => s.forklifts.Values.FirstOrDefault(f => StaffSystem.OnBreakFrom(s, f) != null)?.id);
                    break;
                case "frozen":
                {
                    kind = EntityKind.pallet;
                    var L = Sim.Layout.Site.GetLayout(s0);
                    var p = s0.pallets.Values.FirstOrDefault(x => x.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.stage && string.IsNullOrEmpty(x.taskId))
                        ?? s0.pallets.Values.FirstOrDefault(x => x.loc is PalletInSlot ps && L.slots[ps.slotId]?.kind == SlotKind.rack && string.IsNullOrEmpty(x.taskId) && string.IsNullOrEmpty(x.shipmentId));
                    if (p != null)
                    {
                        p.sku = "PEA-F";
                        p.warmSince = s0.time - 18 * Sim.Config.Balance.SIM_SECONDS_PER_GAME_MINUTE;
                        id = p.id;
                    }
                    break;
                }
            }
            if (id != null) Select(new EntityRef(kind, id));
            Debug.Log($"WareFlow HUD shot: ops:{arg} -> {id ?? "nothing came"} at {Format.ClockString(runner.Net.Active.state.time)}");
        }
    }
}
