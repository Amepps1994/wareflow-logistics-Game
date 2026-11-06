import { useSim, rowsEqual } from '../../../hooks/useSim';
import { useUiStore } from '../../../stores/uiStore';
import { runCommand } from '../../../stores/gameStore';
import { warehouseSummary, inventoryRows } from '../../../game/ui-model/views';
import { ECONOMY } from '../../../game/config/balance';
import { fmtInt, plural } from '../../../utils/format';
import { AnimatedNumber, Chip, Progress, Section } from '../../ui/primitives';
import { ProductSwatch, panelStyles as s } from './common';
import { StorageSection } from './StorageSection';

/**
 * Stock tab: how full the racks are, every product's units on hand against its
 * reorder point (with an expedited reorder when it runs low), and the storage
 * strategy that decides where put-aways go.
 */
export function StockPanel() {
  const w = useSim(warehouseSummary);
  const rows = useSim(inventoryRows, rowsEqual);
  const low = rows.filter((r) => r.active && (r.tone === 'bad' || r.tone === 'warn')).length;
  return (
    <div className={s.view}>
      <div className={s.tiles}>
        <div className={s.tile} title="Units in rack storage, and how full the racks are.">
          <span className={s.tileLabel}>Stock on hand</span>
          <span className={s.tileValue}>
            <AnimatedNumber value={w.stockUnits} format={fmtInt} />
            <small>units</small>
          </span>
          <Progress value={w.utilization} tone={w.utilization > 0.9 ? 'warn' : 'info'} size="sm" label="Rack utilization" />
          <span className={s.tileSub}>
            {w.used}/{w.capacity} positions · {Math.round(w.utilization * 100)}%
            {w.coldCapacity ? ` · cold ${w.coldUsed}/${w.coldCapacity}` : ''}
            {w.hazardUsed ? ` · hazard ${w.hazardUsed}/${w.hazardCapacity}` : ''}
          </span>
        </div>
        <div className={s.tile} title="Products below their reorder point: orders for them may leave short.">
          <span className={s.tileLabel}>Running low</span>
          <span className={s.tileValue}>
            {low}
            <small>{low === 1 ? 'product' : 'products'}</small>
          </span>
          <span className={s.tileSub}>{low ? 'Reorder, or wait for the client’s next delivery' : 'Everything is above its reorder point'}</span>
        </div>
      </div>
      <p className={s.explainLine}>
        Stock rises when a delivery’s pallets land in the racks and falls as orders are picked. Each client keeps about eight hours of its orders here, so its deliveries follow what it sells.
      </p>
      <Section title="Products" aside="units">
        <div className={s.list}>
          {rows.map((r) => (
            <div
              key={r.sku}
              className={s.row}
              title={`${r.sku} · ${plural(r.pallets, 'pallet')} in racks${r.incoming ? ` · ${r.incoming} incoming` : ''}${r.reserved ? ` · ${plural(r.reserved, 'pallet')} reserved for orders` : ''}${
                r.note ? ' · no client here orders it any more, so the client who left it takes it away' : ''
              }`}
            >
              <ProductSwatch sku={r.sku} />
              <span className={s.rowName}>
                {r.name}
                {r.incoming ? <span className={s.rowSub}>+{fmtInt(r.incoming)} arriving</span> : null}
                {r.reserved ? <span className={s.rowSub}>{r.reserved} pallets reserved for orders</span> : null}
                {r.note ? <span className={s.rowSub}>{r.note}</span> : null}
              </span>
              <span className={s.rowQty}>
                <AnimatedNumber value={r.qty} format={fmtInt} />
              </span>
              {!r.active || (r.tone !== 'bad' && r.tone !== 'warn') ? (
                // in stock, already on its way, or nobody's product any more: nothing to book
                <Chip tone={r.tone}>{r.status}</Chip>
              ) : (
                <button
                  type="button"
                  className={s.link}
                  title={`Book an expedited delivery ($${ECONOMY.reorderFee} fee)`}
                  onClick={() => {
                    const res = runCommand('reorderSku', r.sku);
                    useUiStore.getState().pushToast({ severity: res.ok ? 'info' : 'warning', title: res.message });
                  }}
                >
                  <Chip tone={r.tone}>{r.status} · reorder</Chip>
                </button>
              )}
            </div>
          ))}
        </div>
      </Section>
      <StorageSection />
    </div>
  );
}
