using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// The round 5 challenges' own set-up and measure (Config/Challenges: certs, audit, sign, ChallengeMeasure.grade): the
    /// site's certificates as if earned before the start, its audit booked for the next morning (its fee paid before the
    /// challenge began, so neither the cash nor the day's books show it), its specialist client signed, and the best grade
    /// an audit of the challenge's scheme earns in it.
    /// </summary>
    public static class ChallengeFeatures
    {
        /// <summary>Set up what a round 5 challenge starts with (after ChallengeSystem.Create has made the site and its run).</summary>
        public static void Prepare(GameState s, ChallengeDef d)
        {
            if (d.certs.Length == 0 && d.audit == null && d.sign == null) return;
            var book = s.progress.accreditation ??= new AccreditationBook();
            foreach (var id in d.certs)
            {
                if (Accreditation.ById(id) == null) continue;
                AccreditationSystem.Grant(book, new AuditRecord { site = s.siteId, scheme = id, grade = "A", day = s.day }, s);
            }
            var ctx = SimContext.Make(s, new List<SimEffect>(), TICK);
            var e = s.economy;
            if (d.audit != null)
            {
                // the fee was paid before the challenge began: none of it in the cash or the day's books
                double cash = e.cash, costs = e.costsToday, costsTotal = e.costsTotal, fees = e.feesToday, feesTotal = e.feesTotal;
                e.cash += 100000;
                AccreditationSystem.Book(ctx, d.audit, false, out _);
                e.cash = cash;
                e.costsToday = costs;
                e.costsTotal = costsTotal;
                e.feesToday = fees;
                e.feesTotal = feesTotal;
                e.ledger.RemoveAll(x => x.kind == LedgerKind.fee && x.label.StartsWith("Audit: "));
            }
            if (d.sign != null && Clients.ClientDef(d.sign) != null)
            {
                // the specialist client's offer, made as any offer is (every other client held back for the draw), and signed
                var held = new List<ContractOffer>();
                foreach (var c in Clients.CLIENTS)
                    if (c.name != d.sign) held.Add(new ContractOffer { id = $"HOLD-{c.name}", client = c.name, category = c.category, terms = new ContractTerms() });
                s.contracts.offers.AddRange(held);
                var o = ContractSystem.MakeOffer(s);
                s.contracts.offers.RemoveAll(x => x.id.StartsWith("HOLD-"));
                if (o != null)
                {
                    s.contracts.offers.Add(o);
                    ContractSystem.AcceptOffer(ctx, o.id);
                }
            }
        }

        /// <summary>The best grade an audit of the challenge's scheme has earned since it began (ChallengeMeasure.grade).</summary>
        public static double Grade(ChallengeDef d, ChallengeRun run, IList<GameState> states)
        {
            if (states.Count == 0 || d.audit == null) return 0;
            var h = states[0].progress?.accreditation?.history;
            if (h == null) return 0;
            double best = 0;
            foreach (var r in h)
                if (r.scheme == d.audit && r.day >= run.startDay) best = System.Math.Max(best, Challenges.GradeValue(r.grade));
            return best;
        }
    }
}
