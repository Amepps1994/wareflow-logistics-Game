using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Layout
{
    public enum BayRow { A, B, C, N1, N2 }

    public sealed class Bay
    {
        /// <summary>
        /// The bay's number, stored on the member of staff while they are on site. Every bay the car park can have is
        /// numbered once (row by row, see BAY_ROWS), so a car stays in its bay when the car park grows.
        /// </summary>
        public int id;
        public BayRow row;
        /// <summary>The car's centre and the way it faces (world yaw, 0 along +x).</summary>
        public double x;
        public double z;
        public double heading;
        /// <summary>Where the driver stands beside the car, on the aisle.</summary>
        public Vec2 front;
    }

    public sealed class CarParkLevelDef
    {
        public int level;
        public string name;
        /// <summary>Bays this level adds.</summary>
        public int bays;
        public double cost;
        public int requiresSize;
        public string blurb;
    }

    public sealed class RoadSpot
    {
        public double x;
        public double z;
        public double heading;
        public Vec2 front;
    }

    /// <summary>
    /// The staff car park (the original `layout/carPark.ts`), south of the office block, and where people park when it
    /// is full. Every member of staff drives in: a car stands in a bay while they are on site, and at a shift change
    /// two crews' cars are there at once. With every bay taken, the next to arrive parks on the public road outside
    /// the gate and walks in through it. Units: metres.
    /// </summary>
    public static class CarPark
    {
        public static readonly List<CarParkLevelDef> CAR_PARK_LEVELS = new List<CarParkLevelDef>
        {
            new CarParkLevelDef { level = 1, name = "Second row", bays = 6, cost = 6000, requiresSize = 1, blurb = "a second row facing the first across an aisle" },
            new CarParkLevelDef { level = 2, name = "North car park", bays = 10, cost = 9000, requiresSize = 2, blurb = "two rows between the office block and the dock lane" },
        };

        sealed class Row
        {
            public double z;
            public double[] xs;
            public double heading;
            public double frontZ;
        }

        /// <summary>The car park's rows: where each row's cars stand and which way they face.</summary>
        static readonly Dictionary<BayRow, Row> ROWS = new Dictionary<BayRow, Row>
        {
            // in front of the office, facing north; the driver stands on the north side
            [BayRow.A] = new Row { z = 31.0, xs = new[] { 34.9, 36.9, 38.9, 40.9, 42.9, 44.9 }, heading = -Math.PI / 2, frontZ = 28.6 },
            // beside the gatehouse, facing north
            [BayRow.C] = new Row { z = 43.5, xs = new[] { 38.0, 40.0, 42.0, 44.0 }, heading = -Math.PI / 2, frontZ = 41.1 },
            // the second row, facing row A across the aisle
            [BayRow.B] = new Row { z = 36.6, xs = new[] { 34.9, 36.9, 38.9, 40.9, 42.9, 44.9 }, heading = Math.PI / 2, frontZ = 34.2 },
            // the north car park: two rows facing each other across an aisle
            [BayRow.N1] = new Row { z = -1.0, xs = new[] { 34.6, 36.7, 38.8, 40.9, 43.0 }, heading = Math.PI / 2, frontZ = -3.75 },
            [BayRow.N2] = new Row { z = -6.5, xs = new[] { 34.6, 36.7, 38.8, 40.9, 43.0 }, heading = -Math.PI / 2, frontZ = -3.75 },
        };

        /// <summary>The rows open at each car park level, in the order bays are taken.</summary>
        static readonly BayRow[][] ROWS_AT =
        {
            new[] { BayRow.A, BayRow.C },
            new[] { BayRow.A, BayRow.B, BayRow.C },
            new[] { BayRow.A, BayRow.B, BayRow.C, BayRow.N1, BayRow.N2 },
        };

        /// <summary>Every row the car park can have, in the order its bays are numbered.</summary>
        static readonly BayRow[] BAY_ROWS = { BayRow.A, BayRow.B, BayRow.C, BayRow.N1, BayRow.N2 };

        /// <summary>The number of each row's first bay.</summary>
        static readonly Dictionary<BayRow, int> FIRST_BAY = FirstBays();

        static Dictionary<BayRow, int> FirstBays()
        {
            var o = new Dictionary<BayRow, int>();
            int n = 0;
            foreach (var row in BAY_ROWS)
            {
                o[row] = n;
                n += ROWS[row].xs.Length;
            }
            return o;
        }

        /// <summary>Where a car stands in a bay (an aisle runs along the fronts).</summary>
        public static class CAR
        {
            public const double length = 4.1;
            public const double width = 1.8;
        }

        static readonly Dictionary<int, List<Bay>> cache = new Dictionary<int, List<Bay>>();

        /// <summary>The bays at a car park level (0 before any upgrade), nearest the warehouse first.</summary>
        public static List<Bay> CarParkBays(double level)
        {
            int lvl = Math.Max(0, Math.Min(CAR_PARK_LEVELS.Count, (int)MathUtil.Round(level)));
            // locked: the game reads it from one thread, the tests from several at once
            lock (cache)
            {
                if (!cache.TryGetValue(lvl, out var bays))
                {
                    bays = new List<Bay>();
                    foreach (var row in ROWS_AT[lvl])
                    {
                        var r = ROWS[row];
                        for (int k = 0; k < r.xs.Length; k++)
                            bays.Add(new Bay { id = FIRST_BAY[row] + k, row = row, x = r.xs[k], z = r.z, heading = r.heading, front = new Vec2(r.xs[k], r.frontZ) });
                    }
                    cache[lvl] = bays;
                }
                return bays;
            }
        }

        /// <summary>A bay by its number at a car park level; null when the car park has no such bay.</summary>
        public static Bay BayAt(double level, int id)
        {
            foreach (var b in CarParkBays(level))
                if (b.id == id) return b;
            return null;
        }

        /// <summary>
        /// The bay a car stood in under the numbering from before the car park kept its bay numbers (1.5.0): without the
        /// second row, row C's bays were numbered straight after row A's.
        /// </summary>
        public static int BayFromBefore(double level, int id)
        {
            int c = ROWS[BayRow.A].xs.Length;
            return MathUtil.Round(level) <= 0 && id >= c && id < c + ROWS[BayRow.C].xs.Length ? FIRST_BAY[BayRow.C] + id - c : id;
        }

        /// <summary>How many bays the car park has at a level.</summary>
        public static int CarParkCapacity(double level) => CarParkBays(level).Count;

        /// <summary>The aisle fronts of each row, for the walkways: a walker joins the aisle here.</summary>
        public static class AISLES
        {
            /// <summary>Row A's fronts run to the footpath junction by the office.</summary>
            public static readonly Vec2 car = new Vec2(33.0, 27.4);
            public static readonly Vec2 B = new Vec2(33.0, 34.2);
            public static readonly Vec2 C = new Vec2(36.6, 41.1);
            public static readonly Vec2 N = new Vec2(33.6, -3.75);
        }

        /// <summary>
        /// Parking on the public road outside the gate, when the car park is full: cars along the kerb east of the
        /// entrance, and where their drivers stand on the pavement before walking in through the gate.
        /// </summary>
        public static class ROAD
        {
            /// <summary>Where the pavement meets the gate (the walkway node).</summary>
            public static readonly Vec2 stand = new Vec2(33.5, 50.4);
            public const double carZ = 52.6;
            public const double standZ = 50.4;
            public static readonly double[] xs = { 35.0, 40.2, 45.4, 50.6, 55.8, 61.0 };
            public const double heading = 0;
        }

        /// <summary>The k-th car parked on the road (they wrap round once the kerb is full).</summary>
        public static RoadSpot RoadSpotAt(int k)
        {
            int n = ROAD.xs.Length;
            double x = ROAD.xs[((k % n) + n) % n];
            return new RoadSpot { x = x, z = ROAD.carZ, heading = ROAD.heading, front = new Vec2(x, ROAD.standZ) };
        }
    }
}
