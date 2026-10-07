import { useEffect, useMemo, useRef, useState } from 'react';
import type { EntityRef, GameState } from '../../types/game';
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { useSim, rowsEqual } from '../../hooks/useSim';
import { NETWORK_SITES, levelDef, LEVELS } from '../../game/config/levels';
import { MANAGER, carrier } from '../../data/carriers';
import { product } from '../../data/products';
import { clockString, fmtMoney, fmtRelative } from '../../utils/format';
import { getLayout } from '../../game/layout/siteLayout';
import { storageCounts } from '../../game/simulation/helpers';
import { saveGame } from '../../game/save/saveSystem';
import { saveNow } from '../../hooks/useAutosave';
import { TRUCK_STATUS_LABEL, FORKLIFT_STATUS_LABEL, SHIPMENT_STATUS_LABEL } from '../../game/ui-model/describe';
import { Kbd, Segmented, cx, Chip, Progress } from './primitives';
import {
  IconBell,
  IconBuilding2,
  IconChevronDown,
  IconCircleHelp,
  IconForklift,
  IconLock,
  IconPackage,
  IconPause,
  IconSearch,
  IconSettings,
  IconTruck,
  IconWarehouse,
  IconRoute,
  IconSave,
  IconGamepad2,
  IconCircleAlert,
  IconCircleCheck,
  IconInfo,
  IconTriangleAlert,
  type IconComponent,
} from './icons';
import { SettingsMenu } from './SettingsMenu';
import s from './TopBar.module.css';

export function Logo() {
  return (
    <svg width="30" height="30" viewBox="0 0 32 32" aria-hidden className={s.logoMark}>
      <path d="M16 2.5 28.5 9.5 16 16.5 3.5 9.5z" fill="#a9c0ff" />
      <path d="M3.5 9.5 16 16.5v13L3.5 22.5z" fill="#2554e8" />
      <path d="M28.5 9.5 16 16.5v13l12.5-7z" fill="#1a3cb0" />
      <path d="M9 10.2 16 6.4l7 3.8" fill="none" stroke="#fff" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  );
}

export function TopBar() {
  return (
    <header className={s.bar} data-hud="top">
      <div className={s.brand}>
        <Logo />
        <span className={s.wordmark}>
          WareFlow<span className={s.wordSub}>Logistics Command</span>
        </span>
      </div>
      <SearchBox />
      <div className={s.right}>
        <SiteSelector />
        <ClockAndSpeed />
        <CashChip />
        <Notifications />
        <Profile />
        <SettingsButton />
      </div>
    </header>
  );
}

// ---------------------------------------------------------------------------
// Search
// ---------------------------------------------------------------------------

interface SearchResult {
  key: string;
  icon: IconComponent;
  title: string;
  sub: string;
  ref: EntityRef | null;
  site?: boolean;
}

function searchState(st: GameState, q: string): SearchResult[] {
  const query = q.trim().toLowerCase();
  if (!query) return [];
  const out: SearchResult[] = [];
  const has = (...xs: string[]) => xs.some((x) => x.toLowerCase().includes(query));
  for (const site of NETWORK_SITES) {
    if (has(site.name, site.code)) out.push({ key: `site:${site.id}`, icon: IconBuilding2, title: site.name, sub: `${site.code} · site`, ref: null, site: true });
  }
  for (const t of Object.values(st.trucks)) {
    const c = carrier(t.carrierId).name;
    if (has(t.id, c, t.driver, t.plate)) out.push({ key: t.id, icon: IconTruck, title: t.id, sub: `${c} · ${TRUCK_STATUS_LABEL[t.status]}`, ref: { kind: 'truck', id: t.id } });
  }
  for (const f of Object.values(st.forklifts)) {
    if (has(f.id, f.operator)) out.push({ key: f.id, icon: IconForklift, title: f.id, sub: `${f.operator} · ${FORKLIFT_STATUS_LABEL[f.status]}`, ref: { kind: 'forklift', id: f.id } });
  }
  for (const sh of Object.values(st.shipments)) {
    if (has(sh.id, sh.customer, sh.destination, sh.origin))
      out.push({ key: sh.id, icon: IconRoute, title: `#${sh.id}`, sub: `${sh.type === 'inbound' ? `From ${sh.origin}` : `To ${sh.destination}`} · ${SHIPMENT_STATUS_LABEL[sh.status]}`, ref: { kind: 'shipment', id: sh.id } });
  }
  for (const d of Object.values(st.docks)) {
    if (has(`dock ${d.number}`, d.id)) out.push({ key: d.id, icon: IconWarehouse, title: `Dock ${d.number}`, sub: d.status, ref: { kind: 'dock', id: d.id } });
  }
  let pallets = 0;
  for (const p of Object.values(st.pallets)) {
    if (pallets >= 6) break;
    const pr = product(p.sku);
    if (has(p.id, p.sku, pr.name)) {
      out.push({ key: p.id, icon: IconPackage, title: p.id, sub: `${pr.name} · ${p.recordedUnits} units`, ref: { kind: 'pallet', id: p.id } });
      pallets++;
    }
  }
  return out.slice(0, 10);
}

function SearchBox() {
  const overlay = useUiStore((u) => u.overlay);
  const setOverlay = useUiStore((u) => u.setOverlay);
  const [q, setQ] = useState('');
  const [active, setActive] = useState(0);
  const input = useRef<HTMLInputElement>(null);
  const version = useGameStore((g) => g.version);
  const sim = useGameStore((g) => g.sim);
  const results = useMemo(() => searchState(sim.state, q), [q, sim, version]);
  const open = overlay === 'search' && q.trim().length > 0;

  useEffect(() => {
    const onFocus = () => input.current?.focus();
    window.addEventListener('wf:focus-search', onFocus);
    return () => window.removeEventListener('wf:focus-search', onFocus);
  }, []);

  const choose = (r: SearchResult | undefined) => {
    if (!r) return;
    const ui = useUiStore.getState();
    if (r.site) ui.setOverlay('site');
    else if (r.ref) {
      if (r.ref.kind === 'shipment') {
        ui.trackShipment(r.ref.id);
        ui.select(r.ref);
      } else {
        ui.select(r.ref);
        ui.requestCamera({ kind: 'focus', entity: r.ref });
      }
      ui.setOverlay('none');
    }
    setQ('');
    input.current?.blur();
  };

  return (
    <div className={s.search} role="search">
      <IconSearch size={16} className={s.searchIcon} />
      <input
        ref={input}
        className={s.searchInput}
        value={q}
        placeholder="Search sites, trucks, forklifts, pallets, shipments..."
        aria-label="Search sites, trucks, forklifts, pallets and shipments"
        onChange={(e) => {
          setQ(e.target.value);
          setActive(0);
          setOverlay('search');
        }}
        onFocus={() => setOverlay('search')}
        onKeyDown={(e) => {
          if (e.key === 'ArrowDown') {
            e.preventDefault();
            setActive((a) => Math.min(results.length - 1, a + 1));
          } else if (e.key === 'ArrowUp') {
            e.preventDefault();
            setActive((a) => Math.max(0, a - 1));
          } else if (e.key === 'Enter') choose(results[active]);
          else if (e.key === 'Escape') {
            setQ('');
            input.current?.blur();
            setOverlay('none');
          }
        }}
      />
      <Kbd>/</Kbd>
      {open ? (
        <div className={s.dropdown} role="listbox" aria-label="Search results">
          {results.length === 0 ? <div className={s.noResults}>Nothing matches “{q}”.</div> : null}
          {results.map((r, i) => (
            <button
              key={r.key}
              type="button"
              role="option"
              aria-selected={i === active}
              className={cx(s.result, i === active && s.resultActive)}
              onMouseEnter={() => setActive(i)}
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => choose(r)}
            >
              <r.icon size={16} />
              <span className={s.resultTitle}>{r.title}</span>
              <span className={s.resultSub}>{r.sub}</span>
            </button>
          ))}
        </div>
      ) : null}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Site selector
// ---------------------------------------------------------------------------

function SiteSelector() {
  const overlay = useUiStore((u) => u.overlay);
  const setOverlay = useUiStore((u) => u.setOverlay);
  const info = useSim((st) => {
    const L = getLayout(st.upgrades);
    const c = storageCounts(st, L);
    const docked = Object.values(st.docks).filter((d) => d.status === 'occupied').length;
    return { full: c.capacity ? Math.round((c.used / c.capacity) * 100) : 0, docked, docks: Object.keys(st.docks).length, level: st.progress.level, xp: st.progress.xp };
  });
  const open = overlay === 'site';
  const next = LEVELS.find((l) => l.level === info.level + 1);
  const cur = levelDef(info.level);
  return (
    <div className={s.siteWrap}>
      <button
        type="button"
        className={cx(s.site, open && s.siteOpen)}
        onClick={() => setOverlay(open ? 'none' : 'site')}
        aria-expanded={open}
        aria-haspopup="menu"
        aria-label={`Site: Southfield Distribution Center, ${info.full}% full, ${info.docked} of ${info.docks} docks occupied. Open network menu`}
      >
        <span className={s.siteCode}>WH-01</span>
        <span className={s.siteText}>
          <span className={s.siteName}>
            <span className={s.long}>Southfield Distribution Center</span>
            <span className={s.short}>Southfield DC</span>
          </span>
          <span className={s.siteSub}>
            {info.full}% full · {info.docked}/{info.docks} docked
          </span>
        </span>
        <IconChevronDown size={15} />
      </button>
      {open ? (
        <div className={cx(s.popover, s.sitePop)} role="menu">
          <div className={s.popHead}>
            <strong>Network</strong>
            <span>
              Level {info.level} · {cur.name}
            </span>
          </div>
          {next ? (
            <div className={s.levelBar}>
              <Progress value={(info.xp - cur.xp) / (next.xp - cur.xp)} tone="info" size="sm" label="Progress to next level" />
              <span>
                {info.xp.toLocaleString('en-US')} / {next.xp.toLocaleString('en-US')} XP to {next.name}
              </span>
            </div>
          ) : null}
          {NETWORK_SITES.map((site) => {
            const unlocked = info.level >= site.unlockLevel;
            const current = site.playable;
            return (
              <div key={site.id} className={cx(s.siteRow, current && s.siteRowCurrent)} role="menuitem" aria-disabled={!current}>
                <span className={cx(s.siteCode, !unlocked && s.siteCodeLocked)}>{site.code}</span>
                <span className={s.siteText}>
                  <span className={s.siteName}>{site.name}</span>
                  <span className={s.siteSub}>
                    {current ? 'You are here' : unlocked ? 'Unlocked · partner site (contracts & products)' : `Unlocks at level ${site.unlockLevel}`}
                  </span>
                </span>
                {current ? <Chip tone="good">Live</Chip> : unlocked ? <Chip tone="info">Partner</Chip> : <IconLock size={15} />}
              </div>
            );
          })}
          <p className={s.popNote}>Growing the network unlocks busier contracts, new products and bigger trucks at Southfield.</p>
        </div>
      ) : null}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Clock, speed, cash
// ---------------------------------------------------------------------------

function ClockAndSpeed() {
  const speed = useGameStore((g) => g.speed);
  const clock = useSim((st) => ({ t: clockString(st.time), day: st.day }));
  const paused = speed === 0;
  return (
    <div className={s.clockWrap}>
      <div className={cx(s.live, paused && s.livePaused)} aria-live="off">
        {paused ? <IconPause size={12} /> : <span className={s.liveDot} />}
        <span className={s.liveText}>{paused ? 'Paused' : 'Live'}</span>
        <span className={s.clock}>{clock.t}</span>
        <span className={s.day}>Day {clock.day}</span>
      </div>
      <Segmented
        label="Simulation speed"
        size="sm"
        value={String(speed) as '0' | '1' | '2' | '4'}
        onChange={(v) => useGameStore.getState().setSpeed(Number(v) as 0 | 1 | 2 | 4)}
        options={[
          { value: '0', label: <IconPause size={13} />, title: 'Pause (Space)' },
          { value: '1', label: '1×', title: 'Normal speed (1)' },
          { value: '2', label: '2×', title: 'Double speed (2)' },
          { value: '4', label: '4×', title: 'Fast (3)' },
        ]}
      />
    </div>
  );
}

function CashChip() {
  const cash = useSim((st) => Math.round(st.economy.cash));
  const today = useSim((st) => Math.round(st.economy.revenueToday - st.economy.costsToday - st.economy.penaltiesToday));
  return (
    <div className={cx(s.cash, cash < 0 && s.cashNeg)} title={`Net today ${fmtMoney(today, { sign: true })}`}>
      <span className={s.cashLabel}>Cash</span>
      <span className={s.cashValue}>{fmtMoney(cash)}</span>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Notifications
// ---------------------------------------------------------------------------

const SEV_ICON = { info: IconInfo, success: IconCircleCheck, warning: IconTriangleAlert, critical: IconCircleAlert } as const;

function Notifications() {
  const overlay = useUiStore((u) => u.overlay);
  const setOverlay = useUiStore((u) => u.setOverlay);
  const open = overlay === 'notifications';
  const unread = useSim((st) => st.notifications.filter((n) => !n.read).length);
  const items = useSim(
    (st) => st.notifications.slice(0, 30).map((n) => ({ id: n.id, sev: n.severity, title: n.title, body: n.body, t: n.t, read: n.read, entity: n.entity })),
    rowsEqual,
  );
  const now = useSim((st) => Math.floor(st.time / 6));
  const markAll = () => {
    for (const n of useGameStore.getState().sim.state.notifications) n.read = true;
    useGameStore.getState().bump();
  };
  return (
    <div className={s.bellWrap}>
      <button
        type="button"
        className={cx(s.iconBtn, open && s.iconBtnOn)}
        aria-label={`Notifications${unread ? `, ${unread} unread` : ''}`}
        title="Notifications"
        onClick={() => {
          setOverlay(open ? 'none' : 'notifications');
        }}
      >
        <IconBell size={18} />
        {unread ? <span className={s.badge}>{unread > 9 ? '9+' : unread}</span> : null}
      </button>
      {open ? (
        <div className={cx(s.popover, s.notifPop)} role="dialog" aria-label="Notifications">
          <div className={s.popHead}>
            <strong>Notifications</strong>
            <button type="button" className={s.linkBtn} onClick={markAll}>
              Mark all read
            </button>
          </div>
          <div className={s.notifList}>
            {items.length === 0 ? <div className={s.noResults}>All quiet.</div> : null}
            {items.map((n) => {
              const Icon = SEV_ICON[n.sev];
              return (
                <button
                  key={n.id}
                  type="button"
                  className={cx(s.notif, !n.read && s.notifUnread, s[`sev-${n.sev}`])}
                  onClick={() => {
                    const st = useGameStore.getState().sim.state;
                    const item = st.notifications.find((x) => x.id === n.id);
                    if (item) item.read = true;
                    if (n.entity) {
                      const ui = useUiStore.getState();
                      if (n.entity.kind === 'shipment') ui.trackShipment(n.entity.id);
                      ui.select(n.entity);
                      ui.requestCamera({ kind: 'focus', entity: n.entity });
                    }
                    useGameStore.getState().bump();
                  }}
                >
                  <Icon size={16} />
                  <span className={s.notifText}>
                    <strong>{n.title}</strong>
                    {n.body ? <span>{n.body}</span> : null}
                  </span>
                  <span className={s.notifTime}>{fmtRelative(n.t - now * 6)}</span>
                </button>
              );
            })}
          </div>
        </div>
      ) : null}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Profile & settings
// ---------------------------------------------------------------------------

function Profile() {
  const overlay = useUiStore((u) => u.overlay);
  const setOverlay = useUiStore((u) => u.setOverlay);
  const open = overlay === 'profile';
  const [saved, setSaved] = useState('');
  return (
    <div className={s.profileWrap}>
      <button
        type="button"
        className={cx(s.profile, open && s.siteOpen)}
        onClick={() => setOverlay(open ? 'none' : 'profile')}
        aria-expanded={open}
        aria-haspopup="menu"
        aria-label={`${MANAGER.name}, ${MANAGER.role}: account menu`}
        title={`${MANAGER.name} · ${MANAGER.role}`}
      >
        <span className={s.avatar} aria-hidden>
          {MANAGER.initials}
        </span>
        <span className={s.profileText}>
          <span className={s.profileName}>{MANAGER.name}</span>
          <span className={s.profileRole}>{MANAGER.role}</span>
        </span>
        <IconChevronDown size={15} />
      </button>
      {open ? (
        <div className={cx(s.popover, s.menuPop)} role="menu">
          <button
            type="button"
            role="menuitem"
            className={s.menuItem}
            onClick={() => {
              const ok = saveGame(useGameStore.getState().sim.state, useUiStore.getState().settings);
              setSaved(ok ? 'Saved' : 'Storage unavailable');
              window.setTimeout(() => setSaved(''), 1600);
            }}
          >
            <IconSave size={16} /> Save now {saved ? <em className={s.menuNote}>{saved}</em> : null}
          </button>
          <button
            type="button"
            role="menuitem"
            className={s.menuItem}
            onClick={() => {
              setOverlay('none');
              saveNow();
              useGameStore.getState().setStarted(false);
            }}
          >
            <IconGamepad2 size={16} /> Main menu (new game, continue, reset)
          </button>
          <button type="button" role="menuitem" className={s.menuItem} onClick={() => setOverlay('help')}>
            <IconCircleHelp size={16} /> Controls &amp; help
          </button>
        </div>
      ) : null}
    </div>
  );
}

function SettingsButton() {
  const overlay = useUiStore((u) => u.overlay);
  const setOverlay = useUiStore((u) => u.setOverlay);
  const open = overlay === 'settings';
  return (
    <div className={s.bellWrap}>
      <button type="button" className={cx(s.iconBtn, open && s.iconBtnOn)} aria-label="Settings" title="Settings" onClick={() => setOverlay(open ? 'none' : 'settings')}>
        <IconSettings size={18} />
      </button>
      {open ? (
        <div className={cx(s.popover, s.settingsPop)} role="dialog" aria-label="Settings">
          <SettingsMenu />
        </div>
      ) : null}
    </div>
  );
}

export function useCloseOverlaysOnOutsideClick(): void {
  useEffect(() => {
    const onDown = (e: PointerEvent) => {
      const ui = useUiStore.getState();
      if (ui.overlay === 'none' || ui.overlay === 'help') return;
      const el = e.target as HTMLElement | null;
      if (el?.closest(`.${s.popover}, .${s.search}, .${s.siteWrap}, .${s.bellWrap}, .${s.profileWrap}`)) return;
      ui.setOverlay('none');
    };
    window.addEventListener('pointerdown', onDown, true);
    return () => window.removeEventListener('pointerdown', onDown, true);
  }, []);
}

