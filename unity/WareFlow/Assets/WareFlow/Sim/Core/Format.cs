using System;
using System.Globalization;
using System.Numerics;
using WareFlow.Sim.Config;

namespace WareFlow.Sim
{
    /// <summary>Number, money and game-clock formatting (the original `utils/format.ts`), en-US as the game shows them.</summary>
    public static class Format
    {
        static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

        public static string FmtInt(double n) => MathUtil.Round(n).ToString("N0", EnUs);

        /// <summary>
        /// `Intl.NumberFormat('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 })`: ICU rounds the shortest
        /// decimal form of the number half away from zero (12.25 → "12.3"), where .NET's "N1" rounds a tie to even.
        /// </summary>
        public static string Fmt1(double n)
        {
            if (!Js.Finite(n) || Math.Abs(n) >= 1e27) return n.ToString("N1", EnUs);
            var d = decimal.Parse(Math.Abs(n).ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
            return (n < 0 ? "-" : "") + Math.Round(d, 1, MidpointRounding.AwayFromZero).ToString("N1", EnUs);
        }

        public static string FmtMoney(double n, bool sign = false, bool compact = false)
        {
            string sgn = n < 0 ? "−" : sign && n > 0 ? "+" : "";
            double abs = Math.Abs(n);
            if (compact && abs >= 10000)
            {
                double k = abs / 1000;
                return $"{sgn}${(k >= 100 ? FmtInt(k) : Fmt1(k))}k";
            }
            return $"{sgn}${FmtInt(abs)}";
        }

        public static string FmtPct(double n, int digits = 1) => ToFixed(n, digits) + "%";

        public static string FmtSigned(double n, int digits = 0)
        {
            string v = digits > 0 ? ToFixed(n, digits) : MathUtil.Round(n).ToString(CultureInfo.InvariantCulture);
            return n > 0 ? "+" + v : n < 0 ? "−" + v.Replace("-", "") : v;
        }

        /// <summary>
        /// JavaScript's `Number.prototype.toFixed`, exactly: the integer n nearest to x × 10^digits for the double's exact
        /// value, the larger n on a tie (28.25 → "28.3", 2.5 → "3"), and no sign on −0. (.NET's "F" format rounds an
        /// exact tie to even, "28.2" and "2", and writes "-0.0".)
        /// </summary>
        public static string ToFixed(double n, int digits)
        {
            if (double.IsNaN(n)) return "NaN";
            if (double.IsInfinity(n) || Math.Abs(n) >= 1e21) return Js.S(n);
            string sign = "";
            if (n < 0)
            {
                sign = "-";
                n = -n;
            }
            string m = ScaledRound(n, digits).ToString(CultureInfo.InvariantCulture);
            if (digits > 0)
            {
                if (m.Length <= digits) m = new string('0', digits + 1 - m.Length) + m;
                m = m.Substring(0, m.Length - digits) + "." + m.Substring(m.Length - digits);
            }
            return sign + m;
        }

        /// <summary>The whole number nearest to x × 10^f (x ≥ 0) for x's exact binary value; a tie goes up.</summary>
        static BigInteger ScaledRound(double x, int f)
        {
            long bits = BitConverter.DoubleToInt64Bits(x);
            int exp = (int)((bits >> 52) & 0x7FF);
            long man = bits & 0xFFFFFFFFFFFFFL;
            if (exp == 0) exp = 1;
            else man |= 1L << 52;
            int e = exp - 1075;
            var num = new BigInteger(man) * BigInteger.Pow(10, f);
            if (e >= 0) return num << e;
            var den = BigInteger.One << -e;
            var q = BigInteger.DivRem(num, den, out var r);
            if (r * 2 >= den) q += 1;
            return q;
        }

        /// <summary>Game clock for a sim time: "09:40".</summary>
        public static string ClockString(double simTime)
        {
            double total = Balance.SHIFT_START_HOUR * 3600 + simTime * Balance.GAME_SECONDS_PER_SIM_SECOND;
            double day = Math.Floor(total / 86400);
            double secs = total - day * 86400;
            int h = (int)Math.Floor(secs / 3600);
            int m = (int)Math.Floor((secs % 3600) / 60);
            return $"{h:00}:{m:00}";
        }

        /// <summary>
        /// Sentinel for "this moment has not happened yet" in sim-time fields. Times before the shift started are
        /// negative (the opening scenario has trucks that checked in at 07:44), so -1 cannot be used to mean "unset".
        /// </summary>
        public const double NOT_SET = -1e9;

        public static bool IsSet(double t) => t > NOT_SET / 2;

        /// <summary>Game day number (1-based) for a sim time.</summary>
        public static int DayOf(double simTime)
        {
            double total = Balance.SHIFT_START_HOUR * 3600 + simTime * Balance.GAME_SECONDS_PER_SIM_SECOND;
            return (int)Math.Floor(total / 86400) + 1;
        }

        /// <summary>Hour of day (0..24, fractional) on the game clock.</summary>
        public static double HourOf(double simTime)
        {
            double total = Balance.SHIFT_START_HOUR * 3600 + simTime * Balance.GAME_SECONDS_PER_SIM_SECOND;
            return (total % 86400) / 3600;
        }

        /// <summary>Sim seconds → game minutes.</summary>
        public static double GameMinutes(double simSeconds) => (simSeconds * Balance.GAME_SECONDS_PER_SIM_SECOND) / 60;

        /// <summary>Game minutes → sim seconds.</summary>
        public static double SimSecondsFromGameMinutes(double min) => (min * 60) / Balance.GAME_SECONDS_PER_SIM_SECOND;

        /// <summary>"12 min", "1 h 05 min" for a game-minute duration.</summary>
        public static string FmtDuration(double gameMin)
        {
            int m = (int)Math.Max(0, MathUtil.Round(gameMin));
            if (m < 60) return $"{m} min";
            int h = m / 60;
            return $"{h} h {m % 60:00} min";
        }

        /// <summary>Relative game time from now: "in 12 min" / "12 min ago" / "now".</summary>
        public static string FmtRelative(double simDelta)
        {
            double m = MathUtil.Round(GameMinutes(Math.Abs(simDelta)));
            if (m < 1) return "now";
            return simDelta > 0 ? $"in {FmtDuration(m)}" : $"{FmtDuration(m)} ago";
        }

        public static string FmtSpeedKmh(double mps)
        {
            double v = Math.Abs(mps) * 3.6;
            return (v < 10 ? ToFixed(v, 1) : MathUtil.Round(v).ToString(CultureInfo.InvariantCulture)) + " km/h";
        }

        public static string FmtWeight(double kg) => kg >= 1000 ? $"{ToFixed(kg / 1000, 1)} t" : $"{MathUtil.Round(kg).ToString(CultureInfo.InvariantCulture)} kg";

        public static string Plural(double n, string one, string many = null) => $"{FmtInt(n)} {(n == 1 ? one : many ?? one + "s")}";
    }
}
