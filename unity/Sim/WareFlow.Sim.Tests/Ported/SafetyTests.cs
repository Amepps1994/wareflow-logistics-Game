using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Group1Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/safety.test.ts: near misses, barriers, accidents and the safety record in a save.</summary>
    public class SafetyTests
    {
        /// <summary>Someone on the move right beside a forklift that is driving.</summary>
        static (StaffMember m, Forklift f) ClosePass(SimHarness h)
        {
            var f = h.s.forklifts.Values[0];
            f.speed = 3;
            var m = StaffSystem.Members(h.s).FindFirst(x => x.status != StaffStatus.offsite && x.post?.kind != "forklift");
            m.status = StaffStatus.walking;
            m.speed = 1.2;
            m.yieldTo = null;
            m.x = f.x + 0.6;
            m.z = f.z + 0.4;
            m.nearMissAt = -1e9;
            return (m, f);
        }

        [Fact(DisplayName = "a forklift driving fast past someone on foot is a near miss, counted once per person for a while; a parked one is not")]
        public void AForkliftDrivingFastPastSomeoneOnFootIsANearMiss()
        {
            var h = Create();
            Quiet(h.s);
            var (m, f) = ClosePass(h);
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 1);
            Num(m.nearMissAt ?? double.NaN, h.s.time);
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 1, "not again within the cooldown");
            h.s.time += SAFETY.cooldown + 1;
            f.speed = 0;
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 1, "a forklift standing still is no danger");
            f.speed = 3;
            m.x = f.x + 5;
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 1, "nor one five metres away");
            m.x = f.x + 0.6;
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 2);
            var score = SafetySystem.SiteSafety(h.s);
            Num(score.score, SAFETY.@base + 2 * SAFETY.nearMiss);
            Ok(score.reasons.Any(r => r.label.StartsWith("2 near misses", StringComparison.Ordinal)));
        }

        [Fact(DisplayName = "someone who stops in good time for a forklift is safe; one who has to pull up short with it already close is a near miss")]
        public void SomeoneWhoStopsInGoodTimeIsSafeOneWhoPullsUpShortIsANearMiss()
        {
            var h = Create();
            Quiet(h.s);
            var (m, f) = ClosePass(h);
            // stopped to give way, well before the forklift reached them: the close pass is nothing
            m.speed = 0;
            m.yieldTo = f.id;
            m.yieldSince = h.s.time - 2;
            f.speed = 4;
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 0, "waiting at the crossing");
            // pulled up short this tick with the forklift flat out two metres away
            m.yieldSince = h.s.time;
            m.x = f.x + 2;
            m.z = f.z;
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 1, "stopped short");
            // a slow forklift that close is not one
            m.nearMissAt = -1e9;
            f.speed = SAFETY.nearSpeed - 0.1;
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 1, "easing up to the dock");
            // nor one further off than the stop distance
            f.speed = 4;
            m.x = f.x + SAFETY.stopDistance + 0.3;
            SafetySystem.Run(h.Ctx());
            Eq(h.s.safety.nearMissesToday, 1, "seen in time");
        }

        [Fact(DisplayName = "pedestrian barriers make most close passes nothing, and the rolls are fixed by the seed and the tick")]
        public void PedestrianBarriersMakeMostClosePassesNothingAndTheRollsAreFixedByTheSeedAndTheTick()
        {
            Num(SafetySystem.SafetyRoll(1, 2, "ST-001", 1), SafetySystem.SafetyRoll(1, 2, "ST-001", 1));
            NotEq(SafetySystem.SafetyRoll(1, 2, "ST-001", 1), SafetySystem.SafetyRoll(1, 3, "ST-001", 1));
            NotEq(SafetySystem.SafetyRoll(1, 2, "ST-001", 1), SafetySystem.SafetyRoll(1, 2, "ST-002", 1));
            int Count(bool barriers)
            {
                var hh = Create();
                Quiet(hh.s);
                if (barriers) hh.s.upgrades[UpgradeId.pedestrianBarriers] = 1;
                var (m, _) = ClosePass(hh);
                for (int i = 0; i < 200; i++)
                {
                    hh.s.tick = i;
                    m.nearMissAt = -1e9;
                    m.status = StaffStatus.walking;
                    m.speed = 1.2;
                    m.injuredUntil = -1;
                    SafetySystem.Run(hh.Ctx());
                }
                return hh.s.safety.nearMissesToday;
            }
            int plain = Count(false);
            int railed = Count(true);
            Eq(plain, 200);
            Ok(railed > 40 && railed < 110, $"{railed} of 200 behind barriers");
            var h = Create();
            h.s.upgrades[UpgradeId.pedestrianBarriers] = 1;
            h.s.upgrades[UpgradeId.safetyTraining] = 1;
            Num(SafetySystem.SiteSafety(h.s).score, SAFETY.@base + SAFETY.barriers + SAFETY.training);
        }

        [Fact(DisplayName = "an accident takes the person off work for a day, costs the claim and reputation, and is told with the upgrade that helps")]
        public void AnAccidentTakesThePersonOffWorkForADayCostsTheClaimAndReputationAndIsTold()
        {
            var h = Create();
            Quiet(h.s);
            var (m, f) = ClosePass(h);
            double cash = h.s.economy.cash;
            double rep = h.s.reputation;
            int i = 0;
            for (; i < 400 && h.s.safety.accidents == 0; i++)
            {
                h.s.tick = i;
                m.nearMissAt = -1e9;
                m.status = StaffStatus.walking;
                m.speed = 1.2;
                SafetySystem.Run(h.Ctx());
            }
            Eq(h.s.safety.accidents, 1, $"an accident within {i} near misses");
            Eq(m.status, StaffStatus.offsite);
            Ok((m.injuredUntil ?? 0) > h.s.time);
            Ok(m.post == null);
            Num(h.s.economy.cash, cash - SAFETY.claim);
            Num(h.s.reputation, rep + SAFETY.reputation);
            Num(h.s.metrics.repToday != null && h.s.metrics.repToday.TryGetValue(ReputationCause.safety, out var rs) ? rs : double.NaN, SAFETY.reputation);
            var n = h.s.notifications.FindFirst(x => x.title == "Accident on the floor");
            Ok(n != null, "told");
            Ok(n.body.Contains(m.name) && n.body.Contains(f.id) && n.body.Contains("Pedestrian barriers"), n.body);
            Deep(n.entity, new EntityRef(EntityKind.forklift, f.id));
            Ok(SafetySystem.SiteSafety(h.s).accidentsRecent == 1);
            Ok(SafetySystem.SiteSafety(h.s).score <= SAFETY.@base + SAFETY.accident);
            // off the shift until tomorrow: the staff system does not call them back in
            h.Run(2);
            Eq(m.status, StaffStatus.offsite, "stays at home");
            var v = StaffViews.View(h.s);
            Ok(v.issues.Any(x => x.key == $"hurt:{m.id}"), "the Staff tab says so");
            Ok(v.safety.accidents == 1 && v.safety.accidentsRecent == 1);
            Ok(Views.Bottlenecks(h.s).Any(b => b.id == "safety" && b.tone == Tone.bad && b.upgrade == UpgradeId.pedestrianBarriers), "Needs attention points at the barriers");
            // the morning after, they are back on the roster
            h.s.time = m.injuredUntil.Value + 1;
            var back = StaffSystem.Members(h.s).FindFirst(x => x.id == m.id);
            Eq((back.injuredUntil ?? -1) > h.s.time, false);
        }

        [Fact(DisplayName = "the near misses of the day and the accidents survive a save, and a save from before safety starts clean")]
        public void TheNearMissesOfTheDayAndTheAccidentsSurviveASave()
        {
            var h = Create();
            Quiet(h.s);
            ClosePass(h);
            SafetySystem.Run(h.Ctx());
            h.s.safety.accidentDays.Add(h.s.day);
            var res = Restore(SaveJson(h.s));
            Ok(res != null);
            Eq(res.state.safety.nearMissesToday, 1);
            Assert.Equal(new List<int> { h.s.day }, res.state.safety.accidentDays);
            var raw = SaveJson(h.s);
            ((Newtonsoft.Json.Linq.JObject)raw["state"]).Remove("safety");
            var old = Restore(raw);
            Ok(old != null);
            Eq(old.state.safety.nearMissesToday, 0);
            Assert.Empty(old.state.safety.accidentDays);
        }
    }
}
