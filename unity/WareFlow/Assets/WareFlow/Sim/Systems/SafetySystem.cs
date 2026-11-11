using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    public sealed class SafetyReason
    {
        public string label;
        public double delta;
    }

    public sealed class SafetyScore
    {
        public double score;
        public List<SafetyReason> reasons;
        public int nearMissesToday;
        /// <summary>Accidents in the last few days.</summary>
        public int accidentsRecent;
    }

    /// <summary>
    /// SafetySystem (the original `systems/safetySystem.ts`): near misses and accidents where people on foot and forklifts
    /// cross paths. Every tick, each person walking is checked against the forklifts: one driving fast within arm's reach
    /// is a near miss, once per person every so often. With pedestrian barriers most of those passes are behind a rail. A
    /// few per cent of near misses (fewer with safety training) are accidents. The rolls use a hash of the seed, the tick
    /// and the person, not the game's main random stream, so nothing else moves. Runs after the staff system.
    /// </summary>
    public static class SafetySystem
    {
        const double GAME_HOUR = 3600 / GAME_SECONDS_PER_SIM_SECOND;

        public static SafetyState EmptySafety() => new SafetyState { nearMissesToday = 0, nearMisses = 0, accidents = 0, accidentDays = new List<int>(), lastAccidentAt = -1 };

        /// <summary>A fixed roll in 0..1 for one person on one tick (a hash of the seed, the tick and the id), so the main random stream stays untouched.</summary>
        public static double SafetyRoll(int seed, long tick, string id, int salt)
        {
            unchecked
            {
                int h = (int)2166136261u ^ seed ^ ((int)(tick + 1) * (int)0x9e3779b1u) ^ salt;
                for (int i = 0; i < id.Length; i++) h = (h ^ id[i]) * 16777619;
                h ^= (int)((uint)h >> 15);
                h *= (int)2246822519u;
                h ^= (int)((uint)h >> 13);
                h *= (int)3266489917u;
                h ^= (int)((uint)h >> 16);
                return (uint)h / 4294967296.0;
            }
        }

        /// <summary>Someone on their feet in the forklifts' way: walking in, between posts, or out.</summary>
        static bool Afoot(StaffStatus st) => st == StaffStatus.arriving || st == StaffStatus.walking || st == StaffStatus.leaving;

        public static bool HasBarriers(GameState s) => s.upgrades.Get(UpgradeId.pedestrianBarriers) > 0;
        public static bool HasSafetyTraining(GameState s) => s.upgrades.Get(UpgradeId.safetyTraining) > 0;

        /// <summary>The site's safety score now, and what made it.</summary>
        public static SafetyScore SiteSafety(GameState s)
        {
            var st = s.safety ?? EmptySafety();
            var reasons = new List<SafetyReason> { new SafetyReason { label = "The floor as built", delta = SAFETY.@base } };
            if (HasBarriers(s)) reasons.Add(new SafetyReason { label = "Pedestrian barriers", delta = SAFETY.barriers });
            if (HasSafetyTraining(s)) reasons.Add(new SafetyReason { label = "Safety training", delta = SAFETY.training });
            // (round 7: the office's health and safety advisor)
            double advisor = s.staff != null ? OfficeEffects.Of(s).safetyScore : 0;
            if (advisor > 0) reasons.Add(new SafetyReason { label = "Health and safety advisor", delta = advisor });
            if (st.nearMissesToday > 0) reasons.Add(new SafetyReason { label = $"{st.nearMissesToday} near miss{(st.nearMissesToday == 1 ? "" : "es")} today", delta = SAFETY.nearMiss * st.nearMissesToday });
            int recent = st.accidentDays.Count(d => s.day - d < SAFETY.accidentDays);
            if (recent > 0) reasons.Add(new SafetyReason { label = $"{recent} accident{(recent == 1 ? "" : "s")} in the last {SAFETY.accidentDays} days", delta = SAFETY.accident * recent });
            double sum = 0;
            foreach (var r in reasons) sum += r.delta;
            double score = Math.Max(0, Math.Min(100, sum));
            return new SafetyScore { score = score, reasons = reasons, nearMissesToday = st.nearMissesToday, accidentsRecent = recent };
        }

        /// <summary>Off work after an accident.</summary>
        public static bool Injured(GameState s, StaffMember m) => (m.injuredUntil ?? -1) > s.time;

        public static void Accident(SimContext ctx, StaffMember m, string forkliftId)
        {
            var s = ctx.s;
            var st = s.safety ??= EmptySafety();
            // a sorter struck mid-push: the train goes down in the rows before they are taken off
            StaffSystem.SetDownHeld(s, ctx.L, m);
            st.accidents++;
            st.accidentDays.Add(s.day);
            if (st.accidentDays.Count > 8) st.accidentDays.RemoveAt(0);
            st.lastAccidentAt = s.time;
            string where = m.indoor ? "in the warehouse" : "in the yard";
            // taken off site: off work until this time tomorrow, their post given up
            m.injuredUntil = s.time + SAFETY.offHours * GAME_HOUR;
            m.status = StaffStatus.offsite;
            m.post = null;
            m.sorting = null;
            m.path = new List<Vec2>();
            m.speed = 0;
            m.yieldTo = null;
            m.blockedFor = 0;
            m.onSiteSince = -1;
            m.bay = null;
            // (on the real books the employer's liability insurer pays it above the excess: BusinessSystem.InjuryClaim)
            double claim = BusinessSystem.InjuryClaim(s);
            Helpers.Spend(ctx, claim, $"Injury claim: {m.name}", LedgerKind.fee);
            Helpers.AdjustReputation(s, SAFETY.reputation, ReputationCause.safety);
            string fix = !HasBarriers(s) ? " Pedestrian barriers (Upgrades → Site) keep people and forklifts apart." : !HasSafetyTraining(s) ? " Safety training (Upgrades → Site) makes an accident less likely." : "";
            Helpers.Notify(
                ctx,
                NotificationSeverity.warning,
                "Accident on the floor",
                $"{m.name} was struck by {forkliftId} {where} and is off work until {Format.ClockString(m.injuredUntil.Value)} tomorrow. The injury claim costs {Format.FmtMoney(claim)}{(Business.On(s) ? " (the insurer's excess: it pays the rest, and next month's premium rises)" : "")} and reputation {Js.S(SAFETY.reputation)}.{fix}",
                new EntityRef(EntityKind.forklift, forkliftId),
                true,
                NotificationLink.upgrades);
        }

        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            if (s.staff == null) return;
            var st = s.safety ??= EmptySafety();
            var forklifts = s.forklifts.Values;
            bool barriers = HasBarriers(s);
            bool trained = HasSafetyTraining(s);
            foreach (var m in StaffSystem.Members(s))
            {
                // (shorter while a crew on the pallet bonus is rushing: PolicySystem)
                // (longer with a health and safety advisor, and while their shift's lead is on site: round 7)
                if (!Afoot(m.status) || s.time - (m.nearMissAt ?? -1e9) < PolicySystem.NearMissCooldown(s, m)) continue;
                // someone who saw the forklift coming and stopped in good time is doing the right thing: the close call is
                // a forklift already within arm's reach as they pull up short, or one passing them close while they move
                bool stoppedShort = !string.IsNullOrEmpty(m.yieldTo) && (m.yieldSince ?? -1) >= s.time - ctx.dt;
                if (!stoppedShort && (!string.IsNullOrEmpty(m.yieldTo) || m.speed < SAFETY.walkerSpeed)) continue;
                foreach (var f in forklifts)
                {
                    if (Math.Abs(f.speed) < SAFETY.nearSpeed) continue;
                    double dx = f.x - m.x;
                    double dz = f.z - m.z;
                    double reach = stoppedShort ? SAFETY.stopDistance : SAFETY.nearDistance;
                    if (dx * dx + dz * dz > reach * reach) continue;
                    m.nearMissAt = s.time;
                    // behind a rail, most close passes are nothing
                    if (barriers && SafetyRoll(s.seed, s.tick, m.id, 1) >= SAFETY.barriersNearMiss) break;
                    st.nearMissesToday++;
                    st.nearMisses++;
                    double chance = SAFETY.accidentChance * (trained ? SAFETY.trainingAccident : 1) * ResearchSystem.AccidentFactor(s) * OfficeEffects.Of(s).accident;
                    if (SafetyRoll(s.seed, s.tick, m.id, 2) < chance) Accident(ctx, m, f.id);
                    break;
                }
            }
        }
    }
}
