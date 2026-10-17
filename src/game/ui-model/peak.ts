/**
 * The peak season as the Overview page shows it (config/peak.ts): what is
 * coming or how it is going, the company's figures so far, and the agency
 * crews at this site. Pure.
 */
import type { GameState } from '../../types/game';
import { PEAK, peakInfo, peakSpan, pctMore, type PeakPhase } from '../config/peak';
import { SHIFT_IDS, STAFF, wageRate } from '../config/staff';
import { effectiveFixtures } from '../config/sites';
import { agencyCrewAdds } from '../systems/staffSystem';

export interface PeakView {
  phase: Exclude<PeakPhase, 'none'>;
  daysToStart: number;
  dayIndex: number;
  days: number;
  daysLeft: number;
  firstDay: number;
  /** "late November to mid-December". */
  span: string;
  /** What the peak does, in words. */
  volumeText: string;
  /** The company's shipments, how many were late and its revenue over the peak so far (the days on record and today). */
  shipments: number;
  late: number;
  onTime: number | null;
  revenue: number;
  /** Agency crews at this site, the most it takes, what one adds here and what the next one costs a day (every shift). */
  crews: number;
  maxCrews: number;
  crewAdds: string;
  crewCostPerDay: number;
}

/** What one more agency crew costs a day at this site: its people on every shift at the premium, for the shift's eight hours. */
export function agencyCrewCost(s: GameState): number {
  const crews = s.staffing.agency ?? 0;
  let perHour = 0;
  for (const shift of SHIFT_IDS) {
    const sorters = s.staffing.roster.counts[shift].sorter;
    if (effectiveFixtures(s).sortingArea && sorters + crews < STAFF.maxSorters) perHour += wageRate('sorter', shift) * PEAK.crewPremium;
    if (crews === 0 && s.staffing.roster.counts[shift].clerk < 2) perHour += wageRate('clerk', shift) * PEAK.crewPremium;
  }
  return Math.round(perHour * 8);
}

export function peakView(states: GameState[], site: GameState): PeakView | null {
  const info = peakInfo(site.day);
  if (info.phase === 'none') return null;
  let shipments = 0;
  let late = 0;
  let revenue = 0;
  for (const st of states) {
    for (const d of st.economy.days) {
      if (d.day < info.firstDay || d.day > info.lastDay) continue;
      shipments += d.shipments;
      late += d.late;
      revenue += d.revenue;
    }
    if (st.day >= info.firstDay && st.day <= info.lastDay) {
      shipments += st.metrics.completedToday;
      late += st.metrics.lateToday;
      revenue += st.economy.revenueToday;
    }
  }
  return {
    phase: info.phase,
    daysToStart: info.daysToStart,
    dayIndex: info.dayIndex,
    days: PEAK.days,
    daysLeft: info.daysLeft,
    firstDay: info.firstDay,
    span: peakSpan(),
    volumeText: `The post and parcel carriers book ${pctMore(PEAK.volumeParcels)} more trucks and the other clients ${pctMore(PEAK.volumeGoods)} more; every pallet pays ${pctMore(PEAK.pay)} more.`,
    shipments,
    late,
    onTime: shipments ? (shipments - late) / shipments : null,
    revenue: Math.round(revenue),
    crews: site.staffing.agency ?? 0,
    maxCrews: PEAK.maxCrews,
    crewAdds: agencyCrewAdds(site),
    crewCostPerDay: agencyCrewCost(site),
  };
}
