import { useState } from 'react';
import { useSim, deepEqual } from '../../../hooks/useSim';
import { useUiStore } from '../../../stores/uiStore';
import { trafficView, HEAT_COLOR, HEAT_LABEL, type ZoneHeat } from '../../../game/ui-model/traffic';
import { zoneCause } from '../../../game/ui-model/trafficCause';
import { Button, Chip, Section } from '../../ui/primitives';
import { IconFlame } from '../../ui/icons';
import { panelStyles as s } from './common';
import ts from './TrafficSection.module.css';

/** Zones listed: the busiest, at most this many. */
const SHOWN = 6;

const minutes = (m: number) => (m < 1 ? 'under a minute' : `${Math.round(m)} min`);

/**
 * Forklift traffic on the Performance page: the lanes and cross-aisle stretches where forklifts and jobs waited most in
 * the last two game hours, from the lanes' own record (systems/trafficMeter), against the two hours before; a button
 * puts the heat map on the floor, and a zone's row frames it and opens why it is hot and what can be done about it with
 * the game's own controls (ui-model/trafficCause; the heat map changes no rule).
 */
export function TrafficSection() {
  const v = useSim((st) => {
    const t = trafficView(st);
    return {
      minutes: Math.round(t.minutes),
      zones: t.zones.filter((z) => z.band >= 1).slice(0, SHOWN),
      hottest: t.hottest?.id ?? null,
    };
  }, deepEqual);
  const on = useUiStore((u) => u.heatmap);
  const [open, setOpen] = useState<string | null>(null);
  const show = (next: boolean) => {
    const ui = useUiStore.getState();
    ui.setHeatmap(next);
    // the map is on the warehouse floor: open the roof with the Operations view unless it is already open
    if (next && !ui.operations && ui.settings.cutaway !== 'on') ui.requestCamera({ kind: 'operations' });
  };
  const frame = (z: ZoneHeat) => {
    const ui = useUiStore.getState();
    if (!ui.heatmap) ui.setHeatmap(true);
    ui.requestCamera({ kind: 'point', x: (z.x0 + z.x1) / 2, z: (z.z0 + z.z1) / 2, zoom: 2.2 });
    setOpen((cur) => (cur === z.id ? null : z.id));
  };
  return (
    <Section title="Forklift traffic" aside={v.minutes ? `last ${v.minutes >= 115 ? '2 h' : `${v.minutes} min`}` : 'measuring'} className={s.block}>
      <div className={ts.head}>
        <Button size="sm" variant={on ? 'primary' : 'secondary'} icon={IconFlame} aria-pressed={on} onClick={() => show(!on)}>
          {on ? 'Hide heat map' : 'Show heat map'}
        </Button>
        <span className={ts.legend} aria-hidden>
          {([1, 2, 3, 4] as const).map((b) => (
            <span key={b} className={ts.key}>
              <i className={b >= 3 ? ts.striped : undefined} style={{ background: HEAT_COLOR[b] }} />
              {HEAT_LABEL[b]}
            </span>
          ))}
        </span>
      </div>
      {v.zones.length ? (
        <div className={ts.zones}>
          {v.zones.map((z) => (
            <div key={z.id}>
              <button type="button" className={ts.zone} onClick={() => frame(z)} aria-expanded={open === z.id} title={`${z.why} Click to see it on the floor and why.`}>
                <span className={ts.swatch} style={{ background: HEAT_COLOR[z.band] }} aria-hidden />
                <span className={ts.name}>{z.label}</span>
                <Chip tone={z.tone} iconless>
                  {HEAT_LABEL[z.band]}
                </Chip>
                <span className={ts.figures}>
                  held up {minutes(z.queuedMin + z.jobsMin)} · in use {Math.round(z.heldPct * 100)}%{z.kind === 'cross' ? '' : ` · ${z.went} in`}
                  {z.before ? ` · before: ${HEAT_LABEL[z.before.band].toLowerCase()}, ${minutes(z.before.queuedMin + z.before.jobsMin)}` : ''}
                </span>
              </button>
              {open === z.id ? <Cause id={z.id} /> : null}
            </div>
          ))}
        </div>
      ) : (
        <p className={s.hint}>
          {v.minutes >= 20
            ? 'No lane held a forklift or a job up in this time.'
            : v.minutes
              ? `Collecting: ${v.minutes} min measured so far, too soon to call the lanes clear.`
              : 'The lanes are measured from now: the first figures come in ten game minutes.'}
        </p>
      )}
      <p className={s.hint}>
        Held up: forklifts queueing for a lane (or at a junction on the cross aisle) and jobs waiting for room in it. A lane takes one forklift at a time, so when the waiting is in the lanes another forklift
        adds to the queue rather than clearing it; spreading stock over more aisles, another dock or one forklift per door (Settings) can.
      </p>
    </Section>
  );
}

/** Why a zone is hot, and the game's own controls that act on that kind of lane (ui-model/trafficCause). */
function Cause({ id }: { id: string }) {
  const c = useSim((st) => zoneCause(st, id), deepEqual);
  if (!c) return null;
  return (
    <div className={ts.cause} role="region" aria-label={`${c.label}: why`}>
      <p className={ts.causeHead}>{c.headline}</p>
      <p className={ts.causeLine}>{c.figures}</p>
      <p className={ts.causeLine}>{c.trend}</p>
      {c.now ? <p className={ts.causeLine}>{c.now}</p> : null}
      {c.state === 'blocked' || c.state === 'flowing' ? (
        <ul className={ts.causeActions} aria-label="What you can do">
          {c.actions.map((a) => (
            <li key={a.text}>
              {a.text}
              {a.tab ? (
                <>
                  {' '}
                  <button type="button" className={s.link} onClick={() => useUiStore.getState().openTab(a.tab!)}>
                    Open
                  </button>
                </>
              ) : null}
            </li>
          ))}
        </ul>
      ) : null}
      {c.caution ? <p className={ts.causeCaution}>{c.caution}</p> : null}
      <p className={ts.causeLine}>An observation of the last hours, not a promise: the heat map shows where forklifts waited; it changes no rule.</p>
    </div>
  );
}
