using System.Linq;
using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Game
{
    /// <summary>
    /// The batch pictures' steps for round 8's gameplay feature enhancements (HudShotHooks "g8:…"; Editor/HudShot). The state
    /// each picture needs is set up directly, as a picture of a later moment: "g8:spot" (spot work on, the Contracts tab),
    /// "g8:offer:urgent|addOn|through|storage" (an offer of that kind put on the board now), "g8:take" (the newest offer taken,
    /// its first shipment's panel open), "g8:fill:0.93" (the general racks filled to that share with the clients' stock),
    /// "g8:send" (eight free pallets of the product with the most free sent to the overflow store), "g8:arrive" (the send got
    /// there: its pallets in the store), "g8:auto" (the automatic call-back on), "g8:stock" (the Stock tab), "g8:trip" (the
    /// latest overflow trip's panel open), "g8:challenge:id" (the challenge's set-up on the site on screen). What came of each
    /// goes to the log.
    /// </summary>
    public sealed partial class Hud
    {
        void ShotGameplay8(string arg)
        {
            var net = runner.Net;
            var sim = net.Active;
            var s = sim.state;
            var cmd = runner.Commands;
            var a = (arg ?? "").Split(':');
            string step = a.Length > 0 ? a[0] : "", x = a.Length > 1 ? a[1] : "";
            string what = "nothing";
            var ctx = SimContext.Make(s, sim.effects, TICK);
            switch (step)
            {
                case "spot":
                    what = cmd.SetSpotWork(true).message;
                    ShowTab(HudTab.contracts);
                    break;
                case "offer":
                {
                    if (!System.Enum.TryParse<SpotKind>(x, out var kind)) break;
                    var o = SpotWork.ForceOffer(ctx, kind);
                    ShowTab(HudTab.contracts);
                    what = o != null ? $"{o.id}: {SpotWork.Summary(o)}" : $"no {kind} offer can be made now";
                    break;
                }
                case "take":
                {
                    var o = s.spot?.offers.LastOrDefault();
                    if (o == null) break;
                    what = cmd.AcceptSpot(o.id).message;
                    var j = s.spot.jobs.LastOrDefault();
                    string id = j?.outId ?? j?.inId;
                    if (id != null) Select(new EntityRef(EntityKind.shipment, id));
                    break;
                }
                case "fill":
                {
                    double share = double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : 0.93;
                    ChallengeFeatures8.Fill(s, share);
                    what = $"general racks {Mathf.RoundToInt((float)(Sim.UiModel.Gameplay8Views.RacksFull(s, Sim.Layout.Site.GetLayout(s)) * 100))}% full";
                    break;
                }
                case "send":
                {
                    var L = Sim.Layout.Site.GetLayout(s);
                    var sku = s.activeSkus.Where(OverflowStore.Storable).OrderByDescending(k => OverflowStore.FreeInRacks(s, L, k)).FirstOrDefault();
                    if (sku == null) break;
                    int n = Mathf.Min(8, OverflowStore.FreeInRacks(s, L, sku));
                    what = cmd.SendToOverflow(sku, n).message;
                    ShowTab(HudTab.stock);
                    break;
                }
                case "arrive":
                {
                    // the trips there, done: their pallets leave the site and are in the store
                    foreach (var sh in s.shipments.Values.Where(OverflowStore.Sending).ToList())
                    {
                        var t = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
                        int n = 0;
                        foreach (var pid in sh.palletIds.ToList())
                        {
                            var p = s.pallets[pid];
                            if (p == null) continue;
                            if (p.loc is PalletInSlot ps && s.slots[ps.slotId]?.palletId == p.id) s.slots[ps.slotId].palletId = null;
                            if (!string.IsNullOrEmpty(p.taskId) && s.tasks[p.taskId] != null) TaskSystem.CancelTask(s, s.tasks[p.taskId]);
                            s.pallets.Remove(pid);
                            n++;
                        }
                        foreach (var k in s.tasks.Values.Where(k => k.shipmentId == sh.id).ToList()) TaskSystem.CancelTask(s, k);
                        sh.palletIds.Clear();
                        sh.loaded = n;
                        sh.status = ShipmentStatus.delivered;
                        OverflowStore.Delivered(ctx, sh);
                        if (t != null && !t.spawned) s.trucks.Remove(t.id);
                        what = $"{sh.id}: {n} pallets in the store";
                    }
                    ShowTab(HudTab.stock);
                    break;
                }
                case "auto":
                    what = cmd.SetOverflowAuto(true).message;
                    ShowTab(HudTab.stock);
                    break;
                case "stock":
                    ShowTab(HudTab.stock);
                    what = "Stock tab";
                    break;
                case "trip":
                {
                    var sh = s.shipments.Values.Where(o => o.overflow != null).OrderByDescending(o => o.createdAt).FirstOrDefault();
                    if (sh == null) break;
                    Select(new EntityRef(EntityKind.shipment, sh.id));
                    what = sh.id;
                    break;
                }
                case "challenge":
                {
                    var d = Sim.Config.Challenges.ById(x);
                    if (d == null) break;
                    ChallengeFeatures8.Prepare(s, d);
                    what = d.title;
                    break;
                }
            }
            // the section in view (the page's own scroll starts at the top)
            if (step == "spot" || step == "offer") ShotScrollPanel("Spot work");
            else if (step == "send" || step == "arrive" || step == "auto" || step == "stock") ShotScrollPanel("Overflow store");
            panelDirty = true;
            Debug.Log($"WareFlow HUD shot: g8:{arg} -> {what}");
        }
    }
}
