import { useEffect } from 'react';
import { useUiStore, type Toast } from '../../stores/uiStore';
import { cx } from '../ui/primitives';
import { IconCircleAlert, IconCircleCheck, IconInfo, IconTriangleAlert, IconX } from '../ui/icons';
import { selectAndFocus } from './actions';
import s from './Toasts.module.css';

const ICON = { info: IconInfo, success: IconCircleCheck, warning: IconTriangleAlert, critical: IconCircleAlert } as const;
const LIFE = { info: 4600, success: 4600, warning: 6500, critical: 9000 } as const;

/** Transient notifications (the bell keeps the full history). */
export function Toasts() {
  const toasts = useUiStore((u) => u.toasts);
  return (
    <div className={s.stack} aria-live="polite" aria-relevant="additions">
      {toasts.map((t) => (
        <ToastItem key={t.id} toast={t} />
      ))}
    </div>
  );
}

function ToastItem({ toast }: { toast: Toast }) {
  useEffect(() => {
    const id = window.setTimeout(() => useUiStore.getState().dismissToast(toast.id), LIFE[toast.severity]);
    return () => window.clearTimeout(id);
  }, [toast.id, toast.severity]);
  const Icon = ICON[toast.severity];
  return (
    <div className={cx(s.toast, s[toast.severity])} role={toast.severity === 'critical' ? 'alert' : 'status'}>
      <span className={s.icon}>
        <Icon size={17} />
      </span>
      <div className={s.text}>
        <strong>{toast.title}</strong>
        {toast.body ? <span>{toast.body}</span> : null}
        {toast.entity ? (
          <button
            type="button"
            className={s.view}
            onClick={() => {
              selectAndFocus(toast.entity!);
              useUiStore.getState().dismissToast(toast.id);
            }}
          >
            Show me
          </button>
        ) : null}
      </div>
      <button type="button" className={s.close} aria-label="Dismiss" onClick={() => useUiStore.getState().dismissToast(toast.id)}>
        <IconX size={14} />
      </button>
      <span className={s.timer} style={{ animationDuration: `${LIFE[toast.severity]}ms` }} />
    </div>
  );
}
