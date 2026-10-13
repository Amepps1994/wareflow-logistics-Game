import { useEffect } from 'react';
import { useUiStore, type Toast } from '../../stores/uiStore';
import { cx } from '../ui/primitives';
import { IconCircleAlert, IconCircleCheck, IconInfo, IconTriangleAlert, IconX } from '../ui/icons';
import { openLink, selectAndFocus } from './actions';
import { useGameStore } from '../../stores/gameStore';
import { goToSite } from '../ui/TopBar';
import { isSiteId, siteDef, type SiteId } from '../../game/config/sites';
import type { NotificationLink } from '../../types/game';
import s from './Toasts.module.css';

const ICON = { info: IconInfo, success: IconCircleCheck, warning: IconTriangleAlert, critical: IconCircleAlert } as const;
const LIFE = { info: 4600, success: 4600, warning: 6500, critical: 9000 } as const;
/** What the link button opens. */
const LINK_LABEL: Record<NotificationLink, string> = { goals: 'See goals', contracts: 'Open contracts', upgrades: 'Open upgrades', staff: 'Open staff', performance: 'Open performance' };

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
        {toast.entity || toast.link || toast.siteId ? (
          <button
            type="button"
            className={s.view}
            onClick={() => {
              const net = useGameStore.getState().network;
              const elsewhere = toast.siteId && isSiteId(toast.siteId) && toast.siteId !== net.activeId && net.sites.has(toast.siteId);
              const show = () => {
                if (toast.link) openLink(toast.link);
                else if (toast.entity) selectAndFocus(toast.entity);
              };
              if (elsewhere) goToSite(toast.siteId as SiteId, show);
              else show();
              useUiStore.getState().dismissToast(toast.id);
            }}
          >
            {toast.siteId ? `Go to ${siteDef(toast.siteId).short}` : toast.link ? LINK_LABEL[toast.link] : 'Show me'}
          </button>
        ) : null}
      </div>
      <button type="button" className={s.close} aria-label={toast.title ? `Dismiss: ${toast.title}` : 'Dismiss'} onClick={() => useUiStore.getState().dismissToast(toast.id)}>
        <IconX size={14} />
      </button>
      <span className={s.timer} style={{ animationDuration: `${LIFE[toast.severity]}ms` }} />
    </div>
  );
}
