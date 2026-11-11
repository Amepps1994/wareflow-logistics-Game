using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using Xunit;
using static WareFlow.Sim.Config.Levels;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/progression.test.ts: the network level, the tutorial's steps, XP for shipments, the level curve and old saves.</summary>
    public class ProgressionTests
    {
        [Fact(DisplayName = "earning enough XP raises the network level, which the network announces; new products come with contracts, not the level")]
        public void EarningEnoughXpRaisesTheNetworkLevelWhichTheNetworkAnnouncesNewProductsComeWithContractsNotTheLevel()
        {
            var h = Create();
            Quiet(h.s);
            // the level is the company's: its notice comes from the network, through the site on screen
            var n = new Network(new[] { h.s });
            var before = new List<string>(h.s.activeSkus);
            h.s.progress.xp = LEVELS[1].xp;
            for (int i = 0; i < 60; i++) n.Tick();
            Eq(h.s.progress.level, 2);
            Assert.Equal(before, h.s.activeSkus); // a level-up adds no traffic or products by itself
            Eq(h.s.notifications.Count(x => x.title.StartsWith("Network level 2", StringComparison.Ordinal)), 1);
            Ok(n.DrainEffects().Any(e => e is ToastEffect t && t.title.StartsWith("Network level 2", StringComparison.Ordinal)), "and it is toasted");
            // level-2 products arrive once a client that stocks them is signed
            var newOnes = Products.PRODUCTS.Filter(p => p.unlockLevel == 2).Map(p => p.sku);
            Ok(newOnes.All(k => !h.s.activeSkus.Contains(k)));
        }

        [Fact(DisplayName = "the tutorial advances from what the player does")]
        public void TheTutorialAdvancesFromWhatThePlayerDoes()
        {
            var h = Create(tutorial: true);
            Eq(h.s.tutorial.active, true);
            Eq(h.s.settings.autopilot, false);
            h.cmd.TutorialAdvance(2);
            h.Run(60, () => h.s.trucks["TRK-2481"]?.checkedIn == true);
            h.cmd.AssignDock("TRK-2481", "D2");
            h.Run(2);
            Eq(h.s.tutorial.step, 3);
        }

        [Fact(DisplayName = "skipping the tutorial turns the yard autopilot on")]
        public void SkippingTheTutorialTurnsTheYardAutopilotOn()
        {
            var h = Create(tutorial: true);
            h.cmd.SkipTutorial();
            Eq(h.s.tutorial.active, false);
            Eq(h.s.settings.autopilot, true);
            Ok(h.s.trucks.Values.All(t => !t.tutorial));
        }

        [Fact(DisplayName = "on-time shipments earn the XP: a late one earns a quarter as much")]
        public void OnTimeShipmentsEarnTheXpALateOneEarnsAQuarterAsMuch()
        {
            var h = Create();
            Quiet(h.s);
            var open = h.s.shipments.Values.Filter(sh => sh.type == ShipmentType.outbound && sh.status != ShipmentStatus.delivered);
            Ok(open.Count >= 2, "two open orders");
            var a = open[0];
            var b = open[1];
            foreach (var sh in new[] { a, b }) sh.loaded = sh.totalPallets;
            a.deadline = h.s.time + 100;
            b.deadline = h.s.time - 100;
            double xp = h.s.progress.xp;
            ShipmentSystem.DeliverOutbound(h.Ctx(), a);
            double onTime = h.s.progress.xp - xp;
            xp = h.s.progress.xp;
            ShipmentSystem.DeliverOutbound(h.Ctx(), b);
            double late = h.s.progress.xp - xp;
            double Rush(Shipment sh) => sh.priority == Priority.rush ? XP_PER_PALLET.rushMult : 1;
            Num(onTime, JsMath.Round(a.totalPallets * XP_PER_PALLET.onTime * Rush(a)));
            Num(late, JsMath.Round(b.totalPallets * XP_PER_PALLET.late * Rush(b)));
            Ok(XP_PER_PALLET.late * 4 <= XP_PER_PALLET.onTime);
        }

        [Fact(DisplayName = "the level curve: each step to a level is `growth` times the last, so later levels take clearly longer than in 1.5.2")]
        public void TheLevelCurveEachStepToALevelIsGrowthTimesTheLast()
        {
            var old = PAST_LEVEL_XP[1];
            Num(LEVELS[0].xp, 0);
            Num(LEVELS[1].xp, XP_CURVE.first);
            foreach (var l in LEVELS) Num(l.xp, LevelXp(l.level), $"level {l.level} reads the curve");
            // (the curve sets levels 1 to 4; round 7's national stage after them is a table: Progression7/LevelsTests)
            for (int i = 2; i < CURVE_LEVELS; i++)
            {
                double step = LEVELS[i].xp - LEVELS[i - 1].xp;
                double before = LEVELS[i - 1].xp - LEVELS[i - 2].xp;
                Ok(Math.Abs(step / before - XP_CURVE.growth) < 0.05, $"the step to level {i + 1} is {Js.S(XP_CURVE.growth)} times the one before");
                Ok(step / (old[i] - old[i - 1]) > 2.5, $"and much longer than the old step to level {i + 1}");
            }
            Assert.Equal(new double[] { 0, 3000, 10800, 31100 }, LEVELS.Take(CURVE_LEVELS).Select(l => l.xp));
        }

        [Fact(DisplayName = "a career saved under the old curve keeps its level and its place on the bar")]
        public void ACareerSavedUnderTheOldCurveKeepsItsLevelAndItsPlaceOnTheBar()
        {
            var old = PAST_LEVEL_XP[1];
            // halfway from level 2 (1,200) to level 3 (3,500) stays halfway: 3,000 + half of 7,800
            Num(CarryXp(2, 2350, old), 6900);
            Num(CarryXp(1, 600, old), 1500);
            Num(CarryXp(3, 3500, old), LEVELS[2].xp, "just levelled up: at the start of the level");
            // XP saved past the next total before the level was raised (progression checks every 30 ticks) still levels up
            Num(CarryXp(2, 3600, old), LEVELS[2].xp);
            // at the top level the XP past the top total carries over as it is
            Num(CarryXp(4, 24500, old), LEVELS[3].xp + 16000);

            var h = Create();
            Quiet(h.s);
            var file = SaveJson(h.s);
            file["state"]["progress"] = new JObject { ["level"] = 2, ["xp"] = 2350, ["shipmentsCompleted"] = 120, ["goals"] = new JArray("sign", "level-2"), ["devToolsUsed"] = false };
            var res = Restore(file);
            Eq(res.state.progress.level, 2);
            Num(res.state.progress.xp, 6900);
            Eq(res.state.progress.xpCurve, XP_CURVE.version);
            Assert.Equal(new List<string> { "sign", "level-2" }, res.state.progress.goals); // the rest of the record is kept
            // saved again under the new curve, it loads as it is: carried over once
            var again = Restore(SaveJson(res.state));
            Num(again.state.progress.xp, 6900);
            // and it plays on from there: no level change until the new total
            var n = new Network(new[] { res.state });
            for (int i = 0; i < 60; i++) n.Tick();
            Eq(res.state.progress.level, 2);
        }

        [Fact(DisplayName = "a new career starts on the current curve")]
        public void ANewCareerStartsOnTheCurrentCurve()
        {
            var h = Create();
            Eq(h.s.progress.xpCurve, XP_CURVE.version);
            var res = Restore(SaveJson(h.s));
            Num(res.state.progress.xp, h.s.progress.xp);
        }

        [Fact(DisplayName = "a finished shipment floats its XP up with its money, and the day keeps a tally of it")]
        public void AFinishedShipmentFloatsItsXpUpWithItsMoneyAndTheDayKeepsATallyOfIt()
        {
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments.Find(x => x.type == ShipmentType.outbound && x.status != ShipmentStatus.delivered);
            sh.loaded = sh.totalPallets;
            sh.deadline = h.s.time + 100;
            var ctx = h.Ctx();
            double before = h.s.metrics.xpToday ?? 0;
            double xp0 = h.s.progress.xp;
            ShipmentSystem.DeliverOutbound(ctx, sh);
            double gained = h.s.progress.xp - xp0;
            Ok(gained > 0);
            Num(h.s.metrics.xpToday ?? double.NaN, before + gained, "today’s XP at this site");
            var fl = ctx.fx.FindFirst(e => e is FloatEffect f && f.text.StartsWith("+$", StringComparison.Ordinal)) as FloatEffect;
            Ok(fl != null && fl.text.EndsWith($"+{Js.S(gained)} XP", StringComparison.Ordinal), $"the +$ float names the XP ({(fl != null ? fl.text : "none")})");
        }
    }
}
