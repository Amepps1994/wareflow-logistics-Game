import { useSim, rowsEqual } from '../../../hooks/useSim';
import { useUiStore } from '../../../stores/uiStore';
import { dockRows, forkliftRows, truckRows } from '../../../game/ui-model/views';
import { Chip, Progress, Segmented, cx } from '../../ui/primitives';
import { IconArrowDownToLine, IconArrowUpFromLine, IconTractor } from '../../ui/icons';
import { TRACTOR_STATUS_SHORT, TRACTOR_STATUS_TONE, tractorSpotShort } from '../../../game/ui-model/describe';
import { selectAndFocus } from '../actions';
import { panelStyles as p } from './common';
import s from './FleetSection.module.css';

/** The Overview page's docks, forklifts and trucks, one list at a time. Rows select and focus the object. */
export function FleetSection() {
  const tab = useUiStore((u) => u.fleetTab);
  const setTab = useUiStore((u) => u.setFleetTab);
  const counts = useSim((st) => {
    const docks = Object.values(st.docks);
    const fl = Object.values(st.forklifts);
    return {
      docksBusy: docks.filter((d) => d.truckId).length,
      docks: docks.length,
      flWorking: fl.filter((f) => f.taskId).length,
      fl: fl.length,
      trucks: Object.values(st.trucks).filter((t) => !(t.status === 'inTransit' && !t.spawned)).length,
    };
  });
  const count = (n: string) => <span className={s.count}>{n}</span>;
  return (
    <section className={cx(p.section, s.section)} aria-label="Docks, forklifts and trucks">
      <Segmented
        value={tab}
        onChange={setTab}
        label="Fleet list"
        size="sm"
        options={[
          { value: 'docks', label: <>Docks {count(`${counts.docksBusy}/${counts.docks}`)}</>, title: 'Each dock door and the truck at it' },
          { value: 'forklifts', label: <>Forklifts {count(`${counts.flWorking}/${counts.fl}`)}</>, title: 'Each forklift, its operator, work and battery' },
          { value: 'trucks', label: <>Trucks {count(String(counts.trucks))}</>, title: 'Every truck on site or on its way' },
        ]}
      />
      <div className={s.rows} role="list">
        {tab === 'docks' ? <DockRows /> : tab === 'forklifts' ? <ForkliftRows /> : <TruckRows />}
      </div>
      {tab === 'trucks' ? (
        <button type="button" className={p.link} title="Booked arrivals you can move to quieter quarter-hours (B)" onClick={() => useUiStore.getState().openTab('schedule')}>
          Dock schedule: move booked arrivals
        </button>
      ) : null}
    </section>
  );
}

function useSelected() {
  return useUiStore((u) => u.selection);
}

function DockRows() {
  const rows = useSim(dockRows, rowsEqual);
  const sel = useSelected();
  return (
    <>
      {rows.map((r) => (
        <button
          key={r.id}
          type="button"
          role="listitem"
          className={cx(s.row, sel?.kind === 'dock' && sel.id === r.id && s.rowOn)}
          onClick={() => selectAndFocus({ kind: 'dock', id: r.id })}
          aria-label={`Dock ${r.number}: ${r.label}`}
        >
          <span className={s.cellId}>
            <b>Dock {r.number}</b>
            {r.mode !== 'any' ? <small>{r.mode}</small> : null}
          </span>
          <span className={s.cellMain}>
            {r.truckId ? (
              <>
                <span className={cx(s.dirDot, s[`dot-${r.tone}`])} />
                {r.truckId} <span className={s.dim}>· {r.carrier}</span>
              </>
            ) : (
              <span className={s.dim}>{r.queue ? `${r.queue} truck${r.queue === 1 ? '' : 's'} queued` : 'No truck assigned'}</span>
            )}
          </span>
          <Chip tone={r.tone} className={s.chip}>
            {r.label.replace(/ · .*/, '')}
          </Chip>
          <span className={s.cellEnd}>
            {r.progress !== null ? (
              <>
                <Progress value={r.progress} tone="good" size="sm" label={`Dock ${r.number} progress`} />
                <small>{r.cargo}</small>
              </>
            ) : (
              <small className={s.dim}>—</small>
            )}
          </span>
        </button>
      ))}
    </>
  );
}

function ForkliftRows() {
  const rows = useSim(forkliftRows, rowsEqual);
  const sel = useSelected();
  return (
    <>
      {rows.map((r) => (
        <button
          key={r.id}
          type="button"
          role="listitem"
          className={cx(s.row, sel?.kind === 'forklift' && sel.id === r.id && s.rowOn)}
          onClick={() => selectAndFocus({ kind: 'forklift', id: r.id })}
          aria-label={`${r.id}: ${r.status}, battery ${r.battery}%`}
        >
          <span className={s.cellId}>
            <b>{r.id}</b>
            <small className={r.operator === 'No operator' ? s.noCrew : undefined}>{r.operator === 'No operator' ? 'No operator' : r.operator.split(' ')[0]}</small>
          </span>
          <span className={cx(s.cellMain, s.dim)} title={r.activity}>
            {r.activity}
          </span>
          <Chip tone={r.tone} className={s.chip}>
            {r.status}
          </Chip>
          <span className={s.cellEnd} title={`Battery ${r.battery}%`}>
            <Progress value={r.battery / 100} tone={r.battery < 20 ? 'bad' : r.battery < 40 ? 'warn' : 'good'} size="sm" label={`${r.id} battery`} />
            <small>
              {r.status === 'Charging' ? '⚡ ' : ''}
              {r.battery}%
            </small>
          </span>
        </button>
      ))}
    </>
  );
}

/** YT-1 heads the trucks list when the site has a yard tractor. */
function TractorRow() {
  const r = useSim(
    (st) => {
      const y = st.yard?.tractor;
      if (!y) return null;
      const where = y.at ? tractorSpotShort(st, y.at) : y.dest ? `To ${tractorSpotShort(st, y.dest).replace('Bay', 'bay')}` : 'Yard';
      return { id: y.id, status: TRACTOR_STATUS_SHORT[y.status], tone: TRACTOR_STATUS_TONE[y.status], where, helped: y.helpedToday };
    },
    (a, b) => JSON.stringify(a) === JSON.stringify(b),
  );
  const sel = useSelected();
  if (!r) return null;
  return (
    <button
      type="button"
      role="listitem"
      className={cx(s.row, sel?.kind === 'tractor' && s.rowOn)}
      onClick={() => selectAndFocus({ kind: 'tractor', id: r.id })}
      aria-label={`Yard tractor ${r.id}: ${r.status}, ${r.where}`}
    >
      <span className={s.cellId}>
        <b>{r.id}</b>
        <small>Yard tractor</small>
      </span>
      <span className={s.cellMain}>
        <IconTractor size={13} className={s.dirIn} aria-hidden />
        {r.where}
      </span>
      <Chip tone={r.tone} className={s.chip}>
        {r.status}
      </Chip>
      <span className={s.cellEnd}>
        <small className={s.dim}>{r.helped} guided</small>
      </span>
    </button>
  );
}

function TruckRows() {
  const rows = useSim(truckRows, rowsEqual);
  const sel = useSelected();
  const hasTractor = useSim((st) => !!st.yard?.tractor);
  if (!rows.length && !hasTractor) return <div className={s.empty}>No trucks on the books right now.</div>;
  return (
    <>
      <TractorRow />
      {rows.map((r) => (
        <button
          key={r.id}
          type="button"
          role="listitem"
          className={cx(s.row, sel?.kind === 'truck' && sel.id === r.id && s.rowOn)}
          onClick={() => selectAndFocus({ kind: 'truck', id: r.id })}
          aria-label={`${r.id}: ${r.status}, ${r.where}`}
        >
          <span className={s.cellId}>
            <b>{r.id}</b>
            <small title={r.carrier}>{r.carrier}</small>
          </span>
          <span className={s.cellMain}>
            {r.direction === 'inbound' ? <IconArrowDownToLine size={13} className={s.dirIn} aria-label="Inbound" /> : <IconArrowUpFromLine size={13} className={s.dirOut} aria-label="Outbound" />}
            {r.where}
          </span>
          <Chip tone={r.tone} className={s.chip}>
            {r.status}
          </Chip>
          <span className={s.cellEnd}>
            {r.progress !== null ? <Progress value={r.progress} tone="good" size="sm" label={`${r.id} progress`} /> : <small className={s.dim}>{r.eta || '—'}</small>}
          </span>
        </button>
      ))}
    </>
  );
}
