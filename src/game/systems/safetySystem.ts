/**
 * SafetySystem — near misses and accidents where people on foot and forklifts
 * cross paths (config/safety.ts).
 *
 * Every tick, each person walking (in from the car park, between posts, out
 * to the car) is checked against the forklifts: one driving fast within arm's
 * reach is a near miss, once per person every so often. With pedestrian
 * barriers most of those passes are behind a rail and do not count. A few per
 * cent of near misses (fewer with safety training) are accidents: the person
 * is struck, taken off site and off work for a day, the company pays the
 * claim and loses reputation, and the player is told, with the upgrade that
 * would have helped. The rolls use a hash of the seed, the tick and the
 * person, not the game's main random stream, so nothing else moves.
 *
 * Runs after the staff system (people have moved) and before the economy.
 */
import type { GameState, SafetyState, StaffMember } from '../../types/game';
import { GAME_SECONDS_PER_SIM_SECOND } from '../config/balance';
import { SAFETY } from '../config/safety';
import type { SimContext } from '../simulation/context';
import { adjustReputation, notify, spend } from '../simulation/helpers';
import { members, setDownHeld } from './staffSystem';
import { clockString, fmtMoney } from '../../utils/format';

const GAME_HOUR = 3600 / GAME_SECONDS_PER_SIM_SECOND;

export function emptySafety(): SafetyState {
  return { nearMissesToday: 0, nearMisses: 0, accidents: 0, accidentDays: [], lastAccidentAt: -1 };
}

/** A fixed roll in 0..1 for one person on one tick (a hash of the seed, the tick and the id), so the main random stream stays untouched. */
export function safetyRoll(seed: number, tick: number, id: string, salt: number): number {
  let h = (2166136261 ^ seed ^ Math.imul(tick + 1, 0x9e3779b1) ^ salt) | 0;
  for (let i = 0; i < id.length; i++) h = Math.imul(h ^ id.charCodeAt(i), 16777619);
  h ^= h >>> 15;
  h = Math.imul(h, 2246822519);
  h ^= h >>> 13;
  h = Math.imul(h, 3266489917);
  h ^= h >>> 16;
  return (h >>> 0) / 4294967296;
}

/** Someone on their feet in the forklifts' way: walking in, between posts, or out. */
const AFOOT = new Set<StaffMember['status']>(['arriving', 'walking', 'leaving']);

export const hasBarriers = (s: GameState): boolean => (s.upgrades.pedestrianBarriers ?? 0) > 0;
export const hasSafetyTraining = (s: GameState): boolean => (s.upgrades.safetyTraining ?? 0) > 0;

export interface SafetyScore {
  score: number;
  reasons: { label: string; delta: number }[];
  nearMissesToday: number;
  /** Accidents in the last few days. */
  accidentsRecent: number;
}

/** The site's safety score now, and what made it. */
export function siteSafety(s: GameState): SafetyScore {
  const st = s.safety ?? emptySafety();
  const reasons: SafetyScore['reasons'] = [{ label: 'The floor as built', delta: SAFETY.base }];
  if (hasBarriers(s)) reasons.push({ label: 'Pedestrian barriers', delta: SAFETY.barriers });
  if (hasSafetyTraining(s)) reasons.push({ label: 'Safety training', delta: SAFETY.training });
  if (st.nearMissesToday > 0) reasons.push({ label: `${st.nearMissesToday} near miss${st.nearMissesToday === 1 ? '' : 'es'} today`, delta: SAFETY.nearMiss * st.nearMissesToday });
  const recent = st.accidentDays.filter((d) => s.day - d < SAFETY.accidentDays).length;
  if (recent > 0) reasons.push({ label: `${recent} accident${recent === 1 ? '' : 's'} in the last ${SAFETY.accidentDays} days`, delta: SAFETY.accident * recent });
  const score = Math.max(0, Math.min(100, reasons.reduce((a, r) => a + r.delta, 0)));
  return { score, reasons, nearMissesToday: st.nearMissesToday, accidentsRecent: recent };
}

/** Off work after an accident. */
export const injured = (s: GameState, m: StaffMember): boolean => (m.injuredUntil ?? -1) > s.time;

export function accident(ctx: SimContext, m: StaffMember, forkliftId: string): void {
  const { s } = ctx;
  const st = (s.safety ??= emptySafety());
  // a sorter struck mid-push: the train goes down in the rows before they are taken off (nothing leaves in their hands)
  setDownHeld(s, ctx.L, m);
  st.accidents++;
  st.accidentDays.push(s.day);
  if (st.accidentDays.length > 8) st.accidentDays.shift();
  st.lastAccidentAt = s.time;
  const where = m.indoor ? 'in the warehouse' : 'in the yard';
  // taken off site: off work until this time tomorrow, their post given up
  m.injuredUntil = s.time + SAFETY.offHours * GAME_HOUR;
  m.status = 'offsite';
  m.post = null;
  m.sorting = null;
  m.path = [];
  m.speed = 0;
  m.yieldTo = null;
  m.blockedFor = 0;
  m.onSiteSince = -1;
  delete m.bay;
  spend(ctx, SAFETY.claim, `Injury claim: ${m.name}`, 'fee');
  adjustReputation(s, SAFETY.reputation, 'safety');
  const fix = !hasBarriers(s) ? ' Pedestrian barriers (Upgrades → Site) keep people and forklifts apart.' : !hasSafetyTraining(s) ? ' Safety training (Upgrades → Site) makes an accident less likely.' : '';
  notify(
    ctx,
    'warning',
    'Accident on the floor',
    `${m.name} was struck by ${forkliftId} ${where} and is off work until ${clockString(m.injuredUntil)} tomorrow. The injury claim costs ${fmtMoney(SAFETY.claim)} and reputation ${SAFETY.reputation}.${fix}`,
    { kind: 'forklift', id: forkliftId },
    true,
    'upgrades',
  );
}

export function safetySystem(ctx: SimContext): void {
  const { s } = ctx;
  if (!s.staff) return;
  const st = (s.safety ??= emptySafety());
  const forklifts = Object.values(s.forklifts);
  const barriers = hasBarriers(s);
  const trained = hasSafetyTraining(s);
  for (const m of members(s)) {
    if (!AFOOT.has(m.status) || s.time - (m.nearMissAt ?? -1e9) < SAFETY.cooldown) continue;
    // someone who saw the forklift coming and stopped in good time is doing the right thing: the close call is a
    // forklift already within arm's reach as they pull up short, or one passing them close while they are on the move
    const stoppedShort = !!m.yieldTo && (m.yieldSince ?? -1) >= s.time - ctx.dt;
    if (!stoppedShort && (m.yieldTo || m.speed < SAFETY.walkerSpeed)) continue;
    for (const f of forklifts) {
      if (Math.abs(f.speed) < SAFETY.nearSpeed) continue;
      const dx = f.x - m.x;
      const dz = f.z - m.z;
      const reach = stoppedShort ? SAFETY.stopDistance : SAFETY.nearDistance;
      if (dx * dx + dz * dz > reach * reach) continue;
      m.nearMissAt = s.time;
      // behind a rail, most close passes are nothing
      if (barriers && safetyRoll(s.seed, s.tick, m.id, 1) >= SAFETY.barriersNearMiss) break;
      st.nearMissesToday++;
      st.nearMisses++;
      const chance = SAFETY.accidentChance * (trained ? SAFETY.trainingAccident : 1);
      if (safetyRoll(s.seed, s.tick, m.id, 2) < chance) accident(ctx, m, f.id);
      break;
    }
  }
}
