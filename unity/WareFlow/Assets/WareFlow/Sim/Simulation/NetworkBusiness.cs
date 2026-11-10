using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;

namespace WareFlow.Sim
{
    /// <summary>
    /// The real business at the company level (Config/Business): switching a career over, and stopping work for a client
    /// who has not paid, at every site at once.
    /// </summary>
    public sealed partial class Network
    {
        /// <summary>Game days a client put on stop stays away (it has taken its work elsewhere).</summary>
        public const double STOP_AWAY_DAYS = 7;

        /// <summary>Why the career cannot be switched to the real business now, or null.</summary>
        public string RealBusinessBlocker()
        {
            if (progress.business != null) return "This career already keeps the real books.";
            if (Active.state.tutorial.active) return "Finish or skip the guided shift first.";
            if (progress.challenge != null) return "A challenge is played on the classic books.";
            if (GameOver) return "This career is over.";
            return null;
        }

        /// <summary>
        /// Switch the career to the real business, for good: every site opens its books (the rest of the month's rent, rates
        /// and insurance paid now), running contracts keep their terms until they renew, and from now work is invoiced.
        /// </summary>
        public NetworkResult StartRealBusiness()
        {
            string why = RealBusinessBlocker();
            if (why != null) return new NetworkResult { ok = false, message = why };
            var lead = Active.state;
            BusinessSystem.Begin(progress, CareerSeed, lead.day);
            foreach (var id in Order())
            {
                var sim = sites[id];
                BusinessSystem.OpenSite(SimContext.Make(sim.state, sim.effects, TICK), false);
            }
            Settle();
            var ctx = LeadContext();
            Helpers.Notify(
                ctx,
                NotificationSeverity.success,
                "WareFlow now keeps real books",
                "From now your work is invoiced and paid on each client's terms, the bank lends against your invoices, the building's rent, rates and insurance are paid a month ahead, payroll goes out at midnight, and people resign and are recruited. Running contracts keep their terms until they renew. The Finance tab has the accounts.",
                null,
                true,
                NotificationLink.finance);
            return new NetworkResult { ok = true, message = "WareFlow now keeps real books." };
        }

        /// <summary>Why work for this client cannot be stopped now, or null: it must owe an overdue invoice and still have work running.</summary>
        public string StopWorkBlocker(string client)
        {
            var b = progress.business;
            if (b == null) return "Only a career that keeps the real books can stop work for a client.";
            if (BusinessViews.Overdue(b, Active.state.time, client) <= 0) return $"{client} owes nothing overdue.";
            foreach (var st in States)
                foreach (var c in st.contracts.active.ValuesInPlace)
                    if (c.status == ContractStatus.active && c.client == client) return null;
            return $"{client} has no work running.";
        }

        /// <summary>
        /// Stop work for a client who has not paid: its contracts end at every site, with no cancellation fee and no
        /// reputation lost (it is in breach), and it stays away a week. What it owes is still collected.
        /// </summary>
        public NetworkResult StopWork(string client)
        {
            string why = StopWorkBlocker(client);
            if (why != null) return new NetworkResult { ok = false, message = why };
            int ended = 0;
            foreach (var id in Order())
            {
                var sim = sites[id];
                var ctx = SimContext.Make(sim.state, sim.effects, TICK);
                foreach (var c in sim.state.contracts.active.Values)
                {
                    if (c.status != ContractStatus.active || c.client != client) continue;
                    ContractSystem.EndAs(ctx, c, ContractStatus.terminated);
                    ended++;
                }
            }
            var all = progress.clients ??= new Dictionary<string, ClientStanding>();
            if (!all.TryGetValue(client, out var standing)) all[client] = standing = new ClientStanding();
            standing.awayUntil = Active.state.time + STOP_AWAY_DAYS * DAY_SIM_SECONDS;
            Helpers.Notify(LeadContext(), NotificationSeverity.warning, $"Work stopped for {client}", $"{Format.Plural(ended, "contract")} ended for not paying: no fee and no reputation lost. What {client} owes is still collected; booked trucks still come.", null, true, NotificationLink.finance);
            return new NetworkResult { ok = true, message = $"Stopped work for {client}." };
        }
    }
}
