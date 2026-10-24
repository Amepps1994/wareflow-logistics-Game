import { useState, type MouseEvent } from 'react';
import { useSim, deepEqual } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { LOAD_MARK, contractsView, type ContractCard, type OfferCard } from '../../../game/ui-model/contracts';
import { shortRows } from '../../../game/ui-model/capacity';
import { offPeakAdvice, type OffPeakCard } from '../../../game/ui-model/offPeakAdvice';
import type { CapacityAction, CapacityRow, CapacityView, DoorQueueLine } from '../../../game/ui-model/capacity';
import { siteDef } from '../../../game/config/sites';
import { SLA } from '../../../game/config/contracts';
import { audio } from '../../../game/audio/audioService';
import { Button, Chip, IconTile, Section, cx } from '../../ui/primitives';
import { IconCalendarClock, IconClock, IconHandshake } from '../../ui/icons';
import { Note, panelStyles as ps } from './common';
import cs from './ContractsPanel.module.css';

/** Contracts tab: the site's workload, offers to accept or decline, running clients and their service level. */
export function ContractsPanel() {
  const v = useSim(contractsView, deepEqual);
  const offPeak = useSim((st) => offPeakAdvice(st).summary, deepEqual);
  const site = siteDef(useSim((st) => st.siteId));
  const renewals = v.offers.filter((o) => o.renewal).length;
  return (
    <div className={ps.view}>
      <header className={ps.head} style={{ gridTemplateColumns: 'auto 1fr' }}>
        <IconTile icon={IconHandshake} tone="info" size="lg" />
        <div className={ps.headText}>
          <span className={ps.eyebrow}>Clients · {site.code}</span>
          <h2 className={ps.title}>Contracts</h2>
          <span className={ps.subtitle}>
            {v.active.length} client{v.active.length === 1 ? '' : 's'} · about {v.dailyTotal} a day
          </span>
        </div>
      </header>

      <Workload load={v.load} />

      <Section title="Offers" aside={v.offers.length ? `${v.offers.length} open` : v.reach}>
        {v.offers.length ? (
          <div className={cs.cards}>
            {v.offers.map((o) => (
              <Offer key={o.id} o={o} />
            ))}
          </div>
        ) : (
          <p className={ps.hint}>
            No offers right now.{v.nextOffer ? ` The next client should get in touch in ${v.nextOffer}.` : ''} {v.payNote}.
          </p>
        )}
        {v.offers.length ? (
          <p className={ps.hint}>
            {renewals ? 'A renewal keeps a client on for another term, on its new terms. ' : ''}
            {v.payNote}. {v.reach}.
          </p>
        ) : null}
      </Section>

      <Section title="Clients" aside={v.active.length ? `${v.dailyTotal} a day` : undefined}>
        {v.active.length ? (
          <div className={cs.cards}>
            <p className={ps.hint} title="Off-peak deliveries: a client delivers outside the rush for 5% less a pallet, from the next midnight">
              <b>Off-peak deliveries:</b> {offPeak}
            </p>
            {v.active.map((c) => (
              <Client key={c.id} c={c} />
            ))}
          </div>
        ) : (
          <p className={ps.hint}>No clients: no trucks will come. Accept an offer to get work in.</p>
        )}
      </Section>

      {v.past.length ? (
        <Section title="Past clients">
          <div className={ps.list}>
            {v.past.map((p) => (
              <div key={p.id} className={ps.row} style={{ gridTemplateColumns: 'minmax(0, 1fr) auto' }}>
                <span className={ps.rowName}>{p.client}</span>
                <Chip tone={p.tone} iconless>
                  {p.outcome}
                </Chip>
              </div>
            ))}
          </div>
        </Section>
      ) : null}
    </div>
  );
}

/**
 * The rows the tab lists: every limit the site has, and the sorting area as not built where it is missing (a hub has
 * its sort hall, but no forklift lane in it: its sorters row carries the limit, and the lane's row is left out).
 */
const listed = (r: CapacityRow) => r.pct !== null || (r.id === 'sorting' && r.note === 'no sorting area');

/**
 * The site's rush-hour capacity: what gives first and why at the top, the door waits, the tightest limits, and every
 * limit a press away (folded by default: at 1280×720 seven bars pushed the bottleneck's line and the offers off screen).
 */
function Workload({ load }: { load: CapacityView }) {
  const [all, setAll] = useState(false);
  const rows = load.rows.filter(listed);
  const short = shortRows(rows);
  const shown = all ? rows : short;
  return (
    <div className={cs.load}>
      <div className={cs.loadHead}>
        <span>Rush-hour capacity</span>
        <Chip tone={load.tone}>
          {load.label}
          {load.overall !== null ? ` · ${load.overall}%` : ''}
        </Chip>
      </div>
      {load.headline ? (
        <p className={cs.loadWhy}>
          <b className={cs[`text-${load.tone}`]}>{load.headline}</b> {load.why} {load.advice}
        </p>
      ) : null}
      <CapacityActions actions={load.actions} />
      <DoorQueues lines={load.doorQueues} />
      <div id="capacity-limits" className={cs.limits}>
        {shown.map((r) => (
          <LoadBar key={r.id} row={r} />
        ))}
      </div>
      {rows.length > short.length ? (
        <button type="button" className={cs.moreLimits} aria-expanded={all} aria-controls="capacity-limits" onClick={() => setAll((x) => !x)}>
          {all ? 'Show the tightest limits only' : `All ${rows.length} limits`}
        </button>
      ) : null}
      {load.risks.length ? (
        <ul className={cs.risks} aria-label="Not in the figures">
          {load.risks.map((r) => (
            <li key={r}>{r}</li>
          ))}
        </ul>
      ) : null}
      <p className={cs.loadHint}>
        {load.basis} Past the mark ({Math.round(LOAD_MARK * 100)}%) trucks start to queue.
      </p>
    </div>
  );
}

/** The door waits worth a line: a wait at the rush, not a share of capacity, so not a bar. */
function DoorQueues({ lines }: { lines: DoorQueueLine[] }) {
  if (!lines.length) return null;
  return (
    <>
      <ul className={cs.queues} aria-label="Door waits at the rush">
        {lines.map((q) => (
          <li key={q.direction} className={cs[`text-${q.tone}`]}>
            {q.text}
          </li>
        ))}
      </ul>
      <div className={cs.loadActions}>
        <Button size="sm" variant="ghost" icon={IconCalendarClock} title="Booked arrivals you can move to quieter quarter-hours (B)" onClick={() => useUiStore.getState().openTab('schedule')}>
          Dock schedule
        </Button>
      </div>
    </>
  );
}

/** Buttons for what would help: the upgrade, the Staff tab, or the place in the warehouse. */
function CapacityActions({ actions }: { actions: CapacityAction[] }) {
  if (!actions.length) return null;
  const run = (a: CapacityAction) => {
    const ui = useUiStore.getState();
    if (a.kind === 'upgrade') ui.openTab('upgrades');
    else if (a.kind === 'staff') ui.openTab('staff');
    else {
      ui.select(a.entity);
      ui.requestCamera({ kind: 'focus', entity: a.entity });
    }
  };
  return (
    <div className={cs.loadActions}>
      {actions.map((a) => (
        <Button key={`${a.kind}:${a.label}`} size="sm" variant="ghost" onClick={() => run(a)}>
          {a.label}
        </Button>
      ))}
    </div>
  );
}

const pct = (n: number) => Math.min(100, Math.max(0, n));

/** A capacity bar: the load now, and (for an offer) what it would become; a limit the site does not have reads as such. */
function LoadBar({ row }: { row: CapacityRow }) {
  const { label, pct: now, after, note } = row;
  const flag = row.bottleneck && row.tone !== 'good' ? ' · likely bottleneck' : '';
  if (now === null) {
    return (
      <div className={cx(cs.bar, cs.barNone)}>
        <span className={cs.barLabel}>{label}</span>
        <span className={cs.barNote}>{note}</span>
        <span className={cs.barValue} aria-label={`${label}: ${note}`}>
          —
        </span>
      </div>
    );
  }
  const shownAfter = after ?? undefined;
  const toneNow = row.after === undefined ? row.tone : now >= 100 ? 'bad' : now >= LOAD_MARK * 100 ? 'warn' : 'good';
  return (
    <div className={cx(cs.bar, row.bottleneck && row.tone !== 'good' && cs.barTop)}>
      <span className={cs.barLabel}>{label}</span>
      <span className={cs.barMid}>
        <span
          className={cs.track}
          role="img"
          aria-label={`${label} ${now}%${shownAfter === undefined ? '' : ` now, ${shownAfter}% after`}${note ? `, ${note}` : ''}${flag}`}
        >
          <span className={cx(cs.fill, cs[toneNow])} style={{ width: `${pct(now)}%` }} />
          {shownAfter !== undefined && shownAfter > now ? <span className={cx(cs.extra, cs[row.tone])} style={{ left: `${pct(now)}%`, width: `${pct(shownAfter) - pct(now)}%` }} /> : null}
          <span className={cs.mark} style={{ left: `${LOAD_MARK * 100}%` }} />
        </span>
        {note || flag ? (
          <span className={cs.barNote}>
            {note}
            {flag ? <b className={cs[`text-${row.tone}`]}>{flag}</b> : null}
          </span>
        ) : null}
      </span>
      <span className={cs.barValue}>
        {shownAfter === undefined ? (
          `${now}%`
        ) : (
          <>
            {now}% → <b className={cs[`text-${row.tone}`]}>{shownAfter}%</b>
          </>
        )}
      </span>
    </div>
  );
}

/** An offer's rows: forklifts and doors, the bottleneck, and any other limit it takes past the mark. */
const offerRows = (v: CapacityView) => v.rows.filter((r) => r.pct !== null && (r.id === 'forklifts' || r.id === 'docks' || r.bottleneck || (r.after ?? 0) >= LOAD_MARK * 100));

function feedback(e: MouseEvent, r: { ok: boolean; message: string }): void {
  useUiStore.getState().showPing(e.clientX, e.clientY, r.message, r.ok);
  if (!r.ok) audio.play('warning');
}

function Offer({ o }: { o: OfferCard }) {
  const accept = (e: MouseEvent) => feedback(e, runCommand('acceptOffer', o.id));
  const decline = (e: MouseEvent) => {
    const r = runCommand('declineOffer', o.id);
    feedback(e, r);
    if (r.ok) audio.play('click');
  };
  return (
    <article className={cx(cs.card, o.renewal && cs.renewal)} aria-label={`${o.renewal ? 'Renewal offer' : 'Offer'} from ${o.client}`}>
      <div className={cs.cardTop}>
        <div className={cs.who}>
          <b>{o.client}</b>
          <span>
            {o.category} · {o.products.join(', ')}
          </span>
        </div>
        <Chip tone={o.renewal ? 'good' : 'info'} iconless>
          {o.badge}
        </Chip>
      </div>
      <div className={cs.flows}>
        <span>{o.flows}</span>
        <span className={cs.daily} title="Expected revenue on an average day">
          {o.daily}/day
        </span>
      </div>
      <dl className={cs.terms}>
        <dt>Loads</dt>
        <dd>
          {o.pallets} · {o.trucks}
        </dd>
        <dt>Windows</dt>
        <dd>{o.windows}</dd>
        <dt>Pay</dt>
        <dd>
          {o.pay} · {o.xp}
        </dd>
        <dt>Service</dt>
        <dd>
          {o.sla} · {o.term}
        </dd>
      </dl>
      <div className={cs.impact}>
        <span className={cs.impactHead}>{o.renewal ? 'Rush-hour capacity on the new terms' : 'Rush-hour capacity if you accept'}</span>
        {offerRows(o.capacity).map((r) => (
          <LoadBar key={r.id} row={r} />
        ))}
        {o.impact ? <p className={cx(cs.impactLine, cs[`text-${o.impactTone}`])}>{o.impact}</p> : null}
        {o.capacity.tone !== 'good' && o.capacity.why ? (
          <p className={cs.loadWhy}>
            {o.capacity.why} {o.capacity.advice}
          </p>
        ) : null}
      </div>
      {o.missing ? <Note tone="bad">{o.missing} (Upgrades tab).</Note> : null}
      <div className={cs.cardFoot}>
        <span className={cx(cs.when, o.expiring && cs.urgent)}>
          <IconClock size={13} /> {o.renewal ? `Term ends in ${o.expiresIn}` : `Expires in ${o.expiresIn}`}
        </span>
        <span className={cs.buttons}>
          <Button size="sm" variant="ghost" onClick={decline}>
            {o.renewal ? 'Let it end' : 'Decline'}
          </Button>
          <Button size="sm" variant="primary" disabled={!!o.missing} onClick={accept} title={o.missing || undefined}>
            {o.renewal ? 'Renew' : 'Accept'}
          </Button>
        </span>
      </div>
    </article>
  );
}

function Client({ c }: { c: ContractCard }) {
  const [confirming, setConfirming] = useState(false);
  const [askOff, setAskOff] = useState(false);
  const advice = useSim((st) => offPeakAdvice(st).cards.find((k) => k.contractId === c.id) ?? null, deepEqual);
  const cancel = (e: MouseEvent) => {
    const r = runCommand('cancelContract', c.id);
    feedback(e, r);
    setConfirming(false);
  };
  return (
    <article className={cx(cs.card, c.warned && cs.unhappy)} aria-label={`Contract with ${c.client}`}>
      <div className={cs.cardTop}>
        <div className={cs.who}>
          <b>{c.client}</b>
          <span>
            {c.category} · {c.products.join(', ')}
          </span>
        </div>
        <Chip tone={c.tone}>{c.status}</Chip>
      </div>
      <div className={cs.flows}>
        <span>{c.flows}</span>
        <span className={cs.daily} title="Expected revenue on an average day">
          {c.daily}/day
        </span>
      </div>
      <Service c={c} />
      {c.offPeak ? (
        <div className={cs.offPeak} title={c.offPeak.hint}>
          <span>
            {c.offPeak.text}
            {c.offPeak.change ? <em> · {c.offPeak.change}</em> : null}
          </span>
          {askOff ? (
            <span className={cs.buttons}>
              <Button size="sm" variant="ghost" onClick={() => setAskOff(false)}>
                Not now
              </Button>
              <Button
                size="sm"
                variant="primary"
                onClick={(e: MouseEvent<HTMLButtonElement>) => {
                  feedback(e, runCommand('setContractOffPeak', c.id, true));
                  setAskOff(false);
                }}
              >
                {`Ask · −$${Math.round(advice?.costPerDay ?? 0)} a day`}
              </Button>
            </span>
          ) : (
            <Button
              size="sm"
              variant="ghost"
              onClick={(e: MouseEvent<HTMLButtonElement>) => {
                // asking costs money every day from midnight: say what first; going back costs nothing
                if (!c.offPeak!.wants && advice && advice.costPerDay >= 1) setAskOff(true);
                else feedback(e, runCommand('setContractOffPeak', c.id, !c.offPeak!.wants));
              }}
            >
              {c.offPeak.wants ? 'Back to any time' : 'Ask for off-peak'}
            </Button>
          )}
        </div>
      ) : null}
      {c.offPeak && advice ? <OffPeakLine a={advice} asking={askOff} /> : null}
      {c.warned ? (
        <Note tone="bad">
          {c.staysTerm
            ? `Back to ${c.slaTarget}% on time, or they will not renew (they stay to the end of this term).`
            : `Back to ${c.slaTarget}% on time within ${c.graceLeft} more shipment${c.graceLeft === 1 ? '' : 's'}, or they leave (reputation ${SLA.terminatedRep}).`}{' '}
          The Performance tab shows what is making shipments late.
        </Note>
      ) : null}
      <div className={cs.stats}>
        <span>
          <b>{c.shipments}</b> {c.shipments === 1 ? 'shipment' : 'shipments'}
        </span>
        <span>
          <b>{c.revenue}</b> earned
        </span>
        {c.penalties !== '$0' ? (
          <span className={cs.penalty}>
            <b>{c.penalties}</b> penalties
          </span>
        ) : null}
      </div>
      <div className={cs.cardFoot}>
        <span className={cs.when}>
          <IconCalendarClock size={13} /> {c.renewalOffered ? 'Renewal offered above' : `Ends in ${c.endsIn}`}
        </span>
        {confirming ? (
          <span className={cs.buttons}>
            <Button size="sm" variant="ghost" onClick={() => setConfirming(false)}>
              Keep
            </Button>
            <Button size="sm" variant="danger" onClick={cancel} title={`Cancel for ${c.cancelFee} and ${-SLA.cancelledRep} reputation`}>
              Cancel · {c.cancelFee}
            </Button>
          </span>
        ) : (
          <Button size="sm" variant="ghost" onClick={() => setConfirming(true)} title={`Ending it early costs ${c.cancelFee} and some reputation`}>
            Cancel…
          </Button>
        )}
      </div>
    </article>
  );
}

/** Recent shipments on time, against the agreed share. */
function Service({ c }: { c: ContractCard }) {
  if (!c.recentTotal) {
    return (
      <p className={cs.serviceNone}>
        {c.judgedFrom ? `Settling in: service judged from ${c.judgedFrom}` : 'No shipments judged yet'} · {c.slaTarget}% on time agreed
      </p>
    );
  }
  return (
    <div className={cs.service}>
      <div className={cs.serviceHead}>
        <span>
          On time, last {c.recentTotal}: <b>{c.recentOnTime}</b>
        </span>
        <span>
          <b className={cs[`text-${c.tone}`]}>{c.recentShare}%</b> / {c.slaTarget}% agreed
        </span>
      </div>
      <span className={cs.track} role="img" aria-label={`${c.recentShare}% on time, ${c.slaTarget}% agreed`}>
        <span className={cx(cs.fill, cs[c.tone])} style={{ width: `${pct(c.recentShare)}%` }} />
        <span className={cs.target} style={{ left: `${c.slaTarget}%` }} />
      </span>
    </div>
  );
}

/** What off-peak deliveries would do for this client (ui-model/offPeakAdvice): the cost a day, exact; the waits, estimated. */
function OffPeakLine({ a, asking }: { a: OffPeakCard; asking: boolean }) {
  const tone = a.verdict === 'helps' ? cs['text-good'] : a.verdict === 'moves' ? cs['text-warn'] : undefined;
  const rows =
    a.verdict === 'already'
      ? null
      : `Estimate if asked: deliveries at the rush ${a.rushTrucks[0].toFixed(1)} → ${a.rushTrucks[1].toFixed(1)} an hour · door wait at the rush ${Math.round(a.rushWait[0])} → ${Math.round(a.rushWait[1])} min, after it ${Math.round(a.afterWait[0])} → ${Math.round(a.afterWait[1])} min${a.forklifts ? ` · forklifts at the rush ${Math.round(a.forklifts[0] * 100)}% → ${Math.round(a.forklifts[1] * 100)}% busy` : ''}${a.forkliftsAfter ? `, after it ${Math.round(a.forkliftsAfter[0] * 100)}% → ${Math.round(a.forkliftsAfter[1] * 100)}%` : ''}.`;
  return (
    <div className={cs.offPeakAdvice} aria-live={asking ? 'polite' : undefined}>
      <p className={cx(cs.offPeakWhy, tone)}>{a.why}</p>
      {rows ? <p className={cs.offPeakFig}>{rows}</p> : null}
      {asking ? (
        <p className={cs.offPeakFig}>
          From midnight its deliveries avoid the rush for the day, and every pallet it delivers pays 5% less (about ${Math.round(a.costPerDay)} a day); the waits are estimates, the cost is not.
        </p>
      ) : null}
    </div>
  );
}
