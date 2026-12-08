using UnityEngine;
using WareFlow.Sim;
using WareFlow.Sim.Data;

namespace WareFlow.Game
{
    /// <summary>
    /// A line-up of every vehicle and a few people standing still on a plan point, for model pictures (HudShot's
    /// "showroom:x:z" step): two artics (a carrier's coloured cab and a white one), a box truck, a Luton van, the yard
    /// tractor and a forklift with its driver, then staff standing, walking and at work; on the line's other side the
    /// bodies of real-world pass 7 (curtain-siders, reefers, orange plates). Built from the same meshes,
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
            void Truck(TruckKind kind, string carrier, float gap, TrailerBody body = TrailerBody.box, float open = 0, bool hazard = false)
            {
                var c = Carriers.Carrier(carrier);
                int dirt = VehicleModels.DirtOf(carrier + kind);
                var m = VehicleModels.Truck(kind, c.accent, c.cab == CabColour.accent, dirt, body);
                var spec = Sim.Config.Vehicles.TRUCK_SPECS[kind];
                var root = new GameObject($"{kind} {carrier}").transform;
                root.SetParent(showroom, false);
                root.localPosition = new Vector3(0, 0, -z);
                ShellWithLamps(root, m.body, m.bodyLit);
                // the cab's glass, inside and a driver at the wheel (real-world pass 8)
                MakeCab(root, m, ShowroomDriver((int)kind * 3 + carrier.Length), 0);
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
                    // the air lines between them (real-world pass 8)
                    PoseAirLines(NewAirLines(root), root.TransformPoint(VehicleModels.AIRLINE_POST), tr.TransformPoint(VehicleModels.AIRLINE_SOCKET));
                }
                if (m.shutter != null)
                {
                    var hang = new GameObject("shutter").transform;
                    hang.SetParent(carrierPart, false);
                    hang.localPosition = new Vector3(0, VehicleModels.ShutterTop(kind), 0);
                    MeshChild(hang, "slats", m.shutter, VehicleMaterial());
                }
                else
                {
                    // barn doors (real-world pass 7), posed `open` of the way round
                    var tv = new TruckView();
                    AddBarnDoors(tv, carrierPart, kind, m);
                    PoseBarnDoors(tv, open);
                }
                if (hazard) AddAdrPlates(root, carrierPart, kind);
                AddLivery(carrierPart, kind, c, dirt);
                z += gap;
            }
            Truck(TruckKind.semi, "atlas", 5);
            Truck(TruckKind.semi, "kestrel", 5);
            Truck(TruckKind.box, "meridian", 4.5f);
            Truck(TruckKind.van, "redwing", 4.5f);
            // the bodies of real-world pass 7, on the line's other side (so the rows after it stay where they were):
            // curtain-siders (one with its doors pinned back), reefers (one with its doors half round), dangerous loads
            float after = z;
            z = -5.5f;
            Truck(TruckKind.semi, "northline", -5, TrailerBody.curtain);
            Truck(TruckKind.semi, "redwing", -5, TrailerBody.curtain, 1);
            Truck(TruckKind.semi, "pinecrest", -5, TrailerBody.reefer, 0.5f);
            Truck(TruckKind.box, "kestrel", -4.5f, TrailerBody.reefer);
            Truck(TruckKind.box, "atlas", -4.5f, TrailerBody.curtain, 0, true);
            Truck(TruckKind.semi, "meridian", -5, TrailerBody.box, 0, true);
            z = after;
            {
                var m = VehicleModels.Tractor();
                var root = new GameObject("yard tractor").transform;
                root.SetParent(showroom, false);
                root.localPosition = new Vector3(0, 0, -z);
                ShellWithLamps(root, m.body, m.bodyLit);
                MakeCab(root, m, ShowroomDriver(7), 0);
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
            LifeRow(z + 4.5f);
        }

        /// <summary>
        /// The life layer's habits and moments at their height (WorldPeopleLife), in two rows facing south from plan z
        /// `z0` (local to the showroom): standing habits, then the break table's and the desk's, two operators (looking back
        /// while reversing, up at the forks) and two climbing aboard (a foot on the step, swinging into the seat).
        /// </summary>
        void LifeRow(float z0)
        {
            var standing = new[] { Habit.foldArms, Habit.hipHands, Habit.watch, Habit.phone, Habit.scratch, Habit.behindBack, Habit.pockets };
            PersonView Person(string name, int i, bool desk = false)
            {
                string vest = desk ? Sim.Config.Staff.OFFICE_SHIRT[StaffRole.clerk] : GameSettings.VestColor(i % 2 == 0 ? StaffRole.checker : StaffRole.@operator);
                var p = BuildPerson(showroom, name, "showroom", vest, SKIN_TONES[(i + 2) % SKIN_TONES.Length], HAIR_COLORS[(i * 5) % HAIR_COLORS.Length], desk, i % 4, 1);
                p.seed = 9 + i * 6;
                p.root.localRotation = Quaternion.Euler(0, 90, 0);
                return p;
            }
            for (int i = 0; i < standing.Length; i++)
            {
                var p = Person($"habit {standing[i]}", i);
                p.root.localPosition = new Vector3(-4.2f + i * 1.4f, 0, -z0);
                Pose(p, false, false, false, false, false, null, 0, 0);
                TakeUp(p, standing[i], 1, 0.4f);
            }
            var seated = new[] { (Habit.drink, LifeMode.bench), (Habit.phone, LifeMode.bench), (Habit.talk, LifeMode.bench), (Habit.sitBack, LifeMode.bench), (Habit.call, LifeMode.desk), (Habit.type, LifeMode.desk) };
            for (int i = 0; i < seated.Length; i++)
            {
                bool desk = seated[i].Item2 == LifeMode.desk;
                var p = Person($"seated {seated[i].Item1}", i + 7, desk);
                p.root.localPosition = new Vector3(7f + i * 1.4f, 0.46f - HIP * p.scale, -z0);
                Pose(p, false, true, false, desk, !desk, null, 0, 0);
                SeatedHabit(p, seated[i].Item2, seated[i].Item1, 1, 0, 1);
            }
            // two operators (looking back over the shoulder reversing, up at the forks on a high lift), then two forklifts
            // with someone climbing aboard (a foot up on the step; swinging round into the seat)
            for (int i = 0; i < 4; i++)
            {
                var m = VehicleModels.Forklift();
                var root = new GameObject($"life forklift {i}").transform;
                root.SetParent(showroom, false);
                root.localPosition = new Vector3(18f + i * 3.2f, 0, -(z0 + 1f));
                root.localRotation = Quaternion.Euler(0, 180, 0);
                MeshChild(root, "body", m.body, VehicleMaterial());
                var mast = new GameObject("mast").transform;
                mast.SetParent(root, false);
                mast.localPosition = new Vector3(VehicleModels.MAST_X, VehicleModels.MAST_Y, 0);
                MeshChild(mast, "uprights", m.mast, VehicleMaterial());
                float fork = i == 0 ? 0.2f : 3.0f;
                MeshChild(mast, "inner mast", m.inner, VehicleMaterial()).localPosition = new Vector3(0, VehicleModels.InnerLift(fork), 0);
                MeshChild(mast, "carriage", m.carriage, VehicleMaterial()).localPosition = new Vector3(-VehicleModels.MAST_X, fork - VehicleModels.MAST_Y, 0);
                AddWheels(root, m.wheels, new System.Collections.Generic.List<Wheel>());
                if (i < 2)
                {
                    var d = Person($"operator {i}", 13 + i);
                    d.root.SetParent(root, false);
                    d.root.localPosition = new Vector3(-0.38f, VehicleModels.FORKLIFT_SEAT_Y - HIP * d.scale, 0);
                    d.root.localRotation = Quaternion.identity;
                    Pose(d, false, true, true, false, false, null, 0, 0);
                    if (i == 0) { d.lookYaw = 72; d.chestYaw = 30; d.lookPitch = -8; }
                    else d.lookPitch = Mathf.Atan2(3.0f + 0.35f - 1.95f, 1.5f) * Mathf.Rad2Deg;
                    ApplyLook(d, 0);
                    continue;
                }
                // (on its left side, as the forklift faces: the model's -z is its right)
                var c = new Climb { side = -1, sit = i == 2 ? 0 : 0.5f, step = i == 2 ? 0.5f : 1, grab = i == 2 ? 1 : 0.5f, leg = i == 2 ? 1 : 0 };
                var p = Person($"climbing {i}", 15 + i);
                p.root.SetParent(root, false);
                p.root.localPosition = new Vector3(-0.38f + (i == 2 ? 0.2f : 0.1f), i == 2 ? 0.17f : Mathf.Lerp(0.34f, VehicleModels.FORKLIFT_SEAT_Y - HIP * p.scale, 0.5f), i == 2 ? 0.62f : 0.33f);
                p.root.localRotation = Quaternion.Euler(0, i == 2 ? 90 : 45, 0);
                PoseClimb(p, c);
            }
        }
    }
}
