using System.Collections.Generic;
using WareFlow.Sim.Systems;

namespace WareFlow.Sim.Config
{
    /// <summary>
    /// What the company group of achievements reads (round 5, Achievements): the research programme, the trade league's
    /// trophies, the accreditation record, the contracts at every site and the staff who have been on a course. Every read
    /// is of records a career keeps anyway, so a career from before them earns these quietly on its first check, as the
    /// other groups do.
    /// </summary>
    public static class CompanyFacts
    {
        /// <summary>Research projects finished.</summary>
        public static int Researched(AchievementFacts f) => f.progress?.research?.done?.Count ?? 0;

        /// <summary>A company focus (a tier-3 project) is finished.</summary>
        public static bool FocusDone(AchievementFacts f)
        {
            var done = f.progress?.research?.done;
            if (done == null) return false;
            foreach (var id in done)
                if (Research.ById(id)?.focus == true) return true;
            return false;
        }

        /// <summary>Trophies won: league months (`league`) or trade awards (not).</summary>
        public static int Trophies(AchievementFacts f, bool league)
        {
            var list = f.progress?.league?.trophies;
            if (list == null) return 0;
            int n = 0;
            foreach (var t in list)
                if ((t.kind == "league") == league) n++;
            return n;
        }

        /// <summary>A month has been played (or is being played) in the National Logistics League or above (round 7: the Premier).</summary>
        public static bool National(AchievementFacts f) => DivisionPlayed(f, League.NATIONAL_DIVISION);

        /// <summary>A month has been played (or is being played) in this division (League.DIVISIONS index) or a higher one.</summary>
        public static bool DivisionPlayed(AchievementFacts f, int division)
        {
            var lg = f.progress?.league;
            if (lg == null) return false;
            if ((lg.division ?? -1) >= division) return true;
            foreach (var m in lg.months)
                if (m.division >= division) return true;
            return false;
        }

        /// <summary>An audit has been passed (`aaPlus`: at grade AA, unannounced).</summary>
        public static bool Passed(AchievementFacts f, bool aaPlus)
        {
            var h = f.progress?.accreditation?.history;
            if (h == null) return false;
            foreach (var r in h)
                if (r.grade != null && (!aaPlus || (r.grade == "AA" && r.unannounced))) return true;
            return false;
        }

        /// <summary>Different schemes held somewhere in the company now.</summary>
        public static int SchemesHeld(AchievementFacts f)
        {
            if (f.progress?.accreditation == null || f.states == null || f.states.Count == 0) return 0;
            return AccreditationSystem.SchemesHeld(f.progress, f.states[0].time).Count;
        }

        static IEnumerable<Contract> Contracts(AchievementFacts f)
        {
            if (f.states == null) yield break;
            foreach (var s in f.states)
            {
                foreach (var c in s.contracts.active.ValuesInPlace) yield return c;
                foreach (var c in s.contracts.past) yield return c;
            }
        }

        /// <summary>A specialist client (one that works only with accredited sites) has signed at some site.</summary>
        public static bool Specialist(AchievementFacts f)
        {
            if (f.progress?.accreditation == null) return false;
            foreach (var c in Contracts(f))
                if (Accreditation.OfClient(c.client) != null) return true;
            return false;
        }

        /// <summary>Some running contract is a key account.</summary>
        public static bool KeyAccount(AchievementFacts f)
        {
            foreach (var c in Contracts(f))
                if (c.key == true && c.status == ContractStatus.active) return true;
            return false;
        }

        /// <summary>People on the payroll, at every site, who have been on a course.</summary>
        public static int Trained(AchievementFacts f)
        {
            if (f.states == null) return 0;
            int n = 0;
            foreach (var s in f.states)
                foreach (var m in s.staff.ValuesInPlace)
                    if (m.course != null) n++;
            return n;
        }
    }
}
