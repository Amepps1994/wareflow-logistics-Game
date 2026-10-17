import { RightPanel } from './RightPanel';
import s from './RightColumn.module.css';

/**
 * Right-hand column: the positioned element the operations panel sits in as a
 * flex child, so the panel shrinks to the window (and its body scrolls)
 * however tall its page is.
 */
export function RightColumn() {
  return (
    <div className={s.column}>
      <RightPanel />
    </div>
  );
}
