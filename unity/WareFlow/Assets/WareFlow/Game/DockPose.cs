using System;
using System.Collections.Generic;
using WareFlow.Sim;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Game
{
    /// <summary>The leveller, the shelter and the lamp's dimensions (m), shared with the geometry that draws them.</summary>
    public static class DockGearSpec
    {
        /// <summary>The deck, in its pit just inside the door, hinged at its back edge (DOCK_WALL_Z - deck.d).</summary>
        public const float DECK_W = 2.2f, DECK_D = 2.0f, DECK_T = 0.06f;
        /// <summary>The lip along the deck's front edge: hanging straight down when stowed.</summary>
        public const float LIP_W = 2.0f, LIP_L = 0.55f, LIP_T = 0.035f;
        /// <summary>How high the deck's front edge lifts while the lip swings out (m).</summary>
        public const float LIFT = 0.14f;
        /// <summary>The shelter's front face, this far out from the wall; a docked trailer's rear stands `docked` out from it.</summary>
        public const float SHELTER_FRONT = 0.85f, SHELTER_DOCKED = 0.3f;
        /// <summary>The lamp's post, west of the door just inside the wall, and its arm.</summary>
        public const float LAMP_DX = -2.12f, LAMP_DZ = -0.28f, LAMP_POST_H = 2.0f, LAMP_ARM = 0.95f;
        public const float LAMP_PARKED = (float)(Math.PI * 0.94), LAMP_OUT = (float)(Math.PI * 0.18);
    }

    public enum DockPhase { clear, expected, reversing, docked, departing, fault, fitting }

    /// <summary>
    /// What a dock door's machinery shows, from the simulation's own state and nothing else (the original's
    /// `render/dockPose.ts`): the leveller in the floor inside the door (its deck, and the lip that swings out onto a
    /// trailer's floor), the shelter's curtains round the opening, and the loading-bay lamp on its swing arm. A pure
    /// mapping read every frame: no state of its own, no clock, nothing saved, so a pause holds the picture exactly and
    /// the same sim state at 1x or 8x draws the same pose.
    /// </summary>
    public struct DockPose
    {
        public DockPhase phase;
        /// <summary>The lip: 0 hanging in its keepers, 1 out and resting on the trailer's floor.</summary>
        public double lip;
        /// <summary>Where the lip's tip comes to rest, below (-) or above (+) the warehouse floor: the trailer's floor (m).</summary>
        public double lipDrop;
        /// <summary>How far the deck's front edge stands above the floor (m): a lift while the lip moves, level otherwise.</summary>
        public double deck;
        /// <summary>The curtains: 0 hanging free, 1 pressed against a trailer backed up to the bumpers.</summary>
        public double seal;
        /// <summary>A trailer is in the shelter, pressing the curtains: its half-width and roof height.</summary>
        public bool trailer;
        public double trailerHalfWidth, trailerRoof;
        /// <summary>The lamp's arm: 0 folded against the wall, 1 swung out over the threshold.</summary>
        public double lamp;
        /// <summary>The lamp is lit (out, with the door up).</summary>
        public bool lampLit;

        static double Smooth(double a, double b, double x)
        {
            double t = Math.Min(1, Math.Max(0, (x - a) / (b - a)));
            return t * t * (3 - 2 * t);
        }

        static DockPose Stowed(DockPhase phase) => new DockPose { phase = phase };

        /// <summary>
        /// The machinery's pose for a dock and the truck at it (the dock's own, or the one pulling out of it), given how
        /// far that truck's rear stands out from where a docked trailer's rear stands (`rearGap`, m: 0 docked, more as it
        /// pulls away or before it has backed in; null if its rear is not lined up with this door at all) and its width.
        /// </summary>
        public static DockPose Of(Dock dock, Truck truck, double? rearGap, double width = 2.5)
        {
            bool fault = dock.status == DockStatus.offline;
            if (truck == null) return Stowed(fault ? DockPhase.fault : dock.conveyor == DockConveyor.fitting ? DockPhase.fitting : DockPhase.clear);
            var ls = VehicleModels.LoadSpaceOf(truck.kind);
            double reach = DockGearSpec.SHELTER_FRONT - DockGearSpec.SHELTER_DOCKED;
            bool inShelter = rearGap.HasValue && rearGap.Value < reach;
            double seal = inShelter ? Math.Min(1, Math.Max(0, 1 - rearGap.Value / reach)) : 0;
            double lipDrop = ls.bed - FLOOR_Y;
            bool atBumpers = rearGap.HasValue && rearGap.Value <= 0.03;
            bool docked = truck.assignedDock == dock.id && dock.truckId == truck.id && (truck.status == TruckStatus.loading || truck.status == TruckStatus.unloading || truck.status == TruckStatus.waiting);
            double open = Math.Min(1, Math.Max(0, dock.door));
            var p = new DockPose { lipDrop = lipDrop, seal = seal, trailer = inShelter, trailerHalfWidth = width / 2, trailerRoof = ls.roof };
            if (docked)
            {
                p.phase = fault ? DockPhase.fault : DockPhase.docked;
                p.lip = atBumpers ? Smooth(0.55, 0.9, open) : 0;
                // the deck lifts while the lip swings out and settles back level once it rests on the trailer's floor
                p.deck = DockGearSpec.LIFT * Math.Sin(Math.PI * Smooth(0.35, 0.95, open));
                p.lamp = Smooth(0.6, 1, open);
                p.lampLit = !fault && p.lamp > 0.98;
                return p;
            }
            if (truck.status == TruckStatus.leaving || truck.status == TruckStatus.inTransit || truck.status == TruckStatus.completed)
            {
                // pulling out: the lip drops the moment the trailer's rear leaves the bumpers; the deck lifts to let it
                // fold and settles as the door comes down; the lamp folds back with the door
                p.phase = DockPhase.departing;
                p.lip = atBumpers ? Smooth(0.85, 1, open) : 0;
                p.deck = DockGearSpec.LIFT * Math.Sin(Math.PI * Smooth(0.4, 0.98, open));
                p.lamp = Smooth(0.6, 1, open);
                return p;
            }
            return new DockPose { phase = truck.status == TruckStatus.docking ? DockPhase.reversing : fault ? DockPhase.fault : DockPhase.expected, seal = seal, trailer = inShelter, trailerHalfWidth = width / 2, trailerRoof = ls.roof };
        }

        /// <summary>
        /// How far a truck's rear stands out from a docked trailer's rear at door `dockX` (m), from its chain points
        /// (front axle first; the last is its rear axle) and the overhang behind that axle; null when the rear is not
        /// lined up with the door (more than half a metre off its middle, or facing away from the wall).
        /// </summary>
        public static double? RearGapAt(IReadOnlyList<Vec2> pts, double rearOverhang, double dockX, double dockWallZ, int dir = 1)
        {
            int n = pts.Count;
            if (n < 2) return null;
            var a = pts[n - 1];
            var b = pts[n - 2];
            double len = Math.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));
            if (len == 0) len = 1;
            // the rear axle, and on from it away from the axle ahead, by the overhang: the rear's middle
            double rx = a.x + ((a.x - b.x) / len) * rearOverhang;
            double rz = a.z + ((a.z - b.z) / len) * rearOverhang;
            // (`dir` says which way the yard lies from the wall: +1 south of it, -1 north of it, the hub's inbound doors)
            if (Math.Abs(rx - dockX) > 0.5 || (dir * (a.z - b.z)) / len > -0.7) return null;
            return Math.Max(0, dir * (rz - dockWallZ) - DockGearSpec.SHELTER_DOCKED);
        }
    }
}
