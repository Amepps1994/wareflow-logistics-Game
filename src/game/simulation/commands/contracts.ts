/** Client contracts: accept or decline offers, cancel a running contract. */
import { acceptOffer as accept, cancelContract as cancel, cancelFee, declineOffer as decline } from '../../systems/contractSystem';
import { creditLeft } from '../helpers';
import { creditBlocker } from '../../ui-model/blockers';
import { setOffPeak } from '../../systems/offPeak';
import { fail, ok, type CommandEnv, type CommandResult } from './result';

export function contractCommands({ S, ctx }: CommandEnv) {
  function acceptOffer(offerId: string): CommandResult {
    const r = accept(ctx(), offerId);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  function declineOffer(offerId: string): CommandResult {
    const r = decline(ctx(), offerId);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  function cancelContract(contractId: string): CommandResult {
    const s = S();
    // the fee is a spend like any other: not past the credit line
    const c = s.contracts.active[contractId];
    const why = c?.status === 'active' ? creditBlocker(creditLeft(s), cancelFee(c)) : null;
    if (why) return fail(why);
    const r = cancel(ctx(), contractId);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  /** Agree off-peak deliveries with a client, or go back to any time (from the next midnight: systems/offPeak). */
  function setContractOffPeak(contractId: string, on: boolean): CommandResult {
    const r = setOffPeak(S(), contractId, on === true);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  return { acceptOffer, declineOffer, cancelContract, setContractOffPeak };
}
