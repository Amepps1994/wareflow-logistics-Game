using System;

namespace WareFlow.Sim
{
    /// <summary>
    /// The maths functions the TypeScript game gets from V8, rewritten so the C# simulation computes the very same
    /// doubles: V8 implements Math.sin, cos, atan, atan2 and exp with fdlibm (Sun's freely distributable libm), and
    /// Math.hypot with its own scaled Kahan sum, while .NET calls the C runtime, which differs in the last bit for a few
    /// per cent of inputs (measured on this PC against Node 26 over 20,000 inputs each: sin 2.5%, atan2 17%, exp 9%, a
    /// naive hypot 38%; these ports: none). One bit is enough to send a forklift round a junction a tick later and the
    /// whole run apart, so the simulation uses these everywhere, and gets the same numbers on every machine Unity runs
    /// on as a bonus. Arguments beyond 2^19·π/2 for sin and cos (which no heading reaches) fall back to the runtime's.
    /// </summary>
    public static class JsMath
    {
        static int Hi(double x) => (int)(BitConverter.DoubleToInt64Bits(x) >> 32);
        static uint Lo(double x) => (uint)BitConverter.DoubleToInt64Bits(x);
        static double Words(int hi, uint lo) => BitConverter.Int64BitsToDouble(((long)hi << 32) | lo);
        static double WithLo(double x, uint lo) => Words(Hi(x), lo);
        static double WithHi(double x, int hi) => Words(hi, Lo(x));

        // ---------------------------------------------------------------------------------------------------------
        // hypot: V8's builtin (math.tq MathHypot)
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>JavaScript's Math.hypot(a, b): normalised by the larger and summed with Kahan compensation, as V8 does.</summary>
        public static double Hypot(double a, double b)
        {
            if (double.IsInfinity(a) || double.IsInfinity(b)) return double.PositiveInfinity;
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            a = Math.Abs(a);
            b = Math.Abs(b);
            double max = a > b ? a : b;
            if (max == 0) return 0;
            double sum = 0, comp = 0;
            double n = a / max;
            double summand = n * n - comp;
            double pre = sum + summand;
            comp = (pre - sum) - summand;
            sum = pre;
            n = b / max;
            summand = n * n - comp;
            pre = sum + summand;
            sum = pre;
            return Math.Sqrt(sum) * max;
        }

        /// <summary>JavaScript's Math.hypot(a, b, c).</summary>
        public static double Hypot(double a, double b, double c)
        {
            if (double.IsInfinity(a) || double.IsInfinity(b) || double.IsInfinity(c)) return double.PositiveInfinity;
            if (double.IsNaN(a) || double.IsNaN(b) || double.IsNaN(c)) return double.NaN;
            a = Math.Abs(a);
            b = Math.Abs(b);
            c = Math.Abs(c);
            double max = a;
            if (b > max) max = b;
            if (c > max) max = c;
            if (max == 0) return 0;
            double sum = 0, comp = 0;
            foreach (double v in new[] { a, b, c })
            {
                double n = v / max;
                double summand = n * n - comp;
                double pre = sum + summand;
                comp = (pre - sum) - summand;
                sum = pre;
            }
            return Math.Sqrt(sum) * max;
        }

        /// <summary>JavaScript's Math.round: the nearest integer, halves towards +∞ (V8: ceil, then one less if that overshot by more than a half).</summary>
        public static double Round(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return x;
            double c = Math.Ceiling(x);
            return c - 0.5 > x ? c - 1.0 : c;
        }

        // ---------------------------------------------------------------------------------------------------------
        // exp (fdlibm e_exp.c, as in V8's ieee754.cc)
        // ---------------------------------------------------------------------------------------------------------

        static readonly double[] halF = { 0.5, -0.5 };
        static readonly double[] ln2HI = { 6.93147180369123816490e-01, -6.93147180369123816490e-01 };
        static readonly double[] ln2LO = { 1.90821492927058770002e-10, -1.90821492927058770002e-10 };
        const double o_threshold = 7.09782712893383973096e+02;
        const double u_threshold = -7.45133219101941108420e+02;
        const double invln2 = 1.44269504088896338700e+00;
        const double P1 = 1.66666666666666019037e-01;
        const double P2 = -2.77777777770155933842e-03;
        const double P3 = 6.61375632143793436117e-05;
        const double P4 = -1.65339022054652515390e-06;
        const double P5 = 4.13813679705723846039e-08;
        const double E = 2.718281828459045;
        const double huge = 1.0e+300;
        const double twom1000 = 9.33263618503218878990e-302;
        const double two1023 = 8.988465674311579539e307;

        public static double Exp(double x)
        {
            double y, hi = 0.0, lo = 0.0, c, t, twopk;
            int k = 0;
            uint hx = (uint)Hi(x);
            int xsb = (int)((hx >> 31) & 1);
            hx &= 0x7FFFFFFF;

            if (hx >= 0x40862E42)
            {
                if (hx >= 0x7FF00000)
                {
                    uint lx = Lo(x);
                    if (((hx & 0xFFFFF) | lx) != 0) return x + x;
                    return xsb == 0 ? x : 0.0;
                }
                if (x > o_threshold) return double.PositiveInfinity;
                if (x < u_threshold) return 0.0;
            }

            if (hx > 0x3FD62E42)
            {
                if (hx < 0x3FF0A2B2)
                {
                    if (x == 1.0) return E;
                    hi = x - ln2HI[xsb];
                    lo = ln2LO[xsb];
                    k = 1 - xsb - xsb;
                }
                else
                {
                    k = (int)(invln2 * x + halF[xsb]);
                    t = k;
                    hi = x - t * ln2HI[0];
                    lo = t * ln2LO[0];
                }
                x = hi - lo;
            }
            else if (hx < 0x3E300000)
            {
                if (huge + x > 1.0) return 1.0 + x;
            }
            else
            {
                k = 0;
            }

            t = x * x;
            if (k >= -1021) twopk = Words(0x3FF00000 + (k << 20), 0);
            else twopk = Words(0x3FF00000 + ((k + 1000) << 20), 0);
            c = x - t * (P1 + t * (P2 + t * (P3 + t * (P4 + t * P5))));
            if (k == 0) return 1.0 - ((x * c) / (c - 2.0) - x);
            y = 1.0 - ((lo - (x * c) / (2.0 - c)) - hi);
            if (k >= -1021)
            {
                if (k == 1024) return y * 2.0 * two1023;
                return y * twopk;
            }
            return y * twopk * twom1000;
        }

        // ---------------------------------------------------------------------------------------------------------
        // atan, atan2 (fdlibm s_atan.c, e_atan2.c)
        // ---------------------------------------------------------------------------------------------------------

        static readonly double[] atanhi = { 4.63647609000806093515e-01, 7.85398163397448278999e-01, 9.82793723247329054082e-01, 1.57079632679489655800e+00 };
        static readonly double[] atanlo = { 2.26987774529616870924e-17, 3.06161699786838301793e-17, 1.39033110312309984516e-17, 6.12323399573676603587e-17 };
        static readonly double[] aT =
        {
            3.33333333333329318027e-01, -1.99999999998764832476e-01, 1.42857142725034663711e-01, -1.11111104054623557880e-01,
            9.09088713343650656196e-02, -7.69187620504482999495e-02, 6.66107313738753120669e-02, -5.83357013379057348645e-02,
            4.97687799461593236017e-02, -3.65315727442169155270e-02, 1.62858201153657823623e-02,
        };

        public static double Atan(double x)
        {
            double w, s1, s2, z;
            int ix, hx, id;
            hx = Hi(x);
            ix = hx & 0x7FFFFFFF;
            if (ix >= 0x44100000)
            {
                uint low = Lo(x);
                if (ix > 0x7FF00000 || (ix == 0x7FF00000 && low != 0)) return x + x;
                return hx > 0 ? atanhi[3] + atanlo[3] : -atanhi[3] - atanlo[3];
            }
            if (ix < 0x3FDC0000)
            {
                if (ix < 0x3E400000)
                {
                    if (huge + x > 1.0) return x;
                }
                id = -1;
            }
            else
            {
                x = Math.Abs(x);
                if (ix < 0x3FF30000)
                {
                    if (ix < 0x3FE60000)
                    {
                        id = 0;
                        x = (2.0 * x - 1.0) / (2.0 + x);
                    }
                    else
                    {
                        id = 1;
                        x = (x - 1.0) / (x + 1.0);
                    }
                }
                else
                {
                    if (ix < 0x40038000)
                    {
                        id = 2;
                        x = (x - 1.5) / (1.0 + 1.5 * x);
                    }
                    else
                    {
                        id = 3;
                        x = -1.0 / x;
                    }
                }
            }
            z = x * x;
            w = z * z;
            s1 = z * (aT[0] + w * (aT[2] + w * (aT[4] + w * (aT[6] + w * (aT[8] + w * aT[10])))));
            s2 = w * (aT[1] + w * (aT[3] + w * (aT[5] + w * (aT[7] + w * aT[9]))));
            if (id < 0) return x - x * (s1 + s2);
            z = atanhi[id] - ((x * (s1 + s2) - atanlo[id]) - x);
            return hx < 0 ? -z : z;
        }

        const double pi_o_4 = 7.8539816339744827900E-01;
        const double pi_o_2 = 1.5707963267948965580E+00;
        const double pi = 3.1415926535897931160E+00;
        const double pi_lo = 1.2246467991473531772E-16;
        const double tiny = 1.0e-300;

        public static double Atan2(double y, double x)
        {
            if (double.IsNaN(x) || double.IsNaN(y)) return x + y;
            double z;
            int k, m, hx, hy, ix, iy;
            uint lx, ly;
            hx = Hi(x);
            lx = Lo(x);
            ix = hx & 0x7FFFFFFF;
            hy = Hi(y);
            ly = Lo(y);
            iy = hy & 0x7FFFFFFF;
            if (((hx - 0x3FF00000) | (int)lx) == 0) return Atan(y);
            m = ((hy >> 31) & 1) | ((hx >> 30) & 2);

            if ((iy | (int)ly) == 0)
            {
                switch (m)
                {
                    case 0:
                    case 1: return y;
                    case 2: return pi + tiny;
                    default: return -pi - tiny;
                }
            }
            if ((ix | (int)lx) == 0) return hy < 0 ? -pi_o_2 - tiny : pi_o_2 + tiny;

            if (ix == 0x7FF00000)
            {
                if (iy == 0x7FF00000)
                {
                    switch (m)
                    {
                        case 0: return pi_o_4 + tiny;
                        case 1: return -pi_o_4 - tiny;
                        case 2: return 3.0 * pi_o_4 + tiny;
                        default: return -3.0 * pi_o_4 - tiny;
                    }
                }
                switch (m)
                {
                    case 0: return 0.0;
                    case 1: return -0.0;
                    case 2: return pi + tiny;
                    default: return -pi - tiny;
                }
            }
            if (iy == 0x7FF00000) return hy < 0 ? -pi_o_2 - tiny : pi_o_2 + tiny;

            k = (iy - ix) >> 20;
            if (k > 60)
            {
                z = pi_o_2 + 0.5 * pi_lo;
                m &= 1;
            }
            else if (hx < 0 && k < -60) z = 0.0;
            else z = Atan(Math.Abs(y / x));
            switch (m)
            {
                case 0: return z;
                case 1: return -z;
                case 2: return pi - (z - pi_lo);
                default: return (z - pi_lo) - pi;
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // sin, cos (fdlibm s_sin.c, s_cos.c, k_sin.c, k_cos.c, e_rem_pio2.c for |x| ≤ 2^19·π/2)
        // ---------------------------------------------------------------------------------------------------------

        const double S1 = -1.66666666666666324348e-01;
        const double S2 = 8.33333333332248946124e-03;
        const double S3 = -1.98412698298579493134e-04;
        const double S4 = 2.75573137070700676789e-06;
        const double S5 = -2.50507602534068634195e-08;
        const double S6 = 1.58969099521155010221e-10;

        static double KernelSin(double x, double y, int iy)
        {
            int ix = Hi(x) & 0x7FFFFFFF;
            if (ix < 0x3E400000)
            {
                if ((int)x == 0) return x;
            }
            double z = x * x;
            double v = z * x;
            double r = S2 + z * (S3 + z * (S4 + z * (S5 + z * S6)));
            if (iy == 0) return x + v * (S1 + z * r);
            return x - ((z * (0.5 * y - v * r) - y) - v * S1);
        }

        const double C1 = 4.16666666666666019037e-02;
        const double C2 = -1.38888888888741095749e-03;
        const double C3 = 2.48015872894767294178e-05;
        const double C4 = -2.75573143513906633035e-07;
        const double C5 = 2.08757232129817482790e-09;
        const double C6 = -1.13596475577881948265e-11;

        static double KernelCos(double x, double y)
        {
            int ix = Hi(x) & 0x7FFFFFFF;
            if (ix < 0x3E400000)
            {
                if ((int)x == 0) return 1.0;
            }
            double z = x * x;
            double r = z * (C1 + z * (C2 + z * (C3 + z * (C4 + z * (C5 + z * C6)))));
            if (ix < 0x3FD33333) return 1.0 - (0.5 * z - (z * r - x * y));
            double qx = ix > 0x3FE90000 ? 0.28125 : Words(ix - 0x00200000, 0);
            double iz = 0.5 * z - qx;
            double a = 1.0 - qx;
            return a - (iz - (z * r - x * y));
        }

        static readonly int[] npio2_hw =
        {
            0x3FF921FB, 0x400921FB, 0x4012D97C, 0x401921FB, 0x401F6A7A, 0x4022D97C, 0x4025FDBB, 0x402921FB,
            0x402C463A, 0x402F6A7A, 0x4031475C, 0x4032D97C, 0x40346B9C, 0x4035FDBB, 0x40378FDB, 0x403921FB,
            0x403AB41B, 0x403C463A, 0x403DD85A, 0x403F6A7A, 0x40407E4C, 0x4041475C, 0x4042106C, 0x4042D97C,
            0x4043A28C, 0x40446B9C, 0x404534AC, 0x4045FDBB, 0x4046C6CB, 0x40478FDB, 0x404858EB, 0x404921FB,
        };

        const double invpio2 = 6.36619772367581382433e-01;
        const double pio2_1 = 1.57079632673412561417e+00;
        const double pio2_1t = 6.07710050650619224932e-11;
        const double pio2_2 = 6.07710050630396597660e-11;
        const double pio2_2t = 2.02226624879595063154e-21;
        const double pio2_3 = 2.02226624871116645580e-21;
        const double pio2_3t = 8.47842766036889956997e-32;

        /// <summary>x reduced by multiples of π/2 into y0 + y1, |y| ≤ π/4; returns the multiple, or int.MinValue past the medium range.</summary>
        static int RemPio2(double x, out double y0, out double y1)
        {
            double z, w, t, r, fn;
            int i, j, n, ix, hx;
            hx = Hi(x);
            ix = hx & 0x7FFFFFFF;
            if (ix <= 0x3FE921FB)
            {
                y0 = x;
                y1 = 0;
                return 0;
            }
            if (ix < 0x4002D97C)
            {
                if (hx > 0)
                {
                    z = x - pio2_1;
                    if (ix != 0x3FF921FB)
                    {
                        y0 = z - pio2_1t;
                        y1 = (z - y0) - pio2_1t;
                    }
                    else
                    {
                        z -= pio2_2;
                        y0 = z - pio2_2t;
                        y1 = (z - y0) - pio2_2t;
                    }
                    return 1;
                }
                z = x + pio2_1;
                if (ix != 0x3FF921FB)
                {
                    y0 = z + pio2_1t;
                    y1 = (z - y0) + pio2_1t;
                }
                else
                {
                    z += pio2_2;
                    y0 = z + pio2_2t;
                    y1 = (z - y0) + pio2_2t;
                }
                return -1;
            }
            if (ix <= 0x413921FB)
            {
                t = Math.Abs(x);
                n = (int)(t * invpio2 + 0.5);
                fn = n;
                r = t - fn * pio2_1;
                w = fn * pio2_1t;
                if (n < 32 && ix != npio2_hw[n - 1])
                {
                    y0 = r - w;
                }
                else
                {
                    j = ix >> 20;
                    y0 = r - w;
                    uint high = (uint)Hi(y0);
                    i = j - (int)((high >> 20) & 0x7FF);
                    if (i > 16)
                    {
                        t = r;
                        w = fn * pio2_2;
                        r = t - w;
                        w = fn * pio2_2t - ((t - r) - w);
                        y0 = r - w;
                        high = (uint)Hi(y0);
                        i = j - (int)((high >> 20) & 0x7FF);
                        if (i > 49)
                        {
                            t = r;
                            w = fn * pio2_3;
                            r = t - w;
                            w = fn * pio2_3t - ((t - r) - w);
                            y0 = r - w;
                        }
                    }
                }
                y1 = (r - y0) - w;
                if (hx < 0)
                {
                    y0 = -y0;
                    y1 = -y1;
                    return -n;
                }
                return n;
            }
            y0 = y1 = 0;
            return int.MinValue;
        }

        public static double Sin(double x)
        {
            int ix = Hi(x) & 0x7FFFFFFF;
            if (ix <= 0x3FE921FB) return KernelSin(x, 0.0, 0);
            if (ix >= 0x7FF00000) return x - x;
            int n = RemPio2(x, out double y0, out double y1);
            if (n == int.MinValue) return Math.Sin(x);
            switch (n & 3)
            {
                case 0: return KernelSin(y0, y1, 1);
                case 1: return KernelCos(y0, y1);
                case 2: return -KernelSin(y0, y1, 1);
                default: return -KernelCos(y0, y1);
            }
        }

        public static double Cos(double x)
        {
            int ix = Hi(x) & 0x7FFFFFFF;
            if (ix <= 0x3FE921FB) return KernelCos(x, 0.0);
            if (ix >= 0x7FF00000) return x - x;
            int n = RemPio2(x, out double y0, out double y1);
            if (n == int.MinValue) return Math.Cos(x);
            switch (n & 3)
            {
                case 0: return KernelCos(y0, y1);
                case 1: return -KernelSin(y0, y1, 1);
                case 2: return -KernelCos(y0, y1);
                default: return KernelSin(y0, y1, 1);
            }
        }

        // ---------------------------------------------------------------------------------------------------------
        // pow: the platform's, as V8's on Windows (fdlibm's e_pow.c disagreed with Node on 10% of inputs, the C
        // runtime's on 0.04%, all in the last bit)
        // ---------------------------------------------------------------------------------------------------------

        /// <summary>JavaScript's Math.pow: the C runtime's, with the language's own NaN cases.</summary>
        public static double Pow(double x, double y)
        {
            if (double.IsNaN(y)) return double.NaN;
            if (double.IsInfinity(y) && (x == 1 || x == -1)) return double.NaN;
            return Math.Pow(x, y);
        }
    }
}
