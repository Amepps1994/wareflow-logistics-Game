/**
 * One place for the reason something cannot be bought or opened yet, so the
 * site menu, the Upgrades tab and the Goals card all say it the same way.
 * Each helper returns one short sentence, or null once the condition is met.
 */
import { fmtMoney } from '../../utils/format';

/** "Opens at network level 2." while the network is below the level required. */
export function levelBlocker(level: number, required: number): string | null {
  return level < required ? `Opens at network level ${required}.` : null;
}

/** "Riverside Hub costs $30,000; $12,400 more needed." while the company cash is short of the cost. */
export function cashBlocker(cash: number, cost: number, what: string): string | null {
  return cash >= cost ? null : `${what} costs ${fmtMoney(cost)}; ${fmtMoney(cost - cash)} more needed.`;
}
