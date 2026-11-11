using System.Collections.Generic;
using UnityEngine;
using WareFlow.Sim;

namespace WareFlow.Game
{
    /// <summary>
    /// The trucks' bodies in the world (real-world pass 7; the bodies themselves in TrailerBodies): a curtain-sider's or a
    /// reefer's barn doors on their hinges, swung by the simulation's state; the orange plates of a dangerous load; and
    /// where the reefers whose fridge units are running stand, for the sound (GameAudioReal7).
    /// </summary>
    public sealed partial class WorldView
    {
        /// <summary>Where each running fridge unit is now (world positions, refreshed every frame), for the sound to hear.</summary>
        [System.NonSerialized] public readonly List<Vector3> fridgeUnits = new List<Vector3>();
        /// <summary>Barn doors swinging this frame (world positions of their trucks' rears), for the sound's latches and hinges.</summary>
        [System.NonSerialized] public readonly List<(Vector3 at, bool opening)> doorSwings = new List<(Vector3, bool)>();

        /// <summary>A body's barn doors, each hung on its hinge at a rear corner of the box, just outside the side.</summary>
        void AddBarnDoors(TruckView v, Transform carrier, TruckKind kind, TruckMeshes m)
        {
            var ls = VehicleModels.LoadSpaceOf(kind);
            float hw = (float)Sim.Config.Vehicles.TRUCK_SPECS[kind].width / 2;
            float hx = ls.rear - 0.012f, y = ls.bed - 0.01f, hz = hw + VehicleModels.DOOR_T;
            // the original's +z side is Unity's -z (GeoBuilder mirrors z)
            v.doorRight = new GameObject("door hinge right").transform;
            v.doorRight.SetParent(carrier, false);
            v.doorRight.localPosition = new Vector3(hx, y, -hz);
            MeshChild(v.doorRight, "door", m.doorRight, VehicleMaterial());
            v.doorLeft = new GameObject("door hinge left").transform;
            v.doorLeft.SetParent(carrier, false);
            v.doorLeft.localPosition = new Vector3(hx, y, hz);
            MeshChild(v.doorLeft, "door", m.doorLeft, VehicleMaterial());
            // (not posed yet: the first pose is silent, so a truck found standing open is not heard opening)
            v.doorsShown = -1;
        }

        /// <summary>
        /// Both doors `open` of the way round (0 shut across the back, 1 swung three quarters of a turn, flat against the
        /// sides), each away from the middle; a swing that starts or turns round is heard (doorSwings).
        /// </summary>
        void PoseBarnDoors(TruckView v, float open)
        {
            open = Mathf.Clamp01(open);
            if (Mathf.Abs(open - v.doorsShown) < 1e-4f) return;
            bool wasStill = v.doorsShown <= 0.001f || v.doorsShown >= 0.999f;
            if (wasStill && v.doorsShown >= 0 && v.doorLeft != null) doorSwings.Add((v.doorLeft.position, open > v.doorsShown));
            v.doorsShown = open;
            float a = 270 * open;
            v.doorRight.localRotation = Quaternion.Euler(0, -a, 0);
            v.doorLeft.localRotation = Quaternion.Euler(0, a, 0);
        }

        /// <summary>The plain orange ADR plates of a load of dangerous goods: on the cab's grille and low on the back.</summary>
        void AddAdrPlates(Transform cab, Transform rear, TruckKind kind)
        {
            var f = MeshChild(cab, "ADR plate", VehicleModels.AdrFront(kind), VehicleMaterial());
            f.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var r = MeshChild(rear, "ADR plate", VehicleModels.AdrRear(kind), VehicleMaterial());
            r.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Called at the start of each frame's trucks: the lists the sound reads are made again.</summary>
        void BeginTrailerSounds()
        {
            fridgeUnits.Clear();
            doorSwings.Clear();
        }

        /// <summary>A reefer whose unit runs: it is heard from the unit, at the front of its box.</summary>
        void NoteFridge(TruckView v, Truck t, double now)
        {
            if (v.bodyStyle != TrailerBody.reefer || !TrailerBodies.FridgeRunning(t, v.bodyStyle, now)) return;
            var part = v.trailer != null ? v.trailer : v.body;
            var ls = VehicleModels.LoadSpaceOf(t.kind);
            fridgeUnits.Add(part.TransformPoint(new Vector3(ls.front, ls.roof - 0.8f, 0)));
        }
    }
}
