/**
 * What an upgrade would change, before it is bought: the capacity forecast (systems/capacityForecast, the Contracts
 * tab's figures) now and with the upgrade, limit by limit, for the upgrades it models (another forklift, a dock, the
 * speed kit, automated sorting, a charger, the battery upgrade, the sorting area, rack space); whether it touches the
 * likely bottleneck; and whether it goes at what is holding the site up today (the delay breakdown and the forklifts'
 * congestion). Every figure is an estimate from that one model, and says so; the site itself is not touched.
 */
import type { GameState, UpgradeId } from '../../types/game';
import { capacityForecast, upgradeModelled, type CapacityForecast, type CapacityId } from '../systems/capacityForecast';
import { delayView, fleetCongestion, lostText } from './delays';
import { LIMIT_LABEL, loadTone, waitText } from './capacity';
import type { Tone } from './describe';

export interface UpgradeImpact {
  /** "At the busiest hour: Forklifts 92% → about 81% (estimate).", or '' where the forecast does not model it. */
  load: string;
  loadTone: Tone;
  /** Whether it goes at today's biggest hold-up, or would add to one ('' when there is nothing to say). */
  fit: string;
  fitTone: Tone;
}

const whole = (x: number | null) => (x === null ? null : Math.round(x * 100));
const pct = (x: number) => `${Math.round(x * 100)}%`;

/** The limits whose whole-percent figure the upgrade moves, before and after (null: the site has no such limit). */
export function upgradeChanges(now: CapacityForecast, then: CapacityForecast): { id: CapacityId; a: number | null; b: number | null }[] {
  return now.dimensions
    .map((d) => {
      const e = then.dimensions.find((x) => x.id === d.id)!;
      return { id: d.id, a: d.applicable ? whole(d.utilisation) : null, b: e.applicable ? whole(e.utilisation) : null };
    })
    .filter((c) => c.a !== c.b);
}

/** "Wait for the order door at the rush: about 9 min → a few minutes (estimate)." for each door queue a change shortens by 2+ minutes from a medium or high risk. */
export function queueEase(now: CapacityForecast, then: CapacityForecast): string {
  const qs = (f: CapacityForecast) => f.dimensions.find((d) => d.id === 'docks')?.queue ?? [];
  const after = qs(then);
  const parts: string[] = [];
  for (const q of qs(now)) {
    if (q.risk === 'low') continue;
    const b = after.find((x) => x.direction === q.direction)?.waitMinutes ?? 0;
    if (q.waitMinutes - b < 2) continue;
    const where = q.shared ? 'a door' : `${q.doors === 1 ? 'the' : 'an'} ${q.direction === 'inbound' ? 'delivery' : 'order'} door`;
    const line = `Wait for ${where} at the rush: ${waitText(q.waitMinutes)} → ${waitText(b)}`;
    if (!parts.includes(line)) parts.push(line);
  }
  return parts.length ? `${parts.join('; ')} (estimate).` : '';
}

export function upgradeImpact(s: GameState, id: UpgradeId): UpgradeImpact {
  const out: UpgradeImpact = { load: '', loadTone: 'neutral', fit: '', fitTone: 'neutral' };
  const signed = Object.values(s.contracts.active).some((c) => c.status === 'active');
  const now = signed ? capacityForecast(s) : null;
  if (now && upgradeModelled(id)) {
    const then = capacityForecast(s, { upgrade: id });
    const changes = upgradeChanges(now, then);
    if (!changes.length) {
      out.load = `No limit moves at the busiest hour${id === 'buyForklift' && !s.staffing.roster.autoCrew ? ': no operator is rostered for another forklift' : ''} (estimate).`;
    } else {
      const parts = changes.map((c) => (c.a === null ? `${LIMIT_LABEL[c.id]} about ${c.b}% (new)` : `${LIMIT_LABEL[c.id]} ${c.a}% → about ${c.b}%`));
      out.load = `At the busiest hour: ${parts.join(', ')} (estimate).`;
    }
    // a door queue the upgrade shortens (another dock): the wait, apart from the share of door time
    const waits = queueEase(now, then);
    if (waits) out.load += ` ${waits}`;
    // say so when the limit that gives first stays where it is
    const top = now.bottleneck ? now.dimensions.find((d) => d.id === now.bottleneck) : undefined;
    const queueEased = top?.id === 'docks' && !!waits;
    if (top && now.status !== 'room' && !queueEased && !changes.some((c) => c.id === top.id)) out.load += ` It leaves the likely bottleneck as it is: ${LIMIT_LABEL[top.id]} about ${whole(top.utilisation)}%.`;
    out.loadTone = then.overall === null ? 'neutral' : loadTone(then.overall);
  }
  // does it go at what held the site up today?
  const jam = fleetCongestion(s);
  const delays = delayView(s);
  const top = delays.advice;
  const row = top ? delays.rows.find((r) => r.cause === top.cause) : undefined;
  // the forecast's likely bottleneck takes one forklift at a time (or is the sorters): another forklift does not ease it
  const laneLimit = !!now && now.status !== 'room' && (now.bottleneck === 'sorting' || now.bottleneck === 'doorLanes' || now.bottleneck === 'sorters');
  if (id === 'buyForklift' && !!now && now.status !== 'room' && now.bottleneck === 'docks') {
    out.fit = 'The doors are the likely bottleneck: trucks wait for a free door, and another forklift does not add one.';
    out.fitTone = 'warn';
  } else if (id === 'buyForklift' && laneLimit) {
    out.fit =
      now.bottleneck === 'sorters'
        ? 'The sorters are the likely bottleneck: another forklift would not scan pallets any faster.'
        : `${now.bottleneck === 'sorting' ? 'The sorting area' : 'A door lane'} is the likely bottleneck, and it takes one forklift at a time: another forklift would queue for it.`;
    out.fitTone = 'warn';
  } else if (id === 'buyForklift' && jam.congested) {
    out.fit = `Your forklifts spent ${pct(jam.share)} of their working time today waiting on each other: another one adds to the queues.`;
    out.fitTone = 'warn';
  } else if (id === 'buyForklift' && top?.cause === 'lanes' && row) {
    // jobs held back for full lanes: the lanes are the limit, not the forklifts
    out.fit = `Trucks lost ${lostText(row.minutes)} today while their jobs waited for lanes that had all the forklifts they take: another one would mostly wait too.`;
    out.fitTone = 'warn';
  } else if (top && row && !top.congested && top.upgrade === id) {
    out.fit = `Goes at today's biggest hold-up: ${row.label.toLowerCase()}, ${lostText(row.minutes)} lost so far.`;
    out.fitTone = 'good';
  } else if (top?.congested && top.upgrade === id) {
    out.fit = 'Spreads the forklift traffic that held trucks up today over more lanes.';
    out.fitTone = 'good';
  }
  return out;
}
