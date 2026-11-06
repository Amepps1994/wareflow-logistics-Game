using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using WareFlow.Sim;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>JsMath computes the very doubles Node 26's V8 does (Fixtures/math-ts.json, from math-dump.mjs).</summary>
    public class JsMathTests
    {
        static JToken M => Fixture.Load("math-ts.json");

        /// <summary>A number from the fixture: JSON has no -0, so the dump writes it as the string "-0".</summary>
        static double N(JToken t) => t.Type == JTokenType.String && (string)t == "-0" ? -0.0 : (double)t;

        static void Check(string fn, Func<double[], double> port, int args)
        {
            int bad = 0;
            var first = new List<string>();
            foreach (JArray r in (JArray)M[fn])
            {
                var a = new double[r.Count];
                for (int i = 0; i < r.Count; i++) a[i] = N(r[i]);
                double want = a[args];
                double got = port(a);
                bool same = want == got && (want != 0 || (1 / want) == (1 / got)) || (double.IsNaN(want) && double.IsNaN(got));
                if (!same)
                {
                    bad++;
                    if (first.Count < 5) first.Add($"{fn}({string.Join(", ", r)}) = {got:R}, V8 {want:R}");
                }
            }
            Assert.True(bad == 0, $"{bad} of {((JArray)M[fn]).Count} differ: {string.Join("; ", first)}");
        }

        [Fact] public void Sin() => Check("sin", r => JsMath.Sin(r[0]), 1);
        [Fact] public void Cos() => Check("cos", r => JsMath.Cos(r[0]), 1);
        [Fact] public void Atan2() => Check("atan2", r => JsMath.Atan2(r[0], r[1]), 2);
        [Fact] public void Exp() => Check("exp", r => JsMath.Exp(r[0]), 1);
        [Fact] public void Hypot() => Check("hypot", r => JsMath.Hypot(r[0], r[1]), 2);
        [Fact] public void Hypot3() => Check("hypot3", r => JsMath.Hypot(r[0], r[1], r[2]), 3);
        [Fact] public void Round() => Check("round", r => JsMath.Round(r[0]), 1);
    }
}
