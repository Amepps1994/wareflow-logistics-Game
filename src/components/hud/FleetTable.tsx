import { useSim, rowsEqual } from '../../hooks/useSim';
import { useUiStore, type FleetTab } from '../../stores/uiStore';
import { dockRows, forkliftRows, truckRows } from '../../game/ui-model/views';
import { Chip, IconButton, Progress, cx } from '../ui/primitives';
import { IconChevronDown, IconChevronRight, IconLayoutList, IconArrowDownToLine, IconArrowUpFromLine, IconTractor } from '../ui/icons';
import { TRACTOR_STATUS_SHORT, TRACTOR_STATUS_TONE, tractorSpotShort } from '../../game/ui-model/describe';
import { selectAndFocus } from './actions';
import { siteDef } from '../../game/config/sites';
import s from './FleetTable.module.css';

/** Bottom-right operations table: docks, forklifts and trucks. Rows select and focus the object. */
export function FleetTable() {
  const tab = useUiStore((u) => u.fleetTab);
  const site = siteDef(useSim((st) => st.siteId));
  const setTab = useUiStore((u) => u.setFleetTab);
  const collapsed = useUiStore((u) => u.bottomCollapsed);
  const setCollapsed = useUiStore((u) => u.setBottomCollapsed);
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
  const tabs: { id: FleetTab; label: string; count: string }[] = [
    { id: 'docks', label: 'Docks', count: `${counts.docksBusy}/${counts.docks}` },
    { id: 'forklifts', label: 'Forklifts', count: `${counts.flWorking}/${counts.fl}` },
    { id: 'trucks', label: 'Trucks', count: String(counts.trucks) },
  ];
  return (
    <section className={cx(s.panel, collapsed && s.collapsed)} aria-label="Docks, forklifts and trucks" data-hud="fleet">
      <header className={s.head}>
        <span className={s.headIcon} aria-hidden>
          <IconLayoutList size={15} />
        </span>
        <div className={s.tabs} role="tablist" aria-label="Fleet table">
          {tabs.map((t) => (
            <button
              key={t.id}
              type="button"
              role="tab"
              aria-selected={tab === t.id}
              className={cx(s.tab, tab === t.id && s.tabOn)}
              onClick={() => {
                setTab(t.id);
                if (collapsed) setCollapsed(false);
              }}
            >
              {t.label} <span className={s.count}>{t.count}</span>
            </button>
          ))}
        </div>
        <span className={s.headEnd}>
          <span className={s.site}>{site.short}</span>
          <IconButton
            icon={IconChevronDown}
            label={collapsed ? 'Expand fleet table' : 'Collapse fleet table'}
            size="sm"
            aria-expanded={!collapsed}
            className={s.collapseBtn}
            onClick={() => setCollapsed(!collapsed)}
          />
        </span>
      </header>
      {collapsed ? null : (
        <div className={s.rows} role="tabpanel">
          {tab === 'docks' ? <DockRows /> : tab === 'forklifts' ? <ForkliftRows /> : <TruckRows />}
        </div>
      )}
    </section>
  );
}

function useSelected() {
  return useUiStore((u) => u.selection);
}

function DockRows() {
  const rows = useSim(dockRows, rowsEqual);
  const code = siteDef(useSim((st) => st.siteId)).code;
  const sel = useSelected();
  return (
    <>
      {rows.map((r) => (
        <button
          key={r.id}
          type="button"
          className={cx(s.row, sel?.kind === 'dock' && sel.id === r.id && s.rowOn)}
          onClick={() => selectAndFocus({ kind: 'dock', id: r.id })}
          aria-label={`Dock ${r.number}: ${r.label}`}
        >
          <span className={s.cellId}>
            <b>Dock {r.number}</b>
            <small>
              {code}
              {r.mode !== 'any' ? ` · ${r.mode}` : ''}
            </small>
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
          <IconChevronRight size={15} className={s.chev} />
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
          <IconChevronRight size={15} className={s.chev} />
        </button>
      ))}
    </>
  );
}

/** YT-1 heads the trucks tab when the site has a yard tractor. */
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
      <IconChevronRight size={15} className={s.chev} />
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
          className={cx(s.row, sel?.kind === 'truck' && sel.id === r.id && s.rowOn)}
          onClick={() => selectAndFocus({ kind: 'truck', id: r.id })}
          aria-label={`${r.id}: ${r.status}, ${r.where}`}
        >
          <span className={s.cellId}>
            <b>{r.id}</b>
            <small>{r.carrier}</small>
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
          <IconChevronRight size={15} className={s.chev} />
        </button>
      ))}
    </>
  );
}
