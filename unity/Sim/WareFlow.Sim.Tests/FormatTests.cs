using System.Globalization;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// Numbers printed as JavaScript prints them: `String(x)` (Js.S) and `x.toFixed(d)` (Format.ToFixed), on the cases
    /// .NET's own formatting gets wrong (an exact tie rounds to even there, a decimal conversion keeps 15 digits, −0 keeps
    /// its sign). Expected values from Node 26 (`String(x)`, `x.toFixed(0..3)`).
    /// </summary>
    public class FormatTests
    {
        static readonly string[][] CASES =
        {
            new[] { "28.25", "28", "28.3", "28.25", "28.250" },
            new[] { "0.125", "0", "0.1", "0.13", "0.125" },
            new[] { "2.5", "3", "2.5", "2.50", "2.500" },
            new[] { "1.005", "1", "1.0", "1.00", "1.005" },
            new[] { "-28.25", "-28", "-28.3", "-28.25", "-28.250" },
            new[] { "0.5", "1", "0.5", "0.50", "0.500" },
            new[] { "-0.04", "-0", "-0.0", "-0.04", "-0.040" },
            new[] { "-0.00000512166431557099", "-0", "-0.0", "-0.00", "-0.000" },
            new[] { "1e-7", "0", "0.0", "0.00", "0.000" },
            new[] { "1.5e-7", "0", "0.0", "0.00", "0.000" },
            new[] { "123456789012345680000", "123456789012345683968", "123456789012345683968.0", "123456789012345683968.00", "123456789012345683968.000" },
            new[] { "1e+21", "1e+21", "1e+21", "1e+21", "1e+21" },
            new[] { "1.2345e+21", "1.2345e+21", "1.2345e+21", "1.2345e+21", "1.2345e+21" },
            new[] { "0.30000000000000004", "0", "0.3", "0.30", "0.300" },
            new[] { "-0.3333333333333333", "-0", "-0.3", "-0.33", "-0.333" },
            new[] { "0.6666666666666666", "1", "0.7", "0.67", "0.667" },
            new[] { "1000000000000000.5", "1000000000000001", "1000000000000000.5", "1000000000000000.50", "1000000000000000.500" },
            new[] { "9007199254740992", "9007199254740992", "9007199254740992.0", "9007199254740992.00", "9007199254740992.000" },
            new[] { "4.35", "4", "4.3", "4.35", "4.350" },
            new[] { "1.45", "1", "1.4", "1.45", "1.450" },
            new[] { "8.345", "8", "8.3", "8.35", "8.345" },
            new[] { "0.000001", "0", "0.0", "0.00", "0.000" },
            new[] { "0.0000012345678901234567", "0", "0.0", "0.00", "0.000" },
            new[] { "12345.6789", "12346", "12345.7", "12345.68", "12345.679" },
            new[] { "99.95", "100", "100.0", "99.95", "99.950" },
            new[] { "99.949999", "100", "99.9", "99.95", "99.950" },
            new[] { "5e-324", "0", "0.0", "0.00", "0.000" },
            new[] { "1.7976931348623157e+308", "1.7976931348623157e+308", "1.7976931348623157e+308", "1.7976931348623157e+308", "1.7976931348623157e+308" },
            new[] { "0.045", "0", "0.0", "0.04", "0.045" },
            new[] { "-10.5", "-11", "-10.5", "-10.50", "-10.500" },
            new[] { "1234.5678", "1235", "1234.6", "1234.57", "1234.568" },
        };

        [Fact]
        public void NumbersPrintAsJavaScriptPrintsThem()
        {
            foreach (var c in CASES)
            {
                double x = double.Parse(c[0], NumberStyles.Float, CultureInfo.InvariantCulture);
                Assert.Equal(c[0], Js.S(x));
                for (int d = 0; d <= 3; d++) Assert.Equal(c[d + 1], Format.ToFixed(x, d));
            }
            Assert.Equal("0", Js.S(-0.0));
            Assert.Equal("0.0", Format.ToFixed(-0.0, 1));
            Assert.Equal("NaN", Format.ToFixed(double.NaN, 2));
        }

        /// <summary>`Intl.NumberFormat('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 })` rounds the shortest digits half away from zero.</summary>
        [Fact]
        public void OneDecimalAsIntlPrintsIt()
        {
            Assert.Equal("28.3", Format.Fmt1(28.25));
            Assert.Equal("12,345.7", Format.Fmt1(12345.65));
            Assert.Equal("1.0", Format.Fmt1(1.005));
            Assert.Equal("0.2", Format.Fmt1(0.15));
            Assert.Equal("10.0", Format.Fmt1(10));
        }
    }
}
