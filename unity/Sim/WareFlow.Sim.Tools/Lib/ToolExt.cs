using System;
using System.Collections.Generic;

namespace WareFlow.Sim.Tools
{
    /// <summary>Small helpers the tools share.</summary>
    public static class ToolExt
    {
        /// <summary>A sum of whole numbers (the simulation's own Sum is of doubles).</summary>
        public static int ISum<T>(this IEnumerable<T> items, Func<T, int> f)
        {
            int s = 0;
            foreach (var x in items) s += f(x);
            return s;
        }
    }
}
