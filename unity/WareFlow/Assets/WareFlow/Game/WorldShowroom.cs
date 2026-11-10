using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;

namespace WareFlow.Game
{
    /// <summary>
    /// A line-up of every vehicle and a few people standing still on a plan point, for model pictures (HudShot's
    /// "showroom:x:z" step): two artics (a carrier's coloured cab and a white one), a box truck, a Luton van, the yard
    /// tractor and a forklift with its driver, then staff standing, walking and at work. Built from the same meshes,
    /// wheels, liveries and rig as the game's own, but none of it is the simulation's: it never moves and nothing reads it.
    /// </summary>
    public sealed partial class WorldView
    {
        Transform showroom;

        public void Showroom(float x, float zPlan, float heading = 0)
        {
            if (showroom != null) Drop(showroom);
            showroom = new GameObject("Showroom").transform;
            showroom.SetParent(transform, false);
            showroom.localPosition = W(x, 0, zPlan);
            showroom.localRotation = Quaternion.Euler(0, heading * Mathf.Rad2Deg, 0);
            float z = 0;
            void Truck(TruckKind kind, string carrier, float gap)
            {
                var c = Carriers.Carrier(carrier);
                int dirt = VehicleModels.DirtOf(carrier + kind);
                var m = VehicleModels.Truck(kind, c.accent, c.cab == CabColour.accent, dirt);
                var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
                var root = new GameObject($"{kind} {carrier}").transform;
                root.SetParent(showroom, false);
                root.localPosition = new Vector3(0, 0, -z);
                ShellWithLamps(root, m.body, m.bodyLit);
                AddWheels(root, m.wheels, new System.Collections.Generic.List<Wheel>());
                Transform carrierPart = root;
                if (m.trailer != null)
                {
                    var tr = new GameObject("trailer").transform;
                    tr.SetParent(root, false);
                    tr.localPosition = new Vector3(-(float)spec.links[0], 0, 0);
                    ShellWithLamps(tr, m.trailer, m.trailerLit);
                    AddWheels(tr, m.trailerWheels, new System.Collections.Generic.List<Wheel>());
                    carrierPart = tr;
                }
                var hang = new GameObject("shutter").transform;
                hang.SetParent(carrierPart, false);
                hang.localPosition = new Vector3(0, VehicleModels.ShutterTop(kind), 0);
                MeshChild(hang, "slats", m.shutter, VehicleMaterial());
                AddLivery(carrierPart, kind, c, dirt);
                z += gap;
            }
            Truck(TruckKind.semi, "atlas", 5);
            Truck(TruckKind.semi, "kestrel", 5);
            Truck(TruckKind.box, "meridian", 4.5f);
            Truck(TruckKind.van, "redwing", 4.5f);
            {
                var m = VehicleModels.Tractor();
                var root = new GameObject("yard tractor").transform;
                root.SetParent(showroom, false);
                root.localPosition = new Vector3(0, 0, -z);
                ShellWithLamps(root, m.body, m.bodyLit);
                AddWheels(root, m.wheels, new System.Collections.Generic.List<Wheel>());
                z += 4.5f;
            }
            {
                var m = VehicleModels.Forklift();
                var root = new GameObject("forklift").transform;
                root.SetParent(showroom, false);
                root.localPosition = new Vector3(-2, 0, -z);
                MeshChild(root, "body", m.body, VehicleMaterial());
                MeshChild(root, "lamps", m.lampsDark, VehicleMaterial());
                var mast = new GameObject("mast").transform;
                mast.SetParent(root, false);
                mast.localPosition = new Vector3(VehicleModels.MAST_X, VehicleModels.MAST_Y, 0);
                MeshChild(mast, "uprights", m.mast, VehicleMaterial());
                var inner = MeshChild(mast, "inner mast", m.inner, VehicleMaterial());
                var carriage = MeshChild(mast, "carriage", m.carriage, VehicleMaterial());
                carriage.localPosition = new Vector3(-VehicleModels.MAST_X, 0.6f - VehicleModels.MAST_Y, 0);
                inner.localPosition = new Vector3(0, VehicleModels.InnerLift(0.6f), 0);
                AddWheels(root, m.wheels, new System.Collections.Generic.List<Wheel>());
                var driver = BuildPerson(root, "driver", "showroom", GameSettings.VestColor(StaffRole.@operator), SKIN_TONES[2], HAIR_COLORS[1], false, 0, 1);
                driver.root.localPosition = new Vector3(-0.38f, VehicleModels.FORKLIFT_SEAT_Y - HIP, 0);
                Pose(driver, false, true, true, false, false, null, 0, 0);
                z += 3.5f;
            }
            // staff: standing, walking in step, scanning, checking a tablet, and someone from the office
            var roles = new[] { StaffRole.checker, StaffRole.@operator, StaffRole.sorter, StaffRole.checker, StaffRole.sorter };
            for (int i = 0; i < 6; i++)
            {
                bool desk = i == 5;
                string vest = desk ? Sim.Config.Staff.OFFICE_SHIRT[StaffRole.checker] : GameSettings.VestColor(roles[i % roles.Length]);
                var p = BuildPerson(showroom, $"person {i}", "showroom", vest, SKIN_TONES[i % SKIN_TONES.Length], HAIR_COLORS[(i * 3) % HAIR_COLORS.Length], desk, i % 4, 0.96f + 0.02f * (i % 4));
                p.root.localPosition = new Vector3(-1.5f + (i % 2) * 1.6f, 0, -(z + (i / 2) * 1.2f));
                p.root.localRotation = Quaternion.Euler(0, -90 + i * 25, 0);
                switch (i)
                {
                    case 0: Pose(p, false, false, false, false, false, null, 0, 0); break;
                    case 1: Pose(p, true, false, false, false, false, null, 0.9f, 0); break;
                    case 2: Pose(p, true, false, false, false, false, null, 2.6f, 0); break;
                    case 3: Pose(p, false, false, false, false, false, WorkPose.scan, 0, 0); break;
                    case 4: Pose(p, false, false, false, false, false, WorkPose.check, 0, 0); break;
                    default: Pose(p, false, false, false, false, false, null, 0, 0); break;
                }
            }
        }
    }
}
