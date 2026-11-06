using System;
using System.Collections.Generic;
using System.Globalization;

namespace WareFlow.Sim
{
    /// <summary>
    /// The few JavaScript behaviours the translated simulation leans on and C# does differently: how a number prints
    /// inside a string (ids such as `P:-12.6` are built that way and compared later), stable sorting (Array.prototype.sort
    /// keeps equal items in order; List.Sort does not), and the array idioms the systems use.
    /// </summary>
    public static class Js
    {
        /// <summary>
        /// A number as JavaScript prints it in a template string: `${x}` (Number::toString: the shortest digits that
        /// round-trip, laid out plain from 1e-6 up to 1e21 and with an exponent outside that, no culture). The digits are
        /// .NET's shortest round-trip ones ("R"), never a decimal conversion, which keeps only 15 of them.
        /// </summary>
        public static string S(double x)
        {
            if (double.IsNaN(x)) return "NaN";
            if (double.IsPositiveInfinity(x)) return "Infinity";
            if (double.IsNegativeInfinity(x)) return "-Infinity";
            if (x == 0) return "0";
            if (x == Math.Floor(x) && Math.Abs(x) < 1e15) return ((long)x).ToString(CultureInfo.InvariantCulture);
            string sign = x < 0 ? "-" : "";
            string r = Math.Abs(x).ToString("R", CultureInfo.InvariantCulture);
            // the digits and where the decimal point goes: x = 0.digits × 10^n
            int ePos = r.IndexOfAny(new[] { 'E', 'e' });
            int exp10 = 0;
            string mant = r;
            if (ePos >= 0)
            {
                exp10 = int.Parse(r.Substring(ePos + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                mant = r.Substring(0, ePos);
            }
            int dot = mant.IndexOf('.');
            string whole = dot >= 0 ? mant.Substring(0, dot) : mant;
            string all = dot >= 0 ? whole + mant.Substring(dot + 1) : whole;
            string trimmed = all.TrimStart('0');
            int n = whole.Length + exp10 - (all.Length - trimmed.Length);
            string digits = trimmed.TrimEnd('0');
            int k = digits.Length;
            if (k <= n && n <= 21) return sign + digits + new string('0', n - k);
            if (0 < n && n <= 21) return sign + digits.Substring(0, n) + "." + digits.Substring(n);
            if (-6 < n && n <= 0) return sign + "0." + new string('0', -n) + digits;
            int e = n - 1;
            string es = (e >= 0 ? "+" : "-") + Math.Abs(e).ToString(CultureInfo.InvariantCulture);
            return sign + (k == 1 ? digits : digits.Substring(0, 1) + "." + digits.Substring(1)) + "e" + es;
        }

        public static string S(int x) => x.ToString(CultureInfo.InvariantCulture);
        public static string S(long x) => x.ToString(CultureInfo.InvariantCulture);

        /// <summary>`x.toFixed(digits)`.</summary>
        public static string Fixed(double x, int digits) => Format.ToFixed(x, digits);

        /// <summary>`String(n).padStart(width, '0')` for a whole number.</summary>
        public static string Pad(int n, int width) => n.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');

        /// <summary>
        /// Sort in place, keeping equal items in their order (what Array.prototype.sort does), with a comparator that
        /// returns a number as JavaScript's do (negative, zero, positive; NaN counts as zero).
        /// </summary>
        public static void StableSort<T>(this List<T> list, Func<T, T, double> compare)
        {
            int n = list.Count;
            if (n < 2) return;
            var a = list.ToArray();
            var tmp = new T[n];
            MergeSort(a, tmp, 0, n, compare);
            for (int i = 0; i < n; i++) list[i] = a[i];
        }

        static void MergeSort<T>(T[] a, T[] tmp, int lo, int hi, Func<T, T, double> cmp)
        {
            if (hi - lo < 2) return;
            if (hi - lo <= 12)
            {
                // insertion sort: stable
                for (int i = lo + 1; i < hi; i++)
                {
                    var x = a[i];
                    int j = i - 1;
                    while (j >= lo && cmp(a[j], x) > 0)
                    {
                        a[j + 1] = a[j];
                        j--;
                    }
                    a[j + 1] = x;
                }
                return;
            }
            int mid = (lo + hi) >> 1;
            MergeSort(a, tmp, lo, mid, cmp);
            MergeSort(a, tmp, mid, hi, cmp);
            if (!(cmp(a[mid - 1], a[mid]) > 0)) return;
            int p = lo, q = mid, k = lo;
            while (p < mid && q < hi) tmp[k++] = cmp(a[q], a[p]) < 0 ? a[q++] : a[p++];
            while (p < mid) tmp[k++] = a[p++];
            while (q < hi) tmp[k++] = a[q++];
            Array.Copy(tmp, lo, a, lo, hi - lo);
        }

        /// <summary>A sorted copy (`[...list].sort(compare)`).</summary>
        public static List<T> Sorted<T>(this IEnumerable<T> items, Func<T, T, double> compare)
        {
            var l = new List<T>(items);
            l.StableSort(compare);
            return l;
        }

        /// <summary>`[...strings].sort()`: by UTF-16 code units.</summary>
        public static void SortOrdinal(this List<string> list) => list.StableSort((a, b) => string.CompareOrdinal(a, b));

        public static List<T> Filter<T>(this IEnumerable<T> items, Func<T, bool> pred)
        {
            var o = new List<T>();
            foreach (var x in items) if (pred(x)) o.Add(x);
            return o;
        }

        public static List<R> Map<T, R>(this IEnumerable<T> items, Func<T, R> f)
        {
            var o = new List<R>();
            foreach (var x in items) o.Add(f(x));
            return o;
        }

        public static T FindFirst<T>(this IEnumerable<T> items, Func<T, bool> pred) where T : class
        {
            foreach (var x in items) if (pred(x)) return x;
            return null;
        }

        public static int FindIndexOf<T>(this IList<T> items, Func<T, bool> pred)
        {
            for (int i = 0; i < items.Count; i++) if (pred(items[i])) return i;
            return -1;
        }

        public static bool Any<T>(this IEnumerable<T> items, Func<T, bool> pred)
        {
            foreach (var x in items) if (pred(x)) return true;
            return false;
        }

        public static bool All<T>(this IEnumerable<T> items, Func<T, bool> pred)
        {
            foreach (var x in items) if (!pred(x)) return false;
            return true;
        }

        public static int Count<T>(this IEnumerable<T> items, Func<T, bool> pred)
        {
            int n = 0;
            foreach (var x in items) if (pred(x)) n++;
            return n;
        }

        public static double Sum<T>(this IEnumerable<T> items, Func<T, double> f)
        {
            double s = 0;
            foreach (var x in items) s += f(x);
            return s;
        }

        /// <summary>`arr.splice(start, count)`: removes and returns the items.</summary>
        public static List<T> Splice<T>(this List<T> list, int start, int count)
        {
            if (start < 0) start = Math.Max(0, list.Count + start);
            if (start > list.Count) start = list.Count;
            count = Math.Max(0, Math.Min(count, list.Count - start));
            var o = list.GetRange(start, count);
            list.RemoveRange(start, count);
            return o;
        }

        /// <summary>`arr.shift()`: removes and returns the first item (default when empty).</summary>
        public static T Shift<T>(this List<T> list)
        {
            if (list.Count == 0) return default;
            var x = list[0];
            list.RemoveAt(0);
            return x;
        }

        /// <summary>`arr.pop()`.</summary>
        public static T Pop<T>(this List<T> list)
        {
            if (list.Count == 0) return default;
            var x = list[list.Count - 1];
            list.RemoveAt(list.Count - 1);
            return x;
        }

        /// <summary>`arr.at(-1)` / `arr[arr.length - 1]`.</summary>
        public static T Last<T>(this IList<T> list) => list.Count > 0 ? list[list.Count - 1] : default;

        public static T At<T>(this IList<T> list, int i) => i >= 0 && i < list.Count ? list[i] : default;

        /// <summary>`Math.max(...xs)` (−Infinity for none).</summary>
        public static double Max(IEnumerable<double> xs)
        {
            double m = double.NegativeInfinity;
            foreach (var x in xs) if (x > m || double.IsNaN(x)) m = x;
            return m;
        }

        /// <summary>`Math.min(...xs)` (Infinity for none).</summary>
        public static double Min(IEnumerable<double> xs)
        {
            double m = double.PositiveInfinity;
            foreach (var x in xs) if (x < m || double.IsNaN(x)) m = x;
            return m;
        }

        /// <summary>A whole number as `toLocaleString('en-US')` prints it ("12,345").</summary>
        public static string Locale(double x) => Format.FmtInt(x);

        /// <summary>`Number.isFinite`.</summary>
        public static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
    }
}
