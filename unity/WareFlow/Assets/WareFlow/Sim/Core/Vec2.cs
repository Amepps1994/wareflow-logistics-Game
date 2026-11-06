using System;
using Newtonsoft.Json;

namespace WareFlow.Sim
{
    /// <summary>
    /// A point or direction on the site plan: +x east, +z south (metres). The TypeScript game's `Vec2` is a plain
    /// `{x, z}` object; here it is a struct, so a point in a list is replaced (`pts[i] = p`) rather than written through.
    /// Serialised as `{"x": .., "z": ..}` like the original, so saves match.
    /// </summary>
    [Serializable]
    public struct Vec2 : IEquatable<Vec2>
    {
        public double x;
        public double z;

        public Vec2(double x, double z)
        {
            this.x = x;
            this.z = z;
        }

        public static readonly Vec2 Zero = new Vec2(0, 0);
        public static readonly Vec2 East = new Vec2(1, 0);

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.x + b.x, a.z + b.z);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.x - b.x, a.z - b.z);
        public static Vec2 operator *(Vec2 a, double s) => new Vec2(a.x * s, a.z * s);
        public static Vec2 operator *(double s, Vec2 a) => new Vec2(a.x * s, a.z * s);
        public static Vec2 operator -(Vec2 a) => new Vec2(-a.x, -a.z);
        public static bool operator ==(Vec2 a, Vec2 b) => a.x == b.x && a.z == b.z;
        public static bool operator !=(Vec2 a, Vec2 b) => !(a == b);

        public bool Equals(Vec2 other) => x == other.x && z == other.z;
        public override bool Equals(object obj) => obj is Vec2 v && Equals(v);
        public override int GetHashCode() => unchecked(x.GetHashCode() * 397 ^ z.GetHashCode());
        public override string ToString() => $"({x:0.##}, {z:0.##})";

        /// <summary>`{ ...p }` in the original: a struct copies on assignment, so this is here for readability only.</summary>
        public Vec2 Copy() => this;
    }
}
