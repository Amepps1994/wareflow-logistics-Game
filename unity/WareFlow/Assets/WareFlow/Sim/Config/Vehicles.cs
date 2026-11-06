using System.Collections.Generic;

namespace WareFlow.Sim.Config
{
    /// <summary>
    /// Trucks are simulated as a chain of axle points (front axle first). The lead point follows a path; the others
    /// are dragged behind it like a trailer, which gives natural cornering for rigid trucks and articulated semis alike.
    /// </summary>
    public sealed class TruckSpec
    {
        public TruckKind kind;
        public string label;
        /// <summary>Distances between consecutive chain points (front axle → … → rear axle).</summary>
        public double[] links;
        public double frontOverhang;
        public double rearOverhang;
        public double width;
        /// <summary>[least, most] pallets a truck of this kind carries.</summary>
        public int[] capacity;
        /// <summary>Overall length bumper to bumper.</summary>
        public double length;
    }

    public static class Vehicles
    {
        static TruckSpec Spec(TruckKind kind, string label, double[] links, double front, double rear, double width, int[] capacity)
        {
            double sum = 0;
            foreach (var l in links) sum += l;
            return new TruckSpec { kind = kind, label = label, links = links, frontOverhang = front, rearOverhang = rear, width = width, capacity = capacity, length = front + rear + sum };
        }

        public static readonly Dictionary<TruckKind, TruckSpec> TRUCK_SPECS = new Dictionary<TruckKind, TruckSpec>
        {
            [TruckKind.van] = Spec(TruckKind.van, "Van", new[] { 3.1 }, 1.0, 1.5, 2.25, new[] { 3, 5 }),
            [TruckKind.box] = Spec(TruckKind.box, "Lorry", new[] { 4.7 }, 1.3, 2.2, 2.5, new[] { 6, 10 }),
            [TruckKind.semi] = Spec(TruckKind.semi, "Artic", new[] { 3.4, 8.6 }, 1.25, 1.45, 2.55, new[] { 12, 18 }),
        };

        public static double ChainLength(TruckKind kind)
        {
            double sum = 0;
            foreach (var l in TRUCK_SPECS[kind].links) sum += l;
            return sum;
        }
    }
}
