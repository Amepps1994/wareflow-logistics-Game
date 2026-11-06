using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using static WareFlow.Sim.Config.Contracts;

namespace WareFlow.Sim.UiModel
{
    public enum OffPeakVerdict { helps, moves, none, already }

    /// <summary>Off-peak now, asked for from midnight, back to any time from midnight, or at any time.</summary>
    public enum OffPeakStatus { off, toOff, toAny, any }

    public sealed class OffPeakCard
    {
        public string contractId;
        public string client;
        /// <summary>Off-peak now, asked for from midnight, back to any time from midnight, or at any time.</summary>
        public OffPeakStatus status;
        public double deliveriesPerDay;
        /// <summary>Dollars a day the 5 % takes off its deliveries (exact, from its terms).</summary>
        public double costPerDay;
        /// <summary>The site's deliveries an hour at the rush, with the agreements as they stand and with this one too.</summary>
        public double[] rushTrucks;
        /// <summary>Likely game minutes a delivery waits for a door at the rush, and in the hours after it (estimates).</summary>
        public double[] rushWait;
        public double[] afterWait;
        /// <summary>The forklifts' rush workload (share of their capacity), with and without (estimate); null with no crew.</summary>
        public double[] forklifts;
        /// <summary>Their workload in the hours after the rush, where the deliveries go (estimate); null with no crew.</summary>
        public double[] forkliftsAfter;
        public OffPeakVerdict verdict;
        /// <summary>One line on why.</summary>
        public string why;
    }

    public sealed class OffPeakAdvice
    {
        public List<OffPeakCard> cards = new List<OffPeakCard>();
        /// <summary>Shipments late today for want of a door or a forklift (what off-peak deliveries free at the rush).</summary>
        public int lateAtDoors;
        /// <summary>The clients whose deliveries the model expects to relieve the rush most for the money (verdict helps), at most three.</summary>
        public List<string> best = new List<string>();
        public string summary;
        public List<string> caveats = new List<string>();
    }

    /// <summary>
    /// Off-peak advice (the original `ui-model/offPeakAdvice.ts`): for each client with deliveries, what agreeing off-peak
    /// deliveries (Systems/OffPeak) would do, before the player asks: what it costs a day (exact: the 5 % on its delivered
    /// pallets), how many fewer deliveries come in the rush, how long a delivery is likely to wait for a door at the rush
    /// and in the hours after it (estimates, the capacity forecast's door-queue model: Systems/DockQueue), and the
    /// forklifts' rush workload. Pure and read-only: no random draw, nothing saved; the button is the client card's own
    /// "Ask for off-peak", which takes effect at midnight as before.
    ///
    /// Every client books on the same daily curve (Config/Contracts RateAt), so moving one out of the rush takes its share
    /// of the rush's deliveries away, and its deliveries come at the other hours instead, a little faster, with the one
    /// booking each rush would have brought put back by the rush's length (the hours just after it get busier). The
    /// comparison starts from the agreements in force at the next midnight (so a sixth client off-peak is weighed against
    /// the five already off it), and the effects of several clients do not simply add up.
    ///
    /// What it does not do is recommend (post-v1.15 report, D): a card says what the model expects as possible relief,
    /// with the exact cost and the jam it could move, ranks the clients by relief for the money, and leaves the choice to
    /// the player.
    /// </summary>
    public static class OffPeakViews
    {
        /// <summary>The game hours after a rush that its put-back bookings and the off-peak clients' faster booking land in.</summary>
        static readonly double[][] AFTER = After();

        static double[][] After()
        {
            var o = new double[TRAFFIC.rushHours.Length][];
            for (int i = 0; i < o.Length; i++)
            {
                double a = TRAFFIC.rushHours[i][0], b = TRAFFIC.rushHours[i][1];
                o[i] = new[] { b, b + (b - a) };
            }
            return o;
        }

        /// <summary>The booking rate just after each rush (both are normal hours).</summary>
        static readonly double AFTER_RATE = Js.Max(AFTER.Map(w => RateAt(w[0])));

        static double Round1(double x) => JsMath.Round(x * 10) / 10;

        /// <summary>
        /// The causes of a late shipment that fewer deliveries at the rush relieve: waiting at the gate, for a door, at the
        /// door for a forklift or for room in a lane, or on the public road behind a full yard (not stock, picking, sorting,
        /// storage, faults, the weather or road traffic).
        /// </summary>
        static readonly DelayCause[] RELIEVED = { DelayCause.gate, DelayCause.dock, DelayCause.assign, DelayCause.forklift, DelayCause.lanes, DelayCause.road };

        /// <summary>Late shipments today, for those causes, from which the site counts as pressed at the rush.</summary>
        public const int PRESSED_FROM = 3;

        /// <summary>Forklift load (share of capacity) from which an hour counts as busy: the forecast's warning mark.</summary>
        const double BUSY = 0.85;

        /// <summary>Is a contract's agreement in force from the next midnight on?</summary>
        static bool OffFromMidnight(Contract c) => c.offPeakChange != null ? c.offPeakChange.on : c.terms.offPeak == true;

        /// <summary>What the doors see for a set of clients off-peak: deliveries an hour at the rush, the waits, and the forklifts' load.</summary>
        struct Doors
        {
            public double rushTrucks;
            public double rushWait;
            public double afterWait;
            public double? forklifts;
            public double? forkliftsAfter;
        }

        /// <summary>What the doors see, for a set of clients off-peak (by contract id): deliveries an hour at the rush and after it, and the waits.</summary>
        static Doors DoorsWith(GameState s, HashSet<string> off)
        {
            var sup = CapacityForecast.SupplyOf(s);
            var active = s.contracts.active.Values.Filter(c => c.status == ContractStatus.active);
            double rushIn = 0;
            double afterIn = 0;
            double outRush = 0;
            double inMinutes = 0;
            double inTrucks = 0;
            double movesRush = 0;
            double movesAfter = 0;
            double conveyed = sup.conveyedShare;
            double inPer = conveyed * WORKLOAD.conveyorPerPallet + (1 - conveyed) * WORKLOAD.dockPerPallet;
            foreach (var c in active)
            {
                var t = c.terms;
                double perHour = t.inPerDay / 24;
                double pIn = Math.Min(InboundPallets(t.pallets), (t.outPerDay * OutboundPallets(t.pallets)) / Math.Max(0.1, t.inPerDay));
                inMinutes += t.inPerDay * (WORKLOAD.dockBase + pIn * inPer);
                inTrucks += t.inPerDay;
                outRush += (t.outPerDay * PEAK_LOAD) / 24;
                double outMoves = t.outPerDay * OutboundPallets(t.pallets) * WORKLOAD.outboundMoves;
                double inMoves = t.inPerDay * pIn * (conveyed + (1 - conveyed) * (sup.sortingArea ? WORKLOAD.sortedInboundMoves : 1));
                if (off.Contains(c.id))
                {
                    // none in the rush; the other hours a little busier, and each rush's one put-back booking after it
                    double putBack = 1 / (AFTER[0][1] - AFTER[0][0]);
                    afterIn += perHour * (AFTER_RATE / OffPeak.OFF_PEAK_RATE_MEAN) + putBack;
                    movesRush += (outMoves * PEAK_LOAD) / 24;
                    // its deliveries' moves land after the rush (a little faster booking, and the put-back one)
                    movesAfter += (outMoves * (AFTER_RATE / RATE_MEAN)) / 24 + (inMoves * (AFTER_RATE / OffPeak.OFF_PEAK_RATE_MEAN)) / 24 + (inMoves / Math.Max(0.1, t.inPerDay)) * putBack;
                }
                else
                {
                    rushIn += perHour * PEAK_LOAD;
                    afterIn += perHour * (AFTER_RATE / RATE_MEAN);
                    movesRush += ((outMoves + inMoves) * PEAK_LOAD) / 24;
                    movesAfter += ((outMoves + inMoves) * (AFTER_RATE / RATE_MEAN)) / 24;
                }
            }
            double minutes = inTrucks > 0 ? (inMinutes / inTrucks) * DockQueue.DOOR_QUEUE.inScale : 0;
            // the doors deliveries may use: their own and those open to both (the orders' overflow onto those is left out: an estimate)
            double doors = sup.conveyorDoors + sup.inForkliftDoors;
            double outShare = sup.bothDoors > 0 && sup.outDoors > 0 ? Math.Max(0, (outRush * WORKLOAD.dockBase) / 60 - (sup.outDoors - sup.bothDoors) * 0.8) / Math.Max(1, sup.bothDoors) : 0;
            double cDoors = Math.Max(0, doors - outShare);
            double Wait(double lambda) => lambda > 0 ? DockQueue.QueueWait(Math.Max(1, JsMath.Round(cDoors)), lambda, minutes, DockQueue.DOOR_QUEUE).wait + DockQueue.DOOR_QUEUE.assignMinutes : 0;
            // the forklifts at the rush: the forecast's fleet model on the crew of the tightest of the day's two rush shifts
            int crew = Math.Min(sup.crew[ShiftId.day], sup.crew[ShiftId.evening]);
            double cap = crew > 0 ? WORKLOAD.movesPerHour * JsMath.Pow(crew, WORKLOAD.fleetExponent) * sup.speed : 0;
            return new Doors
            {
                rushTrucks = rushIn,
                rushWait = Wait(rushIn),
                afterWait = Wait(afterIn),
                forklifts = cap > 0 ? movesRush / cap : (double?)null,
                forkliftsAfter = cap > 0 ? movesAfter / cap : (double?)null,
            };
        }

        static string Pct(double x) => Js.S(JsMath.Round(x * 100));

        /// <summary>The advice for every client with deliveries at site `s` (see above).</summary>
        public static OffPeakAdvice Advice(GameState s)
        {
            var caveats = new List<string>
            {
                "Waits are estimates from the door model the Contracts tab uses: trucks come in bunches, and a full sorting area, a slow unload or a breakdown keep doors busy longer than it can see.",
                "Moving a client out of the rush moves its deliveries to the hours after it; several clients off-peak do not add up to the sum of each one alone.",
                "Off-peak trades income for room at the rush. In test games it sometimes raised on-time deliveries and sometimes set off a jam after the rush; nothing here predicts which.",
            };
            var active = s.contracts.active.Values.Filter(c => c.status == ContractStatus.active && c.terms.inPerDay > 0);
            var baseSet = new HashSet<string>(active.Filter(OffFromMidnight).Map(c => c.id));
            var now = DoorsWith(s, baseSet);
            // what the site itself shows: orders and deliveries late today for want of a door or a forklift
            int lateAtDoors = 0;
            foreach (var k in RELIEVED) lateAtDoors += s.metrics.lateByCause.Get(k);
            bool pressed = lateAtDoors >= PRESSED_FROM;
            double fair = now.rushTrucks / Math.Max(1, active.Count(c => !baseSet.Contains(c.id)));
            var cards = active.Map(c =>
            {
                var status = c.offPeakChange != null ? (c.offPeakChange.on ? OffPeakStatus.toOff : OffPeakStatus.toAny) : c.terms.offPeak == true ? OffPeakStatus.off : OffPeakStatus.any;
                var anyTime = c.terms.Copy();
                anyTime.offPeak = false;
                var offPeak = c.terms.Copy();
                offPeak.offPeak = true;
                double costPerDay = ContractSystem.DailyValue(anyTime) - ContractSystem.DailyValue(offPeak);
                bool isOff = baseSet.Contains(c.id);
                // weigh this client off-peak against the rest as they stand (for one already off, what going back would undo)
                var without = new HashSet<string>(baseSet);
                without.Remove(c.id);
                var before = isOff ? DoorsWith(s, without) : now;
                Doors after;
                if (isOff) after = now;
                else
                {
                    var with = new HashSet<string>(baseSet) { c.id };
                    after = DoorsWith(s, with);
                }
                var card = new OffPeakCard
                {
                    contractId = c.id,
                    client = c.client,
                    status = status,
                    deliveriesPerDay = c.terms.inPerDay,
                    costPerDay = costPerDay,
                    rushTrucks = new[] { Round1(before.rushTrucks), Round1(after.rushTrucks) },
                    rushWait = new[] { Round1(before.rushWait), Round1(after.rushWait) },
                    afterWait = new[] { Round1(before.afterWait), Round1(after.afterWait) },
                    forklifts = before.forklifts != null && after.forklifts != null ? new[] { before.forklifts.Value, after.forklifts.Value } : null,
                    forkliftsAfter = before.forkliftsAfter != null && after.forkliftsAfter != null ? new[] { before.forkliftsAfter.Value, after.forkliftsAfter.Value } : null,
                    verdict = OffPeakVerdict.none,
                    why = "",
                };
                double saved = before.rushWait - after.rushWait;
                double spill = after.afterWait - before.afterWait;
                var fl = card.forklifts;
                var fa = card.forkliftsAfter;
                bool busyRush = fl != null && fl[0] >= BUSY;
                // the hours after the rush become the forklifts' new rush: the work moves rather than eases
                bool newRush = fa != null && fa[1] >= BUSY && fl != null && fa[1] > fl[1];
                string cost = Js.S(JsMath.Round(costPerDay));
                if (isOff)
                {
                    card.verdict = OffPeakVerdict.already;
                    card.why = $"Off-peak{(status == OffPeakStatus.toAny ? " until midnight" : "")}: it takes about {FmtWait(saved)} off a delivery's wait at the rush and costs ${cost} a day.";
                }
                else if (before.rushWait < DockQueue.DOOR_QUEUE.medium && !busyRush)
                {
                    card.why = $"No clear benefit: deliveries seldom wait for a door at the rush (about {FmtWait(before.rushWait)}) and the forklifts have room then, so it would cost ${cost} a day for little.";
                }
                else if (saved >= 1.5 && after.afterWait <= after.rushWait + 1)
                {
                    card.verdict = OffPeakVerdict.helps;
                    card.why = $"Possible relief: a delivery's wait at the rush about {FmtWait(before.rushWait)} → {FmtWait(after.rushWait)}, the hours after it {FmtWait(before.afterWait)} → {FmtWait(after.afterWait)}, for ${cost} a day. An estimate: it can still set off a jam after the rush.";
                }
                else if (spill > 0.5 || after.afterWait > after.rushWait + 1)
                {
                    card.verdict = OffPeakVerdict.moves;
                    card.why = $"It moves the wait rather than taking it away: the rush {FmtWait(before.rushWait)} → {FmtWait(after.rushWait)}, the hours after {FmtWait(before.afterWait)} → {FmtWait(after.afterWait)}, for ${cost} a day.";
                }
                else if (busyRush && fl != null && fl[0] - fl[1] >= 0.05 && newRush)
                {
                    card.verdict = OffPeakVerdict.moves;
                    card.why = $"It moves the forklifts' busy hour rather than easing it: at the rush about {Pct(fl[0])}% → {Pct(fl[1])}% busy, but after it {Pct(fa[0])}% → {Pct(fa[1])}%, for ${cost} a day.";
                }
                else if (busyRush && fl != null && fl[0] - fl[1] >= 0.05)
                {
                    card.verdict = OffPeakVerdict.helps;
                    card.why = $"Possible relief: it eases the forklifts at the rush (about {Pct(fl[0])}% → {Pct(fl[1])}% busy{(fa != null ? $", {Pct(fa[1])}% in the hours after" : "")}), for ${cost} a day. An estimate: it can still set off a jam after the rush.";
                }
                else
                {
                    card.why = $"No clear benefit: it takes little off the rush (a delivery's wait {FmtWait(before.rushWait)} → {FmtWait(after.rushWait)}) for ${cost} a day.";
                }
                // what the site itself shows, when the model sees little: said, not turned into advice. Asking a client off-peak
                // on the strength of the day's lates was measured (post-v1.15 report, D): it raised on-time deliveries at the van
                // unit and cost reputation and collapses at the grown site, so it stays the player's call
                if (card.verdict == OffPeakVerdict.none && pressed && before.rushTrucks - after.rushTrucks >= fair * 0.75)
                {
                    card.why += $" Still, {Js.S(lateAtDoors)} shipments were late today for want of a door or a forklift, and {c.client} sends about {Js.S(Round1(before.rushTrucks - after.rushTrucks))} of the {Js.S(Round1(before.rushTrucks))} deliveries an hour at the rush: asking may ease that, or move the jam into the hours after the rush. Your call.";
                }
                return card;
            });
            // best value first: wait taken off the rush (and the forklifts' relief), net of what it adds after, per dollar a day
            double Value(OffPeakCard k) =>
                (k.rushWait[0] - k.rushWait[1] - Math.Max(0, k.afterWait[1] - k.afterWait[0]) + (k.forklifts != null ? (k.forklifts[0] - k.forklifts[1]) * 10 : 0) + (k.rushTrucks[0] - k.rushTrucks[1]) * 2) / Math.Max(1, k.costPerDay);
            var helps = cards.Filter(k => k.verdict == OffPeakVerdict.helps);
            helps.StableSort((a, b) => Value(b) - Value(a));
            var top = helps.Count > 3 ? helps.GetRange(0, 3) : helps;
            var best = top.Map(k => k.contractId);
            string summary = cards.Count == 0
                ? "No client sends deliveries yet."
                : best.Count > 0
                    ? $"Most rush relief for the money, by the estimate: {string.Join(", ", top.Map(k => k.client))}. A trade, not a fix: ask one at a time and watch the hours after the rush."
                    : now.rushWait < DockQueue.DOOR_QUEUE.medium
                        ? $"Off-peak deliveries would cost money for little here: deliveries wait about {FmtWait(now.rushWait)} for a door at the rush."
                        : "No client stands out: moving any one of them moves the wait into the hours after the rush rather than taking it away.";
            return new OffPeakAdvice { cards = cards, lateAtDoors = lateAtDoors, best = best, summary = summary, caveats = caveats };
        }

        static string FmtWait(double m)
        {
            if (m < 0.75) return "under a minute";
            if (m < 1.5) return "a minute";
            return $"{Js.S(JsMath.Round(m))} min";
        }
    }
}
