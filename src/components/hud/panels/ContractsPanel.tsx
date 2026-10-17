import { useState, type MouseEvent } from 'react';
import { useSim, deepEqual } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { LOAD_MARK, contractsView, loadTone, type ContractCard, type LoadView, type OfferCard } from '../../../game/ui-model/contracts';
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

function Workload({ load }: { load: LoadView }) {
  return (
    <div className={cs.load}>
      <div className={cs.loadHead}>
        <span>Rush-hour workload</span>
        <Chip tone={load.tone}>{load.label}</Chip>
      </div>
      <LoadBar label="Forklifts" now={load.forklifts} />
      <LoadBar label="Docks" now={load.docks} />
      <p className={cs.loadHint}>
        Share of the site’s capacity your clients need at the busiest hours (9–11:30, 14–16:30). Past the mark ({Math.round(LOAD_MARK * 100)}%) trucks start to queue and
        shipments run late.
      </p>
    </div>
  );
}

const pct = (n: number) => Math.min(100, Math.max(0, n));

/** A capacity bar: the load now, and (for an offer) what it would become. */
function LoadBar({ label, now, after }: { label: string; now: number; after?: number }) {
  const toneNow = loadTone(now / 100);
  const toneAfter = after === undefined ? toneNow : loadTone(after / 100);
  return (
    <div className={cs.bar}>
      <span className={cs.barLabel}>{label}</span>
      <span className={cs.track} role="img" aria-label={after === undefined ? `${label} ${now}%` : `${label} ${now}% now, ${after}% if accepted`}>
        <span className={cx(cs.fill, cs[toneNow])} style={{ width: `${pct(now)}%` }} />
        {after !== undefined && after > now ? <span className={cx(cs.extra, cs[toneAfter])} style={{ left: `${pct(now)}%`, width: `${pct(after) - pct(now)}%` }} /> : null}
        <span className={cs.mark} style={{ left: `${LOAD_MARK * 100}%` }} />
      </span>
      <span className={cs.barValue}>
        {after === undefined ? (
          `${now}%`
        ) : (
          <>
            {now}% → <b className={cs[`text-${toneAfter}`]}>{after}%</b>
          </>
        )}
      </span>
    </div>
  );
}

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
        <span className={cs.impactHead}>{o.renewal ? 'Workload on the new terms' : 'Workload if you accept'}</span>
        <LoadBar label="Forklifts" now={o.before.forklifts} after={o.after.forklifts} />
        <LoadBar label="Docks" now={o.before.docks} after={o.after.docks} />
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
