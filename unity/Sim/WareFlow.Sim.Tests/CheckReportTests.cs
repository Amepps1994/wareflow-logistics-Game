using System.Collections.Generic;
using WareFlow.Game;
using Xunit;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The player checks' arithmetic with no Unity in it (Game/CheckReport.cs): the leak check's tolerance and its
    /// verdict (each count held to the first rebuild of its kind), the bench's frame-time percentiles and the CSV text.
    /// The checks themselves (BenchRun, LeakCheck) run only in a built player.
    /// </summary>
    public class CheckReportTests
    {
        static LeakRow Row(string phase, string state, int round, int owned, int meshes, bool rebuilt = true) =>
            new LeakRow { phase = phase, state = state, round = round, rebuilt = rebuilt, owned = owned, meshes = meshes };

        [Fact(DisplayName = "the tolerance is 2 % of the first count, rounded up, and never under 4")]
        public void Tolerance()
        {
            Assert.Equal(4, CheckReport.Tolerance(0));
            Assert.Equal(4, CheckReport.Tolerance(96));
            Assert.Equal(4, CheckReport.Tolerance(200));
            Assert.Equal(5, CheckReport.Tolerance(201));
            Assert.Equal(6, CheckReport.Tolerance(300));
            Assert.Equal(20, CheckReport.Tolerance(1000));
        }

        [Fact(DisplayName = "counts that come back after every rebuild pass, each held to the first rebuild of its own kind")]
        public void CountsThatComeBackPass()
        {
            var rows = new List<LeakRow> { Row("start", "classic", 0, 90, 240, rebuilt: false) };
            for (int r = 1; r <= 10; r++)
            {
                // a door turned outbound has its word on the floor: more meshes than turned back, every time alike
                rows.Add(Row("door", "outbound", r, 98, 252 + (r % 3)));
                rows.Add(Row("door", "both", r, 96, 250 - (r % 2)));
            }
            Assert.True(CheckReport.Judge(rows));
            Assert.All(rows, x => Assert.True(x.ok));
            Assert.Null(rows[0].reference);
            Assert.Null(rows[1].reference);
            Assert.Equal("first of its kind", rows[1].note);
            Assert.Same(rows[1], rows[3].reference);
            Assert.Same(rows[2], rows[4].reference);
            Assert.Same(rows[2], rows[20].reference);
        }

        [Fact(DisplayName = "a rebuild that leaves its world's meshes behind fails from the second rebuild of its kind, and the note says by how many")]
        public void ALeakFails()
        {
            var rows = new List<LeakRow>();
            for (int r = 1; r <= 5; r++) rows.Add(Row("new game", "hub", r, 96 * r, 250 + 96 * (r - 1)));
            Assert.False(CheckReport.Judge(rows));
            Assert.True(rows[0].ok);
            Assert.False(rows[1].ok);
            Assert.Equal("world meshes +96, meshes in all +96 since the first of its kind", rows[1].note);
            Assert.Equal("world meshes +384, meshes in all +384 since the first of its kind", rows[4].note);
        }

        [Fact(DisplayName = "a count within the tolerance passes and one past it fails, either way round")]
        public void TheToleranceIsTheLine()
        {
            var rows = new List<LeakRow> { Row("site", "riverside", 1, 300, 1000), Row("site", "riverside", 3, 306, 980), Row("site", "riverside", 5, 300, 979) };
            Assert.False(CheckReport.Judge(rows));
            Assert.True(rows[1].ok);
            Assert.False(rows[2].ok);
            Assert.Equal("meshes in all -21 since the first of its kind", rows[2].note);
        }

        [Fact(DisplayName = "a step that did not rebuild the world fails, as it tested nothing; the count before any rebuild is not judged")]
        public void AStepWithoutARebuildFails()
        {
            var rows = new List<LeakRow> { Row("start", "classic", 0, 5000, 9000, rebuilt: false), Row("door", "outbound", 1, 98, 252), Row("door", "outbound", 2, 98, 252, rebuilt: false) };
            Assert.False(CheckReport.Judge(rows));
            Assert.True(rows[0].ok);
            Assert.Null(rows[0].note);
            Assert.True(rows[1].ok);
            Assert.False(rows[2].ok);
            Assert.Equal("the world was not rebuilt", rows[2].note);
            // judged again from the start: the rows' verdicts are made afresh
            rows[2].rebuilt = true;
            Assert.True(CheckReport.Judge(rows));
            Assert.True(rows[2].ok);
        }

        [Fact(DisplayName = "frame-time percentiles are by nearest rank over the frames kept, and there are none of no frames")]
        public void Percentiles()
        {
            var sorted = new double[200];
            for (int i = 0; i < 100; i++) sorted[i] = i + 1;
            Assert.Equal(50, CheckReport.Percentile(sorted, 100, 0.50));
            Assert.Equal(95, CheckReport.Percentile(sorted, 100, 0.95));
            Assert.Equal(99, CheckReport.Percentile(sorted, 100, 0.99));
            Assert.Equal(100, CheckReport.Percentile(sorted, 100, 1.0));
            Assert.Equal(1, CheckReport.Percentile(sorted, 1, 0.99));
            Assert.Equal(2, CheckReport.Percentile(sorted, 3, 0.50));
            Assert.True(double.IsNaN(CheckReport.Percentile(sorted, 0, 0.5)));
        }

        [Fact(DisplayName = "a CSV field is quoted only when it holds a comma, a quote or a line break, and numbers carry a point whatever the language")]
        public void CsvFields()
        {
            Assert.Equal("", CheckReport.Field(null));
            Assert.Equal("NVIDIA GeForce RTX 5070 Ti", CheckReport.Field("NVIDIA GeForce RTX 5070 Ti"));
            Assert.Equal("\"Intel(R) Graphics, rev 2\"", CheckReport.Field("Intel(R) Graphics, rev 2"));
            Assert.Equal("\"say \"\"hi\"\"\"", CheckReport.Field("say \"hi\""));
            Assert.Equal("\"two\nlines\"", CheckReport.Field("two\nlines"));
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("1234.5", CheckReport.Number(1234.5, 1));
                Assert.Equal("", CheckReport.Number(double.NaN, 1));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = culture;
            }
        }

        [Fact(DisplayName = "the leak check's CSV has its header and a row per count, with the first of the kind's counts and tolerances beside each later one")]
        public void LeakCsv()
        {
            var rows = new List<LeakRow>
            {
                Row("start", "classic", 0, 90, 240, rebuilt: false),
                Row("site", "riverside", 1, 120, 300),
                Row("site", "riverside", 3, 150, 330),
            };
            rows[2].site = "riverside";
            rows[2].clock = "day 1, 09:00";
            rows[2].totalMb = 512.4;
            CheckReport.Judge(rows);
            var lines = CheckReport.LeakCsv(rows).TrimEnd('\n').Split('\n');
            Assert.Equal(4, lines.Length);
            Assert.Equal(string.Join(",", CheckReport.LEAK_COLUMNS), lines[0]);
            Assert.Equal("1,start,classic,0,0,90,240,0,0,0,0.0,0.0,,,,,1,,,", lines[1]);
            Assert.Equal("2,site,riverside,1,1,120,300,0,0,0,0.0,0.0,,,,,1,first of its kind,,", lines[2]);
            Assert.Equal("3,site,riverside,3,1,150,330,0,0,0,512.4,0.0,120,300,4,6,0,\"world meshes +30, meshes in all +30 since the first of its kind\",riverside,\"day 1, 09:00\"", lines[3]);
        }
    }
}
