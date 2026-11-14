using System.Globalization;
using System.Linq;
using UnityEngine;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// The batch pictures' steps for real-world pass 8 (HudShotHooks "real8:…"; Editor/HudShot):
    /// "real8:cab:bay:6:18:45" runs the game on until a truck is in that state ("bay": waiting in the marshalling bays,
    /// "reverse": backing onto its door, "road": on the move in the yard, "gate": at or coming to the gate, "door": standing
    /// at its door) and puts the camera on its cab, `6` m off at `18`° down, `45`° round from straight ahead towards the
    /// driver's side (an optional kind after it: "semi", "box", "van"); "real8:tractor:7:20:60" does the same with the
    /// yard tractor. What came of each goes to the log.
    /// </summary>
    public sealed partial class Hud
    {
        void ShotReal8(string arg)
        {
            var p = arg.Split(':');
            float F(int i, float d) => p.Length > i ? float.Parse(p[i], CultureInfo.InvariantCulture) : d;
            var rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
            void Aim(Vector2 at, float h, float y, float dist, float pitch, float round)
            {
                // the camera out at `round` from the way it faces towards the driver's side (left: h - 90°), looking back at it
                float th = h - round * Mathf.Deg2Rad;
                float view = th + Mathf.PI;
                Select(null);
                ClosePanel();
                if (rig == null) return;
                rig.follow = null;
                rig.target = new Vector3(at.x, y, -at.y);
                rig.distance = dist;
                rig.yaw = view * Mathf.Rad2Deg + 105;
                rig.pitch = pitch;
            }
            switch (p[0])
            {
                case "cab":
                {
                    string where = p.Length > 1 ? p[1] : "bay";
                    string kind = p.Length > 5 ? p[5] : null;
                    bool Matches(GameState s, Truck t)
                    {
                        if (!t.spawned || t.pts.Count < 2) return false;
                        if (kind != null && t.kind.ToString() != kind) return false;
                        return where == "door" ? (t.status == TruckStatus.loading || t.status == TruckStatus.unloading)
                            : where == "bay" ? t.status == TruckStatus.queued && s.time - t.statusSince > 8
                            : where == "reverse" ? t.status == TruckStatus.docking && t.motion != null && t.motion.reverse
                            : where == "gate" ? t.status == TruckStatus.waitingAtGate || t.status == TruckStatus.approaching
                            : t.status == TruckStatus.movingToDock || t.status == TruckStatus.leaving;
                    }
                    string id = ShotUntil(s => s.trucks.Values.FirstOrDefault(t => Matches(s, t))?.id, 90000);
                    var st = runner.Net.Active.state;
                    if (id == null || !st.trucks.TryGetValue(id, out var tk))
                    {
                        Debug.Log($"WareFlow HUD shot: real8 cab {where} -> none");
                        break;
                    }
                    var a = tk.pts[0];
                    var b = tk.pts[1];
                    float h = Mathf.Atan2((float)(a.z - b.z), (float)(a.x - b.x));
                    // the cab's middle, a little behind the front axle, at the driver's head
                    float back = tk.kind == TruckKind.van ? 0.1f : -0.2f;
                    var at = new Vector2((float)a.x + Mathf.Cos(h) * back, (float)a.z + Mathf.Sin(h) * back);
                    Aim(at, h, tk.kind == TruckKind.van ? 1.8f : 2.4f, F(2, 6), F(3, 18), F(4, 45));
                    Debug.Log($"WareFlow HUD shot: real8 cab {where} -> {id} ({tk.kind}, {tk.status}, {tk.carrierId})");
                    break;
                }
                case "tractor":
                {
                    var y = runner.Net.Active.state.yard?.tractor;
                    if (y == null || y.pts.Count < 2)
                    {
                        Debug.Log("WareFlow HUD shot: real8 tractor -> none");
                        break;
                    }
                    float h = Mathf.Atan2((float)(y.pts[0].z - y.pts[1].z), (float)(y.pts[0].x - y.pts[1].x));
                    Aim(new Vector2((float)y.pts[0].x, (float)y.pts[0].z), h, 2.1f, F(1, 7), F(2, 20), F(3, 60));
                    Debug.Log($"WareFlow HUD shot: real8 tractor -> {y.id} ({y.status})");
                    break;
                }
                case "road":
                {
                    // the first car (hatch, saloon, suv), van, bus or lorry (rigid, luton, artic) on the road: its driver's window
                    string kind = p.Length > 1 ? p[1] : "hatch";
                    var view = runner.GetComponent<WorldView>();
                    if (view == null || !view.TrafficVehicleAt(kind, out var front, out float h))
                    {
                        Debug.Log($"WareFlow HUD shot: real8 road {kind} -> none");
                        break;
                    }
                    bool lorry = kind == "rigid" || kind == "luton" || kind == "artic" || kind == "gritter";
                    float back = kind == "bus" ? 1.0f : kind == "van" ? 1.4f : lorry ? 1.5f : 1.9f;
                    var at = front - new Vector2(Mathf.Cos(h), Mathf.Sin(h)) * back;
                    Aim(at, h, kind == "bus" ? 2.0f : kind == "van" ? 1.6f : lorry ? 2.3f : 1.1f, F(2, 6), F(3, 15), F(4, 70));
                    Debug.Log($"WareFlow HUD shot: real8 road {kind} -> at {at.x:0.0}, {at.y:0.0}");
                    break;
                }
                default:
                    Debug.Log($"WareFlow HUD shot: real8 {arg} -> not a step");
                    break;
            }
        }
    }
}
