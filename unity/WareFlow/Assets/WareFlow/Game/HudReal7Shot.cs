using System.Globalization;
using System.Linq;
using UnityEngine;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// The batch pictures' steps for real-world pass 7 (HudShotHooks "real7:…"; Editor/HudShot):
    /// "real7:season:10.4" draws the trees at that point of the year (months from January; "real7:season:off" goes back to
    /// the calendar's); "real7:truck:curtain:door" runs the game on until a curtain-sider (reefer, hazard, box) stands at a
    /// door ("bay": waiting in the marshalling bays, "road": on the move in the yard) and puts the camera behind it, at its
    /// rear three quarters; "real7:winter:1" ("winter:0", "winter:off") lays the snow heaps and the gritter's run as after a
    /// fall of that depth, for the pictures. What came of each goes to the log.
    /// </summary>
    public sealed partial class Hud
    {
        void ShotReal7(string arg)
        {
            var view = runner.GetComponent<WorldView>();
            var p = arg.Split(':');
            switch (p[0])
            {
                case "season":
                    if (view != null) view.debugMonth = p.Length > 1 && p[1] != "off" ? float.Parse(p[1], CultureInfo.InvariantCulture) : (float?)null;
                    Debug.Log($"WareFlow HUD shot: real7 season -> {(view?.debugMonth?.ToString(CultureInfo.InvariantCulture) ?? "calendar")}");
                    break;
                case "winter":
                    if (view != null) view.debugWinter = p.Length > 1 && p[1] != "off" ? float.Parse(p[1], CultureInfo.InvariantCulture) : (float?)null;
                    Debug.Log($"WareFlow HUD shot: real7 winter -> {(view?.debugWinter?.ToString(CultureInfo.InvariantCulture) ?? "site")}");
                    break;
                case "truck":
                {
                    string want = p.Length > 1 ? p[1] : "curtain";
                    string where = p.Length > 2 ? p[2] : "door";
                    float dist = p.Length > 3 ? float.Parse(p[3], CultureInfo.InvariantCulture) : 13;
                    bool Matches(GameState s, Truck t)
                    {
                        if (!t.spawned || t.pts.Count < 2) return false;
                        bool at = where == "door" ? (t.status == TruckStatus.loading || t.status == TruckStatus.unloading || t.status == TruckStatus.waiting)
                            : where == "bay" ? t.status == TruckStatus.queued && s.time - t.statusSince > 12
                            : t.status == TruckStatus.movingToDock || t.status == TruckStatus.docking || t.status == TruckStatus.leaving;
                        if (!at) return false;
                        var load = TrailerBodies.LoadOf(s, t);
                        if (want == "hazard") return load.hazard;
                        return TrailerBodies.BodyOf(t.kind, t.carrierId, t.id, load).ToString() == want;
                    }
                    string id = ShotUntil(s => s.trucks.Values.FirstOrDefault(t => Matches(s, t))?.id, 90000);
                    var st = runner.Net.Active.state;
                    if (id == null || !st.trucks.TryGetValue(id, out var tk))
                    {
                        Debug.Log($"WareFlow HUD shot: real7 truck {want} {where} -> none");
                        break;
                    }
                    // out in the yard beside it, ahead of its rear, looking back along its side to the back of the box
                    var a = tk.pts[tk.pts.Count - 2];
                    var r = tk.pts[tk.pts.Count - 1];
                    float h = Mathf.Atan2((float)(a.z - r.z), (float)(a.x - r.x));
                    float look = h + Mathf.PI + 0.75f;
                    var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
                    Select(null);
                    ClosePanel();
                    if (rig != null)
                    {
                        rig.target = new Vector3((float)r.x, 0, -(float)r.z);
                        rig.distance = dist;
                        rig.yaw = Mathf.Atan2(Mathf.Cos(look), -Mathf.Sin(look)) * Mathf.Rad2Deg + 15;
                        rig.pitch = 24;
                    }
                    Debug.Log($"WareFlow HUD shot: real7 truck {want} {where} -> {id} ({tk.kind}, {tk.status}, {tk.carrierId})");
                    break;
                }
                default:
                    Debug.Log($"WareFlow HUD shot: real7 {arg} -> not a step");
                    break;
            }
        }
    }
}
