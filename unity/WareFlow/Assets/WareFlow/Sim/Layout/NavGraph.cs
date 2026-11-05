using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Layout
{
    /// <summary>Where a side lane (dock lane, rack aisle, charging lane, cold room) meets the cross aisle.</summary>
    public sealed class Mouth
    {
        public string zone;
        public double x;
        /// <summary>Only one forklift at a time may be inside the zone beyond.</summary>
        public bool locked;
    }

    /// <summary>
    /// Forklift navigation over the warehouse lane graph (the original `pathfinding/navGraph.ts`). The graph is a
    /// handful of lanes: one shared east–west cross aisle ("main"), and dead-end spurs for dock lanes, rack aisles, the
    /// charging lane, cold room and hazard cage. A* with a straight-line heuristic is plenty for ~150 nodes.
    /// </summary>
    public static class NavGraph
    {
        struct OpenItem
        {
            public string id;
            public double f;
        }

        public static List<string> FindPath(SiteLayout layout, string from, string to)
        {
            if (from == to) return new List<string> { from };
            var nodes = layout.nodes;
            var adj = layout.adj;
            var goal = nodes[to];
            if (goal == null || nodes[from] == null) return null;
            var g = new Dictionary<string, double> { [from] = 0 };
            var came = new Dictionary<string, string>();
            var open = new List<OpenItem> { new OpenItem { id = from, f = 0 } };
            var closed = new HashSet<string>();
            while (open.Count > 0)
            {
                // small graph: linear scan for the best node is fine
                int bi = 0;
                for (int i = 1; i < open.Count; i++) if (open[i].f < open[bi].f) bi = i;
                var cur = open[bi];
                open.RemoveAt(bi);
                if (cur.id == to)
                {
                    var path = new List<string> { to };
                    string c = to;
                    while (came.TryGetValue(c, out var p))
                    {
                        c = p;
                        path.Add(c);
                    }
                    path.Reverse();
                    return path;
                }
                if (closed.Contains(cur.id)) continue;
                closed.Add(cur.id);
                if (!adj.TryGetValue(cur.id, out var edges)) continue;
                foreach (var e in edges)
                {
                    if (closed.Contains(e.to)) continue;
                    double ng = g[cur.id] + e.cost;
                    if (ng < (g.TryGetValue(e.to, out var old) ? old : double.PositiveInfinity))
                    {
                        g[e.to] = ng;
                        came[e.to] = cur.id;
                        var n = nodes[e.to];
                        open.Add(new OpenItem { id = e.to, f = ng + MathUtil.Hypot(n.x - goal.x, n.z - goal.z) });
                    }
                }
            }
            return null;
        }

        /// <summary>Nearest graph node to a position (optionally restricted to a zone).</summary>
        public static NavNode NearestNode(SiteLayout layout, double x, double z, string zone = null)
        {
            NavNode best = null;
            double bd = double.PositiveInfinity;
            foreach (var n in layout.nodes.ValuesInPlace)
            {
                if (zone != null && n.zone != zone) continue;
                double d = (n.x - x) * (n.x - x) + (n.z - z) * (n.z - z);
                if (d < bd)
                {
                    bd = d;
                    best = n;
                }
            }
            if (best != null) return best;
            foreach (var n in layout.nodes.ValuesInPlace) return n;
            return null;
        }

        /// <summary>Zones that only one forklift may occupy at a time.</summary>
        public static bool IsLockedZone(string zone) =>
            zone.StartsWith("dock:", StringComparison.Ordinal) || zone.StartsWith("aisle:", StringComparison.Ordinal) || zone == "cold" || zone == "hazard" || zone == "sort" || zone == "sort2" || zone == "hold";

        /// <summary>
        /// The cross aisle's junctions with side lanes, west to east. A forklift standing still on the cross aisle must
        /// keep its body clear of every one of them, or it blocks whoever is driving out of that lane.
        /// </summary>
        public static List<Mouth> Mouths(SiteLayout layout)
        {
            if (layout.mouthsCache != null) return layout.mouthsCache;
            var seen = new OrderedMap<Mouth>();
            foreach (var n in layout.nodes.ValuesInPlace)
            {
                if (n.zone == "main" || n.entry == null || seen.ContainsKey(n.zone)) continue;
                var e = layout.nodes[n.entry];
                if (e == null || e.zone != "main") continue;
                seen[n.zone] = new Mouth { zone = n.zone, x = e.x, locked = IsLockedZone(n.zone) };
            }
            var o = seen.Values;
            o.Sort((a, b) => a.x.CompareTo(b.x));
            layout.mouthsCache = o;
            return o;
        }

        /// <summary>The cross-aisle node a zone is entered from (following a spur off a spur, like the hazard cage).</summary>
        public static string MainEntry(SiteLayout layout, string nodeId)
        {
            var n = layout.nodes[nodeId];
            for (int guard = 0; n != null && n.zone != "main" && guard < 4; guard++) n = n.entry != null ? layout.nodes[n.entry] : null;
            return n != null && n.zone == "main" ? n.id : null;
        }

        /// <summary>Sum of edge lengths along a node path.</summary>
        public static double PathLength(SiteLayout layout, List<string> ids)
        {
            double d = 0;
            for (int i = 1; i < ids.Count; i++)
            {
                var a = layout.nodes[ids[i - 1]];
                var b = layout.nodes[ids[i]];
                d += MathUtil.Hypot(a.x - b.x, a.z - b.z);
            }
            return d;
        }

        /// <summary>
        /// Turn a node path into a drivable polyline. Segments on the shared cross aisle are shifted to the right-hand
        /// side of travel so forklifts going opposite ways pass each other instead of meeting head-on.
        /// </summary>
        public static List<Vec2> NodesToPolyline(SiteLayout layout, List<string> ids, double laneOffset)
        {
            var pts = LanePoints(layout, ids, laneOffset);
            var o = new List<Vec2>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
                if (i == 0 || MathUtil.Hypot(pts[i].x - pts[i - 1].x, pts[i].z - pts[i - 1].z) > 0.01) o.Add(pts[i]);
            return o;
        }

        /// <summary>One point per node of the path, cross-aisle nodes shifted to the right-hand lane (see NodesToPolyline).</summary>
        public static List<Vec2> LanePoints(SiteLayout layout, List<string> ids, double laneOffset)
        {
            var o = new List<Vec2>(ids.Count);
            for (int i = 0; i < ids.Count; i++)
            {
                var n = layout.nodes[ids[i]];
                double ox = 0;
                double oz = 0;
                if (n.zone == "main")
                {
                    var next = i + 1 < ids.Count ? layout.nodes[ids[i + 1]] : null;
                    var prev = i > 0 ? layout.nodes[ids[i - 1]] : null;
                    double dx = 0;
                    double dz = 0;
                    if (next != null && next.zone == "main")
                    {
                        dx = next.x - n.x;
                        dz = next.z - n.z;
                    }
                    else if (prev != null && prev.zone == "main")
                    {
                        dx = n.x - prev.x;
                        dz = n.z - prev.z;
                    }
                    double l = MathUtil.Hypot(dx, dz);
                    if (l > 1e-6)
                    {
                        // right-hand side of the travel direction
                        ox = (-dz / l) * laneOffset;
                        oz = (dx / l) * laneOffset;
                    }
                }
                o.Add(new Vec2(n.x + ox, n.z + oz));
            }
            return o;
        }
    }
}
