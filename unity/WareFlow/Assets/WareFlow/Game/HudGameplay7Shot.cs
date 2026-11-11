using System.Linq;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Game
{
    /// <summary>
    /// The batch pictures' steps for round 7's gameplay feature enhancements (HudShotHooks "g7:…"; Editor/HudShot). The state
    /// each picture needs is set up directly, as a picture of a later moment: "g7:atrisk" (an outbound order at the site
    /// moved to twenty minutes before its leave-by time, its panel open), "g7:agree" (that order's customer agreeing an hour
    /// more), "g7:backorders" (back orders on for the first client), "g7:backorder" (an order leaving short with its back
    /// order booked, the back order's panel open), "g7:express" (the last door that loads orders kept for express, its panel
    /// open), "g7:role:goodsOut" (the first forklift's role, its panel open), "g7:noside" (every forklift on goods in with
    /// orders waiting), "g7:levels" (reorder levels on the first products, one below its level), "g7:cash:N". What came of
    /// each goes to the log.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>The order the "atrisk" step chose, for the steps after it.</summary>
        string shot7Order;

        void ShotGameplay7(string arg)
        {
            var net = runner.Net;
            var s = net.Active.state;
            var cmd = runner.Commands;
            var a = (arg ?? "").Split(':');
            string step = a.Length > 0 ? a[0] : "", x = a.Length > 1 ? a[1] : "";
            string what = "nothing";
            double MIN = SIM_SECONDS_PER_GAME_MINUTE;
            Shipment AtSite() => s.shipments.Values.Where(sh => Promises.Applies(s, sh) && sh.agreed == null && sh.priority != Priority.rush && !string.IsNullOrEmpty(sh.truckId) && s.trucks[sh.truckId] != null)
                .OrderByDescending(sh => s.trucks[sh.truckId].checkedIn ? 1 : 0).ThenBy(sh => sh.deadline).FirstOrDefault();
            switch (step)
            {
                case "cash":
                    if (double.TryParse(x, out var cash)) s.economy.cash = cash;
                    net.Spread(s);
                    what = Format.FmtMoney(s.economy.cash);
                    break;
                case "atrisk":
                {
                    var sh = AtSite();
                    if (sh == null) break;
                    var t = s.trucks[sh.truckId];
                    double want = s.time + 20 * MIN + sh.transitTime + EXIT_ALLOWANCE;
                    t.deadline += want - sh.deadline;
                    sh.deadline = want;
                    shot7Order = sh.id;
                    Select(new EntityRef(EntityKind.shipment, sh.id));
                    what = $"{sh.id} for {sh.customer}, leave by {Format.ClockString(Helpers.LeaveBy(sh))}";
                    break;
                }
                case "agree":
                {
                    string id = shot7Order ?? AtSite()?.id;
                    if (id == null) break;
                    var r = cmd.AgreeLaterTime(id, x.Length > 0 && int.TryParse(x, out var m) ? m : 60);
                    Select(new EntityRef(EntityKind.shipment, id));
                    what = r.message;
                    break;
                }
                case "backorders":
                {
                    var c = s.contracts.active.Values.FirstOrDefault(k => k.status == ContractStatus.active);
                    if (c == null) break;
                    what = cmd.SetBackOrders(c.id, true).message;
                    ShowTab(HudTab.contracts);
                    break;
                }
                case "backorder":
                {
                    // an order of a client with back orders leaving with a pallet aboard of its lines: the rest follows
                    bool Fits(Shipment o) => Promises.Applies(s, o) && !string.IsNullOrEmpty(o.contractId) && o.totalPallets >= 2 && o.agreed == null && o.backOrder == null && o.backOrderOf == null && s.trucks[o.truckId] != null;
                    // one part loaded if there is one: it leaves with what is aboard
                    var sh = s.shipments.Values.FirstOrDefault(o => Fits(o) && s.trucks[o.truckId].cargo.Count > 0) ?? s.shipments.Values.FirstOrDefault(Fits);
                    if (sh == null) break;
                    var c = s.contracts.active[sh.contractId];
                    if (c != null) cmd.SetBackOrders(c.id, true);
                    var t = s.trucks[sh.truckId];
                    var ctx = SimContext.Make(s, net.Active.effects, TICK);
                    BackOrders.OnDeparture(ctx, sh, t);
                    if (sh.backOrder == null) break;
                    Select(new EntityRef(EntityKind.shipment, sh.backOrder));
                    what = $"{sh.id} short, back order {sh.backOrder}";
                    break;
                }
                case "express":
                {
                    var d = s.docks.Values.Where(ExpressDoor.Eligible).OrderBy(k => k.number).LastOrDefault();
                    if (d == null) break;
                    what = cmd.SetExpressDoor(d.id, true).message;
                    Select(new EntityRef(EntityKind.dock, d.id));
                    break;
                }
                case "role":
                {
                    var f = s.forklifts.Values.FirstOrDefault();
                    if (f == null || !System.Enum.TryParse<ForkliftRole>(x, out var role)) break;
                    what = cmd.SetForkliftRole(f.id, role).message;
                    Select(new EntityRef(EntityKind.forklift, f.id));
                    break;
                }
                case "noside":
                {
                    foreach (var f in s.forklifts.Values) cmd.SetForkliftRole(f.id, ForkliftRole.goodsIn);
                    what = $"{ForkliftRoles.Unserved(s, true)} goods-out jobs with no forklift";
                    ShowTab(HudTab.overview);
                    break;
                }
                case "levels":
                {
                    var skus = s.activeSkus.Take(3).ToList();
                    int[] levels = { 4, 8, 2 };
                    for (int i = 0; i < skus.Count; i++) cmd.SetReorderLevel(skus[i], levels[i]);
                    ShowTab(HudTab.stock);
                    what = string.Join(", ", skus.Select(k => $"{k} {ReorderLevels.LevelOf(s, k)}"));
                    break;
                }
            }
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: g7:{arg} -> {what}");
        }
    }
}
