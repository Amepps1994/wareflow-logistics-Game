using System;
using System.Collections.Generic;

namespace WareFlow.Sim
{
    /// <summary>
    /// Deterministic RNG (mulberry32). The generator state lives inside <see cref="GameState.rng"/> so a saved game
    /// continues with the same random sequence, and the same seed and inputs replay identically at any time scale.
    /// The arithmetic is the TypeScript original's 32-bit integer maths step for step (`| 0`, `Math.imul`, `>>>`),
    /// so a C# run draws the same numbers as the JavaScript game from the same state.
    /// </summary>
    public static class Rng
    {
        public static double NextRandom(GameState state)
        {
            unchecked
            {
                int t = state.rng = state.rng + (int)0x6d2b79f5;
                uint u = (uint)t;
                t = (int)((u ^ (u >> 15)) * (uint)(t | 1));
                u = (uint)t;
                t ^= (int)((uint)t + (u ^ (u >> 7)) * (uint)(t | 61));
                u = (uint)t;
                return (u ^ (u >> 14)) / 4294967296.0;
            }
        }

        /// <summary>Advance a standalone stream (the weather's and the maintenance record's own generators) and return the draw.</summary>
        public static double Next(ref int rng)
        {
            unchecked
            {
                int t = rng = rng + (int)0x6d2b79f5;
                uint u = (uint)t;
                t = (int)((u ^ (u >> 15)) * (uint)(t | 1));
                u = (uint)t;
                t ^= (int)((uint)t + (u ^ (u >> 7)) * (uint)(t | 61));
                u = (uint)t;
                return (u ^ (u >> 14)) / 4294967296.0;
            }
        }

        public static double Rand(GameState s, double lo = 0, double hi = 1) => lo + (hi - lo) * NextRandom(s);

        public static int RandInt(GameState s, int lo, int hi) => (int)Math.Floor(Rand(s, lo, hi + 1));

        public static bool Chance(GameState s, double p) => NextRandom(s) < p;

        public static T Pick<T>(GameState s, IReadOnlyList<T> items) => items[(int)Math.Floor(NextRandom(s) * items.Count)];

        public static T WeightedPick<T>(GameState s, IReadOnlyList<T> items, Func<T, double> weight)
        {
            double total = 0;
            for (int i = 0; i < items.Count; i++) total += Math.Max(0, weight(items[i]));
            if (total <= 0) return Pick(s, items);
            double r = NextRandom(s) * total;
            for (int i = 0; i < items.Count; i++)
            {
                r -= Math.Max(0, weight(items[i]));
                if (r <= 0) return items[i];
            }
            return items[items.Count - 1];
        }
    }
}
