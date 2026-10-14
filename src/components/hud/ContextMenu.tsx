import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { useUiStore } from '../../stores/uiStore';
import { cx } from '../ui/primitives';
import { ACTION_ICONS } from './panels/common';
import type { ActionIcon } from './actions';
import s from './ContextMenu.module.css';

/** Right-click command menu. Keyboard: arrows to move, Enter to run, Esc to close. */
export function ContextMenu() {
  const menu = useUiStore((u) => u.contextMenu);
  const ref = useRef<HTMLDivElement>(null);
  const [pos, setPos] = useState<{ x: number; y: number } | null>(null);
  const [active, setActive] = useState(0);

  useLayoutEffect(() => {
    if (!menu || !ref.current) {
      setPos(null);
      return;
    }
    // layout size, not the bounding box: the open animation still has the menu scaled down at this point
    const w = ref.current.offsetWidth;
    const h = ref.current.offsetHeight;
    const x = Math.min(menu.x, window.innerWidth - w - 8);
    const y = Math.min(menu.y, window.innerHeight - h - 8);
    setPos({ x: Math.max(8, x), y: Math.max(8, y) });
    const first = menu.items.findIndex((i) => !i.disabled && i.id !== 'sep');
    setActive(Math.max(0, first));
    ref.current.focus({ preventScroll: true });
  }, [menu]);

  // a menu taller than the window scrolls: keep the row the arrow keys land on in view
  useEffect(() => {
    ref.current?.querySelector('[role="menuitem"][data-active]')?.scrollIntoView({ block: 'nearest' });
  }, [active]);

  useEffect(() => {
    if (!menu) return;
    const close = (e: PointerEvent) => {
      if (ref.current && e.target instanceof Node && ref.current.contains(e.target)) return;
      useUiStore.getState().openContextMenu(null);
    };
    window.addEventListener('pointerdown', close, true);
    return () => window.removeEventListener('pointerdown', close, true);
  }, [menu]);

  if (!menu) return null;
  const items = menu.items;
  const runAt = (i: number) => {
    const it = items[i];
    if (!it || it.disabled || it.id === 'sep') return;
    useUiStore.getState().openContextMenu(null);
    it.run();
  };
  const move = (d: 1 | -1) => {
    let i = active;
    for (let k = 0; k < items.length; k++) {
      i = (i + d + items.length) % items.length;
      if (!items[i]!.disabled && items[i]!.id !== 'sep') break;
    }
    setActive(i);
  };

  return (
    <div
      ref={ref}
      className={s.menu}
      role="menu"
      aria-label={menu.title}
      tabIndex={-1}
      style={{ left: pos?.x ?? menu.x, top: pos?.y ?? menu.y, visibility: pos ? 'visible' : 'hidden' }}
      onContextMenu={(e) => e.preventDefault()}
      onKeyDown={(e) => {
        if (e.key === 'ArrowDown') {
          e.preventDefault();
          move(1);
        } else if (e.key === 'ArrowUp') {
          e.preventDefault();
          move(-1);
        } else if (e.key === 'Enter' || e.key === ' ') {
          e.preventDefault();
          runAt(active);
        } else if (e.key === 'Escape') {
          e.preventDefault();
          e.stopPropagation();
          useUiStore.getState().openContextMenu(null);
        }
      }}
    >
      <div className={s.head}>
        <strong>{menu.title}</strong>
        {menu.subtitle ? <span>{menu.subtitle}</span> : null}
      </div>
      {items.map((it, i) => {
        if (it.id === 'sep') return <div key={`sep-${i}`} className={s.sep} role="separator" />;
        const Icon = it.icon ? ACTION_ICONS[it.icon as ActionIcon] : undefined;
        return (
          <button
            key={`${it.id}-${i}`}
            type="button"
            role="menuitem"
            className={cx(s.item, i === active && s.active, it.danger && s.danger)}
            data-active={i === active ? '' : undefined}
            disabled={it.disabled}
            onMouseEnter={() => setActive(i)}
            onClick={() => runAt(i)}
          >
            <span className={s.icon}>{Icon ? <Icon size={15} /> : null}</span>
            <span className={s.label}>{it.label}</span>
            {it.hint ? <span className={s.hint}>{it.hint}</span> : null}
          </button>
        );
      })}
    </div>
  );
}

/** Short feedback bubble shown where a command was issued. */
export function CommandPing() {
  const ping = useUiStore((u) => u.ping);
  const [visible, setVisible] = useState(false);
  useEffect(() => {
    if (!ping) return;
    setVisible(true);
    // a longer answer (a drive order's terms) stays up long enough to read
    const id = window.setTimeout(() => setVisible(false), Math.max(ping.ok ? 1700 : 2600, ping.text.length * 40));
    return () => window.clearTimeout(id);
  }, [ping]);
  if (!ping || !visible) return null;
  const x = Math.min(Math.max(12, ping.x), window.innerWidth - 12);
  return (
    <div key={ping.seq} className={cx(s.ping, ping.ok ? s.pingOk : s.pingFail)} style={{ left: x, top: ping.y }} role="status">
      {ping.text}
    </div>
  );
}
