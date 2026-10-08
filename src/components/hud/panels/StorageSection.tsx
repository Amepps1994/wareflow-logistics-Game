import { useSim, deepEqual } from '../../../hooks/useSim';
import { runCommand } from '../../../stores/gameStore';
import { storageView, type StorageCell } from '../../../game/ui-model/storage';
import type { DemandClass, SlottingStrategy } from '../../../types/game';
import { Section, Segmented, cx } from '../../ui/primitives';
import { selectAndFocus } from '../actions';
import st from './StorageSection.module.css';

const EXPLAIN: Record<SlottingStrategy, string> = {
  nearest: 'Each pallet goes to the nearest free rack slot. Shortest put-away trips.',
  demand: 'Fast movers are kept near the docks and low in the racks, slow movers further in. Idle forklifts tidy up one pallet at a time.',
  grouped: 'Pallets go next to others of the same product, so stock is easy to find and count (fewer stock discrepancies).',
};

const CLASS_TEXT: Record<DemandClass, string> = {
  A: 'A · fast movers (half of all picks)',
  B: 'B · steady (the next 30%)',
  C: 'C · slow movers',
};

/** Storage strategy, demand classes and a map of the racks (Overview tab). */
export function StorageSection() {
  const v = useSim(storageView, deepEqual);
  const fmtM = (m: number | null) => (m === null ? '—' : `${Math.round(m)} m`);
  return (
    <Section title="Storage" aside={v.strategy === 'nearest' ? 'nearest slot' : v.strategy === 'demand' ? 'by demand' : 'grouped'}>
      <Segmented<SlottingStrategy>
        label="Where put-aways go"
        size="sm"
        value={v.strategy}
        onChange={(m) => runCommand('setSlotting', m)}
        options={[
          { value: 'nearest', label: 'Nearest', title: 'The nearest free rack slot' },
          { value: 'demand', label: 'By demand', title: 'Fast movers near the docks, slow movers further in' },
          { value: 'grouped', label: 'Grouped', title: 'Next to pallets of the same product' },
        ]}
      />
      <p className={st.explain}>{EXPLAIN[v.strategy]}</p>

      <div className={st.products} aria-label="Products by demand">
        {v.products.map((p) => (
          <span key={p.sku} className={st.product} title={`${p.name}: about ${p.perHour.toFixed(1)} pallet picks per hour, class ${p.cls}`}>
            <span className={cx(st.badge, st[`cls${p.cls}`])}>{p.cls}</span>
            <span className={st.productName}>{p.name}</span>
            <span className={st.rate}>{p.perHour >= 0.05 ? `${p.perHour.toFixed(1)}/h` : '—'}</span>
          </span>
        ))}
      </div>

      <div className={st.map} role="group" aria-label="Rack map: every storage slot coloured by the demand class of the pallet in it">
        {v.rows.map((r) => (
          <div key={r.key} className={st.row}>
            <span className={st.rowLabel} title={r.title}>
              {r.label}
            </span>
            <div className={st.cols} style={{ gridTemplateColumns: `repeat(${r.cols.length}, minmax(0, 1fr))` }}>
              {r.cols.map((col, i) => (
                <div key={i} className={st.col}>
                  {[...col].reverse().map((c) => (
                    <Cell key={c.id} c={c} showZone={v.strategy === 'demand'} />
                  ))}
                </div>
              ))}
            </div>
          </div>
        ))}
        <div className={st.axis} aria-hidden>
          <span>front (near the docks)</span>
          <span>back</span>
        </div>
      </div>

      <div className={st.legend}>
        {(['A', 'B', 'C'] as DemandClass[]).map((c) => (
          <span key={c} title={CLASS_TEXT[c]}>
            <i className={cx(st.swatch, st[`cls${c}`])} />
            {c} <small>{v.counts[c]}</small>
          </span>
        ))}
        <span title="Empty slot">
          <i className={cx(st.swatch, st.empty)} />
          Empty <small>{v.counts.empty}</small>
        </span>
      </div>

      <div className={st.travel}>
        <div>
          <span className={st.travelLabel}>Travel per pallet move today</span>
          <b className={st.travelValue}>{fmtM(v.travelToday)}</b>
          <span className={st.travelSub}>
            {v.movesToday} moves{v.travelYesterday !== null ? ` · yesterday ${fmtM(v.travelYesterday)}` : ''}
          </span>
        </div>
        {v.strategy === 'demand' || v.reslotsToday ? (
          <div>
            <span className={st.travelLabel}>Re-slotted today</span>
            <b className={st.travelValue}>{v.reslotsToday}</b>
            <span className={st.travelSub}>{v.reslotMetres} m in idle time</span>
          </div>
        ) : null}
      </div>
      {v.move ? (
        <p className={st.moving}>
          {v.move.kind === 'forward' ? 'Bringing a fast mover forward' : 'Moving a slow mover back'}:{' '}
          <button type="button" className={st.link} onClick={() => selectAndFocus({ kind: 'pallet', id: v.move!.palletId })}>
            {v.move.palletId}
          </button>{' '}
          {v.move.from.replace(' · level', ' L').replace('Rack ', 'R')} → {v.move.to.replace(' · level', ' L').replace('Rack ', 'R')}
        </p>
      ) : null}
    </Section>
  );
}

function Cell({ c, showZone }: { c: StorageCell; showZone: boolean }) {
  return (
    <button
      type="button"
      tabIndex={-1}
      className={cx(
        st.cell,
        c.cls ? st[`cls${c.cls}`] : st.empty,
        c.incoming && st.incoming,
        c.reslot && st.reslot,
        showZone && !c.cls && st[`zone${c.zone}`],
      )}
      title={c.label}
      aria-label={c.label}
      onClick={() => selectAndFocus(c.palletId ? { kind: 'pallet', id: c.palletId } : { kind: 'slot', id: c.id })}
    />
  );
}
