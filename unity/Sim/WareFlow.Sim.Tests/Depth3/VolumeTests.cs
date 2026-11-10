using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Volume;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth3
{
    /// <summary>
    /// Clients who ask for more (Config.Volume, VolumeSystem): from day 4, now and then a well-served client asks to send
    /// more for the rest of its term; taken on, its flows grow at the same rates; a better rate is met or the work goes
    /// elsewhere; let pass or left unanswered, nothing changes. The system is stepped by hand here (its clock set, then
    /// VolumeSystem.Run on a tick it acts on), as days of play would be needed to reach day 4 otherwise.
    /// </summary>
    public class VolumeTests
    {
        const double HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A quiet classic game, its clients well served with three days of their terms left, and the first day from day 4 that brings an ask.</summary>
        static (Ported.SimHarness h, int day) AskDay()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            int day = Enumerable.Range(VOLUME.firstDay, 60).First(d => VolumeSystem.AskDay(h.s, d));
            foreach (var c in h.s.contracts.active.Values)
            {
                c.starter = false;
                c.record = Enumerable.Repeat(true, Contracts.SLA.window).ToList();
                c.warnedAt = -1;
                c.endsAt = WarningSystem.TimeAt(day, 0) + 3 * DAY_SIM_SECONDS;
            }
            return (h, day);
        }

        /// <summary>The clock at `t` and the volume system run once, on a tick it acts on.</summary>
        static void At(Ported.SimHarness h, double t)
        {
            h.s.time = t;
            h.s.tick = (h.s.tick / 30 + 1) * 30 + 19;
            VolumeSystem.Run(h.Ctx());
        }

        static Contract Asking(Ported.SimHarness h) => VolumeSystem.OpenAsk(h.s);

        /// <summary>The ask on its day, a minute after its hour.</summary>
        static Contract Ask(Ported.SimHarness h, int day)
        {
            At(h, WarningSystem.TimeAt(day, VolumeSystem.AskHour(h.s, day)) + SIM_SECONDS_PER_GAME_MINUTE);
            return Asking(h);
        }

        [Fact(DisplayName = "on its day, at its hour, one well-served client asks for a quarter to two fifths more, in the bell and on its card")]
        public void AClientAsks()
        {
            var (h, day) = AskDay();
            double hour = VolumeSystem.AskHour(h.s, day);
            Assert.InRange(hour, VOLUME.fromHour, VOLUME.toHour);
            // not before its hour, nor on a day without one
            At(h, WarningSystem.TimeAt(day, hour) - HOUR);
            Assert.Null(Asking(h));
            var c = Ask(h, day);
            Assert.NotNull(c);
            Assert.InRange(c.ask.share, VOLUME.growMin - 1e-9, VOLUME.growMax + 1e-9);
            Assert.Equal(c.ask.at + VOLUME.answerHours * HOUR, c.ask.until, 6);
            Assert.Contains(h.s.notifications, n => n.title == $"{c.client} wants to send more");
            Assert.Equal(1, h.s.contracts.active.Values.Count(x => x.ask != null));
            var v = PolicyViews.Ask(h.s, c.id);
            Assert.NotNull(v);
            Assert.Contains("Busiest hour", v.load);
            Assert.StartsWith(c.client, v.text);
            // one ask a day at a site
            c.ask.answer = "no";
            At(h, h.s.time + HOUR);
            Assert.Equal(1, h.s.contracts.active.Values.Count(x => x.ask != null));
        }

        [Fact(DisplayName = "no day before day 4 brings an ask; later days bring them now and then")]
        public void NotBeforeDayFour()
        {
            var h = Create();
            for (int d = 1; d < VOLUME.firstDay; d++) Assert.False(VolumeSystem.AskDay(h.s, d));
            Assert.Contains(Enumerable.Range(VOLUME.firstDay, 60), d => VolumeSystem.AskDay(h.s, d));
        }

        [Fact(DisplayName = "taken on: the deliveries and orders a day grow by its share, the rates stay, and it cannot be answered twice")]
        public void TakenOn()
        {
            var (h, day) = AskDay();
            var c = Ask(h, day);
            var before = c.terms.Copy();
            double share = c.ask.share;
            var r = h.cmd.AnswerVolumeAsk(c.id, "yes");
            Assert.True(r.ok, r.message);
            Assert.Equal("yes", c.ask.answer);
            Assert.Equal(JsMath.Round(before.inPerDay * (1 + share) * 10) / 10, c.terms.inPerDay, 9);
            Assert.Equal(JsMath.Round(before.outPerDay * (1 + share) * 10) / 10, c.terms.outPerDay, 9);
            Assert.Equal(before.rateIn, c.terms.rateIn);
            Assert.Equal(before.rateOut, c.terms.rateOut);
            Assert.False(h.cmd.AnswerVolumeAsk(c.id, "yes").ok);
            Assert.Null(PolicyViews.Ask(h.s, c.id));
        }

        [Fact(DisplayName = "a better rate: met, the whole contract pays 8% more with the extra work; refused, nothing changes")]
        public void BetterRate()
        {
            var (h, day) = AskDay();
            var c = Ask(h, day);
            var before = c.terms.Copy();
            Assert.True(h.cmd.AnswerVolumeAsk(c.id, "better").ok);
            if (c.ask.answer == "better")
            {
                Assert.Equal(JsMath.Round(before.rateIn * VOLUME.betterRate), c.terms.rateIn);
                Assert.True(c.terms.outPerDay > before.outPerDay);
            }
            else
            {
                Assert.Equal("refused", c.ask.answer);
                Assert.Equal(before.rateIn, c.terms.rateIn);
                Assert.Equal(before.outPerDay, c.terms.outPerDay);
            }
        }

        [Fact(DisplayName = "left unanswered it lapses and nothing changes; no second ask that term")]
        public void Lapsed()
        {
            var (h, day) = AskDay();
            var c = Ask(h, day);
            var before = c.terms.Copy();
            At(h, c.ask.until + 1);
            Assert.Equal("lapsed", c.ask.answer);
            Assert.Equal(before.outPerDay, c.terms.outPerDay);
            Assert.False(VolumeSystem.MayAsk(h.s, c));
        }

        [Fact(DisplayName = "no ask from a client under a service warning or already asked; a renewal lets it ask again")]
        public void WhoAsks()
        {
            var (h, _) = AskDay();
            var c = h.s.contracts.active.Values.First();
            Assert.True(VolumeSystem.MayAsk(h.s, c));
            c.warnedAt = h.s.time;
            Assert.False(VolumeSystem.MayAsk(h.s, c));
            c.warnedAt = -1;
            c.ask = new VolumeAsk { share = 0.3, at = h.s.time, until = h.s.time + 10, answer = "no" };
            Assert.False(VolumeSystem.MayAsk(h.s, c));
            var offer = new ContractOffer { id = "OF-T", client = c.client, category = c.category, skus = c.skus, destinations = c.destinations, terms = c.terms.Copy(), renewalOf = c.id, expiresAt = h.s.time + 1000 };
            h.s.contracts.offers.Add(offer);
            Assert.True(h.cmd.AcceptOffer(offer.id).ok);
            Assert.Null(c.ask);
        }

        [Fact(DisplayName = "an open ask is kept in the save")]
        public void Saved()
        {
            var (h, day) = AskDay();
            var c = Ask(h, day);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            var k = back.state.contracts.active[c.id];
            Assert.NotNull(k.ask);
            Assert.Equal(c.ask.share, k.ask.share);
            Assert.Null(k.ask.answer);
        }
    }
}
