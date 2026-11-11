using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Layout
{
    /// <summary>The room a desk stands in (people: the HR and safety office of round 7, appended).</summary>
    public enum DeskRoom { pod, manager, it, people }

    public sealed class OfficeDesk
    {
        public double x;
        public double z;
        /// <summary>The way the person at it faces: their screen is in front of them.</summary>
        public double heading;
        /// <summary>The room it stands in: a pod of the open plan, the manager's office or the IT room.</summary>
        public DeskRoom room;
        /// <summary>The role the desk is meant for (a pod desk suits any office role).</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)] public OfficeRole? role;
        [Newtonsoft.Json.JsonIgnore] public Vec2 Pos => new Vec2(x, z);
    }

    public sealed class RoomBox
    {
        public double x0, x1, z0, z1;
        public RoomBox(double x0, double x1, double z0, double z1)
        {
            this.x0 = x0; this.x1 = x1; this.z0 = z0; this.z1 = z1;
        }
    }

    /// <summary>
    /// The site office block and the rooms of its ground floor (the original `layout/officeDesks.ts`), laid out the
    /// way a parcel hub's or a distribution centre's site office is. Office staff walk in through the door, along the
    /// corridor to their own desk (StaffMember.post.slot) and sit at it for the day. Coordinates are world metres; the
    /// block's door is on its south face, by the staff car park, and the warehouse lies to its west.
    /// </summary>
    public static class OfficeDesks
    {
        /// <summary>The office block's footprint and height; its ground floor is at y = floorY, the first floor at upperY.</summary>
        public static class OFFICE_BLOCK
        {
            public const double x0 = 33, x1 = 45, z0 = 4, z1 = 22, height = 7.2, floorY = 0.2, upperY = 3.4;
        }

        /// <summary>The corridor up the middle of the ground floor, from the reception to the north rooms.</summary>
        public static class OFFICE_CORRIDOR
        {
            public const double x = 38.7, z0 = 6.4, z1 = 20.4;
        }

        /// <summary>Just inside the door, where a walk in or out of the block starts.</summary>
        public static readonly Vec2 OFFICE_DOOR_IN = new Vec2(36.5, 21.3);

        /// <summary>The rooms of the ground floor (x0..x1, z0..z1), for the partitions and the furniture.</summary>
        public static class OFFICE_ROOMS
        {
            /// <summary>The lobby by the door: reception counter, visitor chairs.</summary>
            public static readonly RoomBox reception = new RoomBox(33.25, 38.0, 18.6, 21.75);
            /// <summary>The operations manager's office, in the north-west corner, its window on the yard.</summary>
            public static readonly RoomBox manager = new RoomBox(33.25, 37.9, 4.25, 8.6);
            /// <summary>The IT room, north-east: server racks and the technicians' desk.</summary>
            public static readonly RoomBox it = new RoomBox(39.6, 44.75, 4.25, 8.6);
            /// <summary>The meeting room, east of the corridor.</summary>
            public static readonly RoomBox meeting = new RoomBox(40.4, 44.75, 9.2, 13.4);
            /// <summary>The kitchenette, south-east by the reception.</summary>
            public static readonly RoomBox kitchen = new RoomBox(40.4, 44.75, 18.6, 21.75);
            /// <summary>The people office (round 7), west of the corridor under the manager's office: the HR advisor's and the health and safety advisor's desks.</summary>
            public static readonly RoomBox people = new RoomBox(33.25, 37.9, 8.6, 13.2);
        }

        /// <summary>The people office's door in its east wall, and the walk behind its chairs to the desks (z).</summary>
        public const double PEOPLE_AISLE_Z = 12.35;

        const double E = 0;
        const double S = Math.PI / 2;
        const double W = Math.PI;
        const double N = -Math.PI / 2;

        /// <summary>
        /// The desks in the order they are filled as the office grows: the pod by the reception (the corner the first
        /// level rents), the rest of that pod, then the manager's office, the IT room and the east pod; with both floors
        /// (round 7) the people office's two desks, the HR advisor's and the health and safety advisor's, facing the
        /// manager's glass wall.
        /// </summary>
        public static readonly OfficeDesk[] OFFICE_DESKS =
        {
            new OfficeDesk { x = 34.4, z = 17.0, heading = E, room = DeskRoom.pod },
            new OfficeDesk { x = 36.9, z = 17.0, heading = W, room = DeskRoom.pod },
            new OfficeDesk { x = 34.4, z = 15.2, heading = E, room = DeskRoom.pod },
            new OfficeDesk { x = 36.9, z = 15.2, heading = W, room = DeskRoom.pod },
            new OfficeDesk { x = 35.0, z = 6.5, heading = S, room = DeskRoom.manager, role = OfficeRole.manager },
            new OfficeDesk { x = 43.2, z = 6.8, heading = W, room = DeskRoom.it, role = OfficeRole.it },
            new OfficeDesk { x = 41.1, z = 16.2, heading = E, room = DeskRoom.pod },
            new OfficeDesk { x = 34.75, z = 11.15, heading = N, room = DeskRoom.people, role = OfficeRole.hr },
            new OfficeDesk { x = 36.65, z = 11.15, heading = N, room = DeskRoom.people, role = OfficeRole.safety },
        };

        /// <summary>The desk a slot stands for (slots past the last desk share them, which the office levels never need).</summary>
        public static OfficeDesk OfficeDeskAt(int slot)
        {
            int n = OFFICE_DESKS.Length;
            return OFFICE_DESKS[((slot % n) + n) % n];
        }

        /// <summary>
        /// The desk someone in `role` takes among the `desks` the office has, given the slots already `taken`: the room
        /// that is the role's own when the office has reached it, else the first free pod desk, else any free one; -1 with none.
        /// </summary>
        public static int PickDesk(OfficeRole role, int desks, ISet<int> taken)
        {
            int n = Math.Min(desks, OFFICE_DESKS.Length);
            bool Free(int i) => i < n && !taken.Contains(i);
            int own = Array.FindIndex(OFFICE_DESKS, d => d.role == role);
            if (own >= 0 && Free(own)) return own;
            for (int i = 0; i < n; i++) if (Free(i) && OFFICE_DESKS[i].room == DeskRoom.pod) return i;
            for (int i = 0; i < n; i++) if (Free(i)) return i;
            return -1;
        }

        /// <summary>
        /// The way from just inside the door to a desk: up the corridor to the desk's row, then across to it (the
        /// manager's office and the IT room open off the corridor's north end). Reversed, it is the way out.
        /// </summary>
        public static List<Vec2> DeskRoute(OfficeDesk desk)
        {
            var o = new List<Vec2> { new Vec2(OFFICE_CORRIDOR.x, OFFICE_CORRIDOR.z1) };
            if (desk.room == DeskRoom.people)
            {
                // through the people office's door off the corridor, along behind the chairs, then in to the desk
                o.Add(new Vec2(OFFICE_CORRIDOR.x, PEOPLE_AISLE_Z));
                o.Add(new Vec2(desk.x, PEOPLE_AISLE_Z));
                o.Add(new Vec2(desk.x, desk.z));
            }
            else if (desk.room == DeskRoom.pod)
            {
                o.Add(new Vec2(OFFICE_CORRIDOR.x, desk.z));
                o.Add(new Vec2(desk.x, desk.z));
            }
            else
            {
                o.Add(new Vec2(OFFICE_CORRIDOR.x, OFFICE_CORRIDOR.z0));
                o.Add(new Vec2(desk.room == DeskRoom.manager ? OFFICE_ROOMS.manager.x1 - 0.5 : OFFICE_ROOMS.it.x0 + 0.5, desk.z));
                o.Add(new Vec2(desk.x, desk.z));
            }
            return o;
        }

        /// <summary>Is a point inside the office block (on its ground floor)?</summary>
        public static bool InOfficeBlock(Vec2 p) => p.x > OFFICE_BLOCK.x0 && p.x < OFFICE_BLOCK.x1 && p.z > OFFICE_BLOCK.z0 && p.z < OFFICE_BLOCK.z1;
    }
}
