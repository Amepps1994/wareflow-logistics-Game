/**
 * One place for the reason something cannot be bought or opened yet, so the
 * site menu, the Upgrades tab and the Goals card all say it the same way.
 * Each helper returns one short sentence, or null once the condition is met.
 */
import { CREDIT_LIMIT } from '../config/balance';
import { fmtMoney } from '../../utils/format';

/** "Opens at network level 2." while the network is below the level required. */
export function levelBlocker(level: number, required: number): string | null {
  return level < required ? `Opens at network level ${required}.` : null;
}

/** "Needs 65 reputation (you have 61)." while the company's reputation is below what is required. */
export function reputationBlocker(reputation: number, required: number): string | null {
  return reputation < required ? `Needs ${required} reputation (you have ${Math.floor(reputation)}).` : null;
}

/** "Riverside Hub costs $30,000; $12,400 more needed." while the company cash is short of the cost. */
export function cashBlocker(cash: number, cost: number, what: string): string | null {
  return cash >= cost ? null : `${what} costs ${fmtMoney(cost)}; ${fmtMoney(cost - cash)} more needed.`;
}

/** "That would pass the $15,000 credit line; $320 of credit is left." while a spend would end the run (helpers.creditLeft). */
export function creditBlocker(creditLeft: number, cost: number): string | null {
  return creditLeft >= cost ? null : `That would pass the ${fmtMoney(-CREDIT_LIMIT)} credit line; ${fmtMoney(Math.max(0, creditLeft))} of credit is left.`;
}
