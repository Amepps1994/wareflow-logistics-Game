using System.Collections.Generic;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;

namespace WareFlow.Sim.Commands
{
    /// <summary>
    /// Client contracts (the original `commands/contracts.ts`): accept or decline offers, cancel a running contract,
    /// off-peak deliveries; and the Dock schedule's rebookings (`commands/appointments.ts`).
    /// </summary>
    public sealed partial class GameCommands
    {
        public CommandResult AcceptOffer(string offerId) => AcceptOffer(offerId, TermsChoice.standard);

        /// <summary>Accept an offer on the terms chosen: as offered, strict (more pay for a higher on-time share) or relaxed.</summary>
        public CommandResult AcceptOffer(string offerId, TermsChoice choice)
        {
            var r = ContractSystem.AcceptOffer(Ctx(), offerId, choice);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        /// <summary>Ask an offer's client for more pay, once an offer.</summary>
        public CommandResult CounterOffer(string offerId)
        {
            var r = ContractSystem.CounterOffer(Ctx(), offerId);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        /// <summary>Answer a client's ask for more this term (VolumeSystem): "yes", "better" (a better rate) or "no".</summary>
        public CommandResult AnswerVolumeAsk(string contractId, string answer)
        {
            var r = VolumeSystem.Answer(Ctx(), contractId, answer);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        /// <summary>Name a client a key account (its work first), or stop (KeyAccountSystem).</summary>
        public CommandResult SetKeyAccount(string contractId, bool on)
        {
            var r = KeyAccountSystem.SetKey(Ctx(), contractId, on);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        public CommandResult DeclineOffer(string offerId)
        {
            var r = ContractSystem.DeclineOffer(Ctx(), offerId);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        public CommandResult CancelContract(string contractId)
        {
            var s = S();
            // the fee is a spend like any other: not past the credit line
            var c = s.contracts.active[contractId];
            string why = c?.status == ContractStatus.active ? Blockers.CreditBlocker(Helpers.CreditLeft(s), ContractSystem.CancelFee(c)) : null;
            if (why != null) return Fail(why);
            var r = ContractSystem.CancelContract(Ctx(), contractId);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        /// <summary>Agree off-peak deliveries with a client, or go back to any time (from the next midnight: OffPeak).</summary>
        public CommandResult SetContractOffPeak(string contractId, bool on)
        {
            var r = OffPeak.SetOffPeak(S(), contractId, on);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        /// <summary>Move one booked arrival by a quarter-hour step (negative: earlier).</summary>
        public CommandResult RebookArrival(string truckId, double minutes)
        {
            var c = Ctx();
            var r = Appointments.MoveArrival(c, truckId, minutes);
            if (r.ok) c.fx.Add(new SoundEffect { id = SoundId.click });
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        /// <summary>Put a moved booking back in its first slot.</summary>
        public CommandResult UndoRebooking(string truckId)
        {
            var r = Appointments.UndoArrival(Ctx(), truckId);
            return r.ok ? Ok(r.message) : Fail(r.message);
        }

        /// <summary>
        /// Apply a spread the Dock schedule showed, move by move in its order: each is checked again as it is made, so one
        /// the game has overtaken meanwhile is skipped and named.
        /// </summary>
        public CommandResult ApplyArrivalPlan(List<PlannedMove> moves, bool paid = false)
        {
            var c = Ctx();
            if (moves == null || moves.Count == 0) return Fail("Nothing to move: the arrivals are already as spread as the schedule can make them.");
            int made = 0;
            double fees = 0;
            var skipped = new List<string>();
            foreach (var m in moves)
            {
                if (m == null || m.truckId == null) continue;
                if (!paid && Appointments.FreeLeft(c.s) == 0)
                {
                    skipped.Add($"{m.truckId}: no free changes left today");
                    continue;
                }
                var r = Appointments.MoveArrival(c, m.truckId, m.minutes);
                if (r.ok)
                {
                    made++;
                    fees += r.fee;
                }
                else skipped.Add($"{m.truckId}: {r.message}");
            }
            if (made > 0) c.fx.Add(new SoundEffect { id = SoundId.click });
            string cost = fees != 0 ? $" Carrier fees ${Js.S(fees)}." : "";
            string skip = skipped.Count > 0 ? $" Not moved: {string.Join("; ", skipped)}" : "";
            return made > 0 ? Ok($"Moved {made} arrival{(made == 1 ? "" : "s")}.{cost}{skip}") : Fail($"No arrival moved.{skip}");
        }
    }
}
