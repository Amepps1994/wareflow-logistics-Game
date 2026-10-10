/** Client contracts: accept or decline offers, cancel a running contract. */
import { acceptOffer as accept, cancelContract as cancel, declineOffer as decline } from '../../systems/contractSystem';
import { fail, ok, type CommandEnv, type CommandResult } from './result';

export function contractCommands({ ctx }: CommandEnv) {
  function acceptOffer(offerId: string): CommandResult {
    const r = accept(ctx(), offerId);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  function declineOffer(offerId: string): CommandResult {
    const r = decline(ctx(), offerId);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  function cancelContract(contractId: string): CommandResult {
    const r = cancel(ctx(), contractId);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  return { acceptOffer, declineOffer, cancelContract };
}
