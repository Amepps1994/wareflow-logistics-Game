import { RightPanel } from './RightPanel';
import { FleetTable } from './FleetTable';
import s from './RightColumn.module.css';

/**
 * Right-hand column: the operations panel above the fleet table. The column is
 * the positioned element; the two panels are its flex children, so the panel
 * shrinks (and its body scrolls) instead of running into the table, and the
 * table stays on the bottom edge however short the panel is.
 */
export function RightColumn() {
  return (
    <div className={s.column}>
      <RightPanel />
      <FleetTable />
    </div>
  );
}
