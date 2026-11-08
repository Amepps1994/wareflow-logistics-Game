using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The day report's line on what the day's penalties were for (Sim/UiModel/PenaltyBreakdown): the ledger labels read as
    /// their kinds, the line's words and sums, and the tally the HUD keeps as ledger lines arrive, which must add up to the
    /// day record's penalties through midnight, say what it could not itemise when the ledger had been trimmed or it was
    /// seeded mid-day, and never count a line twice.
    /// </summary>
    public class PenaltyBreakdownTests
    {
        static double Sum(List<PenaltyPart> parts) => parts.Sum(p => p.amount);

        static double Of(List<PenaltyPart> parts, PenaltyKind k) => parts.Where(p => p.kind == k).Sum(p => p.amount);

        /// <summary>One tick as the simulation runs it, for the systems that book money: a penalty first (ShipmentSystem runs before EconomySystem), then the economy (detention, running costs, the day closing at midnight), then the clock.</summary>
        static void Tick(GameState s, SimContext ctx, double penalty, string label)
        {
            if (penalty > 0) Helpers.Penalize(ctx, penalty, label);
            EconomySystem.Run(ctx);
            s.time += TICK;
            s.tick++;
        }

        [Fact(DisplayName = "the ledger labels Helpers.Penalize books read as their kinds, anything else as other")]
        public void TheLedgerLabelsReadAsTheirKinds()
        {
            Assert.Equal(PenaltyKind.detention, PenaltyBreakdown.KindOf("Detention TRK-2501"));
            Assert.Equal(PenaltyKind.lateUnloading, PenaltyBreakdown.KindOf("Late unloading SH-12"));
            Assert.Equal(PenaltyKind.lateDelivery, PenaltyBreakdown.KindOf("Late delivery SH-14"));
            Assert.Equal(PenaltyKind.damageClaim, PenaltyBreakdown.KindOf("Damage claim SH-15"));
            Assert.Equal(PenaltyKind.other, PenaltyBreakdown.KindOf("Delivered SH-16"));
            Assert.Equal(PenaltyKind.other, PenaltyBreakdown.KindOf(null));
            Assert.Equal(PenaltyKind.other, PenaltyBreakdown.KindOf("detention TRK-1"));
            Assert.Equal(PenaltyBreakdown.KINDS, System.Enum.GetValues(typeof(PenaltyKind)).Length);
        }

        [Fact(DisplayName = "the line names each kind with its sum, largest first, and says what it could not itemise")]
        public void TheLineNamesEachKindWithItsSum()
        {
            var parts = new List<PenaltyPart>
            {
                new PenaltyPart { kind = PenaltyKind.detention, amount = 6280 },
                new PenaltyPart { kind = PenaltyKind.lateUnloading, amount = 1000 },
            };
            Assert.Equal("Penalties: detention $6,280 · late unloading $1,000", PenaltyBreakdown.Line(parts, 7280));
            Assert.Equal("Penalties: detention $6,280 · late unloading $1,000 · $720 earlier in the day, not itemised", PenaltyBreakdown.Line(parts, 8000));
            Assert.Equal("Penalties: $500 from earlier in the day, not itemised", PenaltyBreakdown.Line(new List<PenaltyPart>(), 500));
            // nothing to say, nothing to say it from, or a tally that does not add up to the day's figure
            Assert.Null(PenaltyBreakdown.Line(parts, 0));
            Assert.Null(PenaltyBreakdown.Line(null, 7280));
            Assert.Null(PenaltyBreakdown.Line(parts, 7000));
        }

        [Fact(DisplayName = "the tally sums a site's penalties by kind as they are booked, and counts nothing else and nothing twice")]
        public void TheTallySumsASitesPenaltiesByKind()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var ctx = h.Ctx();
            var tally = new PenaltyTally();
            tally.Watch(s);
            Assert.Empty(tally.Day(s.day, new[] { s }));
            Helpers.Penalize(ctx, 120, "Detention TRK-1");
            Helpers.Penalize(ctx, 300, "Late unloading SH-1");
            Helpers.Spend(ctx, 400, "Repair FL-01", LedgerKind.fee);
            Helpers.Earn(ctx, 900, "Delivered SH-2");
            tally.Watch(s);
            Helpers.Penalize(ctx, 80, "Detention TRK-2");
            Helpers.Penalize(ctx, 450, "Late delivery SH-3");
            Helpers.Penalize(ctx, 25, "Damage claim SH-4");
            tally.Watch(s);
            // looking again with nothing new counts nothing again
            tally.Watch(s);
            tally.Watch(s);
            var parts = tally.Day(s.day, new[] { s });
            Assert.Equal(200, Of(parts, PenaltyKind.detention));
            Assert.Equal(300, Of(parts, PenaltyKind.lateUnloading));
            Assert.Equal(450, Of(parts, PenaltyKind.lateDelivery));
            Assert.Equal(25, Of(parts, PenaltyKind.damageClaim));
            Assert.Equal(s.economy.penaltiesToday, Sum(parts));
            // largest first
            Assert.Equal(new[] { PenaltyKind.lateDelivery, PenaltyKind.lateUnloading, PenaltyKind.detention, PenaltyKind.damageClaim }, parts.Select(p => p.kind).ToArray());
            Assert.Equal("Penalties: late delivery $450 · late unloading $300 · detention $200 · damage claims $25", PenaltyBreakdown.Line(parts, s.economy.penaltiesToday));
        }

        [Theory(DisplayName = "through midnight the tally adds up to the closed day's record and to today's total, however the midnight tick falls")]
        [InlineData(1, 0)]
        [InlineData(3, 2)]
        [InlineData(4, 1)]
        [InlineData(20, 19)]
        public void ThroughMidnightTheTallyAddsUpToTheClosedDaysRecord(int every, int phase)
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var ctx = h.Ctx();
            var tally = new PenaltyTally();
            tally.Watch(s);
            Assert.Equal(s.economy.penaltiesToday, Sum(tally.Day(s.day, new[] { s })));
            int day = s.day;
            // a few ticks before midnight; then a penalty every tick, with the HUD looking every so many ticks (all at
            // once, at worst), until well past it
            Helpers.Penalize(ctx, 70, "Late unloading SH-9");
            s.time = WeatherSystem.DayStartTime(day + 1) - 7 * TICK;
            for (int i = 0; i < 20; i++)
            {
                Tick(s, ctx, 30 + i, i % 2 == 0 ? "Detention TRK-7" : "Late delivery SH-8");
                if (i % every == phase) tally.Watch(s);
            }
            tally.Watch(s);
            Assert.Equal(day + 1, s.day);
            var closed = s.economy.days.Last();
            Assert.Equal(day, closed.day);
            Assert.True(closed.penalties > 0);
            Assert.Equal(closed.penalties, Sum(tally.Day(day, new[] { s })));
            Assert.Equal(s.economy.penaltiesToday, Sum(tally.Day(day + 1, new[] { s })));
            Assert.NotNull(PenaltyBreakdown.Line(tally.Day(day, new[] { s }), closed.penalties));
            Assert.DoesNotContain("not itemised", PenaltyBreakdown.Line(tally.Day(day, new[] { s }), closed.penalties));
            // once the report has its numbers the closed day goes, and today's stay
            tally.ForgetThrough(day);
            Assert.Empty(tally.Day(day, new[] { s }));
            Assert.Equal(s.economy.penaltiesToday, Sum(tally.Day(day + 1, new[] { s })));
        }

        [Fact(DisplayName = "lines trimmed from the ledger before the tally saw them are left to the line's not-itemised part")]
        public void LinesTrimmedFromTheLedgerAreLeftNotItemised()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var ctx = h.Ctx();
            var tally = new PenaltyTally();
            tally.Watch(s);
            double before = s.economy.penaltiesToday;
            // a hundred bills between two looks: the ledger keeps only its last 80 lines
            for (int i = 0; i < 100; i++)
            {
                s.time += TICK;
                Helpers.Penalize(ctx, 10, $"Detention TRK-{i}");
            }
            tally.Watch(s);
            var parts = tally.Day(s.day, new[] { s });
            Assert.Equal(80 * 10, Of(parts, PenaltyKind.detention));
            Assert.Equal(before + 1000, s.economy.penaltiesToday);
            Assert.Equal($"Penalties: detention $800 · {Format.FmtMoney(before + 200)} earlier in the day, not itemised", PenaltyBreakdown.Line(parts, s.economy.penaltiesToday));
            // and it carries on from there by reference
            Helpers.Penalize(ctx, 15, "Damage claim SH-1");
            tally.Watch(s);
            Assert.Equal(15, Of(tally.Day(s.day, new[] { s }), PenaltyKind.damageClaim));
            Assert.Equal(800, Of(tally.Day(s.day, new[] { s }), PenaltyKind.detention));
        }

        [Fact(DisplayName = "a site seen for the first time is seeded from its current day's ledger lines only, and a new state for it starts afresh")]
        public void ASiteSeenForTheFirstTimeIsSeededFromItsCurrentDay()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var ctx = h.Ctx();
            Helpers.Penalize(ctx, 240, "Detention TRK-3");
            Helpers.Penalize(ctx, 60, "Late unloading SH-5");
            // a line from the day before, still in the ledger: that day is on record already
            s.economy.ledger.Insert(0, new LedgerEntry { t = WeatherSystem.DayStartTime(s.day) - 100, kind = LedgerKind.penalty, amount = -500, label = "Detention TRK-0" });
            var tally = new PenaltyTally();
            tally.Watch(s);
            var parts = tally.Day(s.day, new[] { s });
            Assert.Equal(240, Of(parts, PenaltyKind.detention));
            Assert.Equal(60, Of(parts, PenaltyKind.lateUnloading));
            Assert.Empty(tally.Day(s.day - 1, new[] { s }));
            // the same site in another state (a career loaded again): seeded from that one, nothing carried over
            var again = Create().s;
            Quiet(again);
            Helpers.Penalize(SimContext.Make(again, new List<SimEffect>(), TICK), 90, "Damage claim SH-6");
            tally.Watch(again);
            Assert.Empty(tally.Day(s.day, new[] { s }));
            var fresh = tally.Day(again.day, new[] { again });
            Assert.Equal(90, Sum(fresh));
            Assert.Equal(90, Of(fresh, PenaltyKind.damageClaim));
        }

        [Fact(DisplayName = "the company's day is summed over its sites, as the day report sums them")]
        public void TheCompanysDayIsSummedOverItsSites()
        {
            var a = Create().s;
            var b = SimTests.Opening("riverside");
            Quiet(a);
            Quiet(b);
            Assert.NotEqual(a.siteId, b.siteId);
            var tally = new PenaltyTally();
            tally.Watch(a);
            tally.Watch(b);
            Helpers.Penalize(SimContext.Make(a, new List<SimEffect>(), TICK), 100, "Detention TRK-1");
            Helpers.Penalize(SimContext.Make(b, new List<SimEffect>(), TICK), 250, "Detention TRK-2");
            Helpers.Penalize(SimContext.Make(b, new List<SimEffect>(), TICK), 40, "Late delivery SH-3");
            tally.Watch(a);
            tally.Watch(b);
            Assert.Equal(a.day, b.day);
            // (what each site's ledger booked: an office's accountants dispute a share before it is booked)
            double Booked(GameState s, string prefix) => -s.economy.ledger.Where(x => x.kind == LedgerKind.penalty && x.label.StartsWith(prefix)).Sum(x => x.amount);
            var both = tally.Day(a.day, new[] { a, b });
            Assert.Equal(Booked(a, "Detention ") + Booked(b, "Detention "), Of(both, PenaltyKind.detention));
            Assert.Equal(Booked(b, "Late delivery "), Of(both, PenaltyKind.lateDelivery));
            Assert.True(Of(both, PenaltyKind.detention) > 100);
            Assert.Equal(a.economy.penaltiesToday + b.economy.penaltiesToday, Sum(both));
            // only the sites asked for
            Assert.Equal(a.economy.penaltiesToday, Sum(tally.Day(a.day, new[] { a })));
        }
    }
}
