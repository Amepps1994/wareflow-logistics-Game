import { Fragment, useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import type { EntityRef, GameState, WeatherKind } from '../../types/game';
import { weatherView } from '../../game/ui-model/weather';
import { dockName } from '../../game/layout/siteLayout';
import { useGameStore } from '../../stores/gameStore';
import { useUiStore } from '../../stores/uiStore';
import { useSim, useNetwork, rowsEqual } from '../../hooks/useSim';
import { levelDef, LEVELS, XP_PER_PALLET } from '../../game/config/levels';
import { tierDef } from '../../game/config/contracts';
import { SITES, siteDef, type SiteId } from '../../game/config/sites';
import { siteRows } from '../../game/ui-model/network';
import { levelBlocker } from '../../game/ui-model/blockers';
import { carrier } from '../../data/carriers';
import { product } from '../../data/products';
import { clockString, fmtMoney, fmtRelative } from '../../utils/format';
import { FAST_FORWARD_DECISION_SPEED } from '../../game/simulation/Network';
import { CREDIT_LIMIT } from '../../game/config/balance';
import type { GameSpeed } from '../../game/simulation/Simulation';
import { saveNow } from '../../hooks/useAutosave';
import { useFocusTrap } from '../../hooks/useFocusTrap';
import { desktop } from '../../game/desktop';
import type { SlotClaim } from '../../game/save/saveSystem';
import { goToSite, openLink } from '../hud/actions';
import { backToCareer } from '../hud/startCareer';
import { TRUCK_STATUS_LABEL, FORKLIFT_STATUS_LABEL, SHIPMENT_STATUS_LABEL, TRACTOR_STATUS_LABEL } from '../../game/ui-model/describe';
import { STAFF_STATUS_LABEL } from '../../game/ui-model/staff';
import { ROLE_LABEL } from '../../game/config/staff';
import { Button, Kbd, Segmented, cx, Chip, Progress } from './primitives';
import {
  IconBell,
  IconBuilding2,
  IconChevronDown,
  IconCircleHelp,
  IconTarget,
  IconIdCard,
  IconForklift,
  IconLock,
  IconPackage,
  IconPause,
  IconSearch,
  IconTractor,
  IconHardHat,
  IconSettings,
  IconTruck,
  IconWarehouse,
  IconRoute,
  IconSave,
  IconGamepad2,
  IconGraduationCap,
  IconLogOut,
  IconPlay,
  IconCircleAlert,
  IconCircleCheck,
  IconInfo,
  IconTriangleAlert,
  IconX,
  IconSun,
  IconCloud,
  IconCloudRain,
  IconCloudFog,
  IconCloudSnow,
  IconThermometerSun,
  type IconComponent,
} from './icons';
import { SettingsMenu } from './SettingsMenu';
import { NavTabs } from './NavTabs';
import { Avatar, ProfileEditor } from './Profile';
import { useProfileStore } from '../../stores/profileStore';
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
  // a practice run says so in the bar (PracticeChip), in the room of the brand name and the profile's name
  const practice = useGameStore((g) => g.practice);
  return (
    <div className={s.chrome} data-hud="top">
      <header className={cx(s.bar, practice && s.practising)}>
        <div className={s.brand}>
          <Logo />
          <span className={s.wordmark}>
            WareFlow<span className={s.wordSub}>Logistics Command</span>
          </span>
        </div>
        <SearchBox />
        <div className={s.right}>
          {practice ? <PracticeChip /> : null}
          <SiteSelector />
          <ClockAndSpeed />
          <WeatherChip />
          <CashChip />
          <Notifications />
          <Profile />
          <SettingsButton />
        </div>
      </header>
      <NavTabs />
    </div>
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
  for (const site of SITES) {
    if (has(site.name, site.code, site.short)) out.push({ key: `site:${site.id}`, icon: IconBuilding2, title: site.name, sub: `${site.code} · ${site.id === st.siteId ? 'you are here' : 'site'}`, ref: null, site: true });
  }
  for (const t of Object.values(st.trucks)) {
    const c = carrier(t.carrierId).name;
    if (has(t.id, c, t.driver, t.plate)) out.push({ key: t.id, icon: IconTruck, title: t.id, sub: `${c} · ${TRUCK_STATUS_LABEL[t.status]}`, ref: { kind: 'truck', id: t.id } });
  }
  for (const f of Object.values(st.forklifts)) {
    if (has(f.id, f.operator)) out.push({ key: f.id, icon: IconForklift, title: f.id, sub: `${f.operator} · ${FORKLIFT_STATUS_LABEL[f.status]}`, ref: { kind: 'forklift', id: f.id } });
  }
  let people = 0;
  for (const m of Object.values(st.staff ?? {})) {
    if (people >= 4) break;
    if (m.status !== 'offsite' && has(m.name, m.id)) {
      out.push({ key: m.id, icon: IconHardHat, title: m.name, sub: `${ROLE_LABEL[m.role]} · ${STAFF_STATUS_LABEL[m.status]}`, ref: { kind: 'staff', id: m.id } });
      people++;
    }
  }
  const yt = st.yard?.tractor;
  if (yt && has(yt.id, 'yard tractor', 'terminal tractor', 'shunter')) {
    out.push({ key: yt.id, icon: IconTractor, title: yt.id, sub: `Yard tractor · ${TRACTOR_STATUS_LABEL[yt.status]}`, ref: { kind: 'tractor', id: yt.id } });
  }
  for (const sh of Object.values(st.shipments)) {
    if (has(sh.id, sh.customer, sh.destination, sh.origin))
      out.push({ key: sh.id, icon: IconRoute, title: `#${sh.id}`, sub: `${sh.type === 'inbound' ? `From ${sh.origin}` : `To ${sh.destination}`} · ${SHIPMENT_STATUS_LABEL[sh.status]}`, ref: { kind: 'shipment', id: sh.id } });
  }
  for (const d of Object.values(st.docks)) {
    if (has(`dock ${d.number}`, dockName(d).toLowerCase(), d.id)) out.push({ key: d.id, icon: IconWarehouse, title: dockName(d), sub: d.status, ref: { kind: 'dock', id: d.id } });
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
  // the state is mutated in place: subscribing to the version re-renders (and re-searches) as it changes
  useGameStore((g) => g.version);
  const sim = useGameStore((g) => g.sim);
  const results = searchState(sim.state, q);
  const open = overlay === 'search' && q.trim().length > 0;

  useEffect(() => {
    const onFocus = () => input.current?.focus();
    window.addEventListener('wf:focus-search', onFocus);
    return () => window.removeEventListener('wf:focus-search', onFocus);
  }, []);

  const choose = (r: SearchResult | undefined) => {
    if (!r) return;
    const ui = useUiStore.getState();
    if (r.site) {
      const id = r.key.slice(5) as SiteId;
      const net = useGameStore.getState().network;
      if (net.sites.has(id) && id !== net.activeId) goToSite(id);
      else ui.setOverlay('site');
    } else if (r.ref) {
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
        placeholder="Search trucks, forklifts, people, pallets…"
        aria-label="Search sites, trucks, forklifts, people, pallets and shipments"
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
  const rows = useNetwork(siteRows, rowsEqual);
  const lvl = useNetwork((n) => ({ level: n.progress.level, xp: n.progress.xp }));
  const here = rows.find((r) => r.status === 'active') ?? rows[0]!;
  const others = rows.filter((r) => r.status === 'open' && r.alerts > 0).length;
  const open = overlay === 'site';
  const next = LEVELS.find((l) => l.level === lvl.level + 1);
  const cur = levelDef(lvl.level);
  const [msg, setMsg] = useState<{ id: string; text: string } | null>(null);
  const openSite = (id: SiteId) => {
    const r = useGameStore.getState().openSite(id);
    if (!r.ok) {
      setMsg({ id, text: r.message });
      return;
    }
    const ui = useUiStore.getState();
    ui.select(null);
    ui.trackShipment(null);
    ui.setOverlay('none');
    ui.requestCamera({ kind: 'reset' });
    ui.pushToast({ severity: 'success', title: `${siteDef(id).name} is open`, body: 'Its first trucks are already on the way. Every open site keeps running in the background.' });
  };
  return (
    <div className={s.siteWrap}>
      <button
        type="button"
        className={cx(s.site, open && s.siteOpen)}
        onClick={() => setOverlay(open ? 'none' : 'site')}
        aria-expanded={open}
        aria-haspopup="menu"
        aria-label={`Site: ${here.name}, ${here.full}% full, ${here.docked} of ${here.docks} docks occupied.${others ? ` ${others} other site${others === 1 ? ' needs' : 's need'} attention.` : ''} Open the network menu`}
      >
        <span className={s.siteCode}>
          {here.code}
          {others ? <span className={s.siteAlert} /> : null}
        </span>
        <span className={s.siteText}>
          <span className={s.siteName}>
            <span className={s.long}>{here.name}</span>
            <span className={s.short}>{here.short}</span>
          </span>
          <span className={s.siteSub}>
            {here.full}% full · {here.docked}/{here.docks} docked
          </span>
        </span>
        <IconChevronDown size={15} />
      </button>
      {open ? (
        <div className={cx(s.popover, s.sitePop)} role="menu" aria-label="Network sites">
          <div className={s.popHead}>
            <strong>Network</strong>
            <span>
              Level {lvl.level} · {cur.name}
            </span>
          </div>
          {next ? (
            <div className={s.levelBar} title={`Shipments earn XP: ${XP_PER_PALLET.onTime} per pallet on time, ${XP_PER_PALLET.late} when late.`}>
              <Progress value={(lvl.xp - cur.xp) / (next.xp - cur.xp)} tone="info" size="sm" label="Progress to next level" />
              <span>
                {lvl.xp.toLocaleString('en-US')} / {next.xp.toLocaleString('en-US')} XP from on-time shipments · level {next.level} opens{' '}
                {SITES.find((x) => x.unlockLevel === next.level)?.name ?? next.name} and {tierDef(next.level).label.toLowerCase()} contracts
              </span>
            </div>
          ) : null}
          {rows.map((r) => {
            const live = r.status === 'active' || r.status === 'open';
            const sub =
              r.status === 'active'
                ? `You are here · ${r.full}% full · ${r.docked}/${r.docks} docked`
                : r.status === 'open'
                  ? `${r.full}% full · ${r.docked}/${r.docks} docked${r.waiting ? ` · ${r.waiting} waiting` : ''} · ${fmtMoney(r.revenueToday, { compact: true })} today`
                  : r.status === 'available'
                    ? r.pitch
                    : `${levelBlocker(lvl.level, r.unlockLevel) ?? ''} ${r.pitch}`.trim();
            const body = (
              <>
                <span className={cx(s.siteCode, r.status === 'locked' && s.siteCodeLocked)}>{r.code}</span>
                <span className={s.siteText}>
                  <span className={s.siteName}>{r.name}</span>
                  <span className={s.siteSub}>{msg?.id === r.id ? msg.text : sub}</span>
                </span>
              </>
            );
            if (live) {
              return (
                <button
                  key={r.id}
                  type="button"
                  role="menuitem"
                  className={cx(s.siteRow, s.siteRowButton, r.status === 'active' && s.siteRowCurrent)}
                  aria-current={r.status === 'active' ? 'true' : undefined}
                  onClick={() => (r.status === 'active' ? setOverlay('none') : goToSite(r.id))}
                >
                  {body}
                  {r.status === 'active' ? (
                    <Chip tone="good">Live</Chip>
                  ) : r.alerts ? (
                    <Chip tone="warn" icon={IconTriangleAlert}>
                      {r.alerts}
                    </Chip>
                  ) : (
                    <Chip tone="info">Open</Chip>
                  )}
                </button>
              );
            }
            return (
              <div key={r.id} className={s.siteRow} role="menuitem" aria-disabled={r.status === 'locked'}>
                {body}
                {r.status === 'available' ? (
                  <button
                    type="button"
                    className={s.openSiteBtn}
                    disabled={!!r.blocker}
                    title={r.blocker ?? `Open ${r.name}`}
                    onClick={() => openSite(r.id)}
                  >
                    Open · {fmtMoney(r.openCost, { compact: true })}
                  </button>
                ) : (
                  <IconLock size={15} aria-label="Locked" />
                )}
              </div>
            );
          })}
          <p className={s.popNote}>Every open site keeps running while you look at another. They share cash, reputation and the network level.</p>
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
  // fast-forward eases off while a decision waits (Network.effectiveSpeed)
  const decision = useSim((st) => st.events.some((e) => !e.resolved));
  const easing = speed > FAST_FORWARD_DECISION_SPEED && decision;
  const paused = speed === 0;
  return (
    <div className={s.clockWrap}>
      <div
        className={cx(s.live, paused && s.livePaused)}
        aria-live="off"
        title={easing ? `Running at ${FAST_FORWARD_DECISION_SPEED}× until the decision is made` : undefined}
      >
        {paused ? <IconPause size={12} /> : <span className={s.liveDot} />}
        <span className={s.liveText}>{paused ? 'Paused' : easing ? `${FAST_FORWARD_DECISION_SPEED}×` : 'Live'}</span>
        <span className={s.clock}>{clock.t}</span>
        <span className={s.day}>Day {clock.day}</span>
      </div>
      <Segmented
        label="Simulation speed"
        size="md"
        value={String(speed) as `${GameSpeed}`}
        onChange={(v) => useGameStore.getState().setSpeed(Number(v) as GameSpeed)}
        options={[
          { value: '0', label: <IconPause size={13} aria-label="Pause" />, title: 'Pause (Space)' },
          { value: '1', label: '1×', title: 'Normal speed, 1× · key 1' },
          { value: '2', label: '2×', title: 'Double speed, 2× · key 2' },
          { value: '4', label: '4×', title: `Fast, 4× · key 3: slows to ${FAST_FORWARD_DECISION_SPEED}× while a decision is open` },
          { value: '8', label: '8×', title: `Fast-forward, 8× · key 4: slows to ${FAST_FORWARD_DECISION_SPEED}× while a decision is open` },
        ]}
      />
    </div>
  );
}

const WEATHER_ICON: Record<WeatherKind, IconComponent> = {
  clear: IconSun,
  overcast: IconCloud,
  rain: IconCloudRain,
  fog: IconCloudFog,
  snow: IconCloudSnow,
  heat: IconThermometerSun,
};

/** The weather now and the forecast for the day ahead (ui-model/weather.ts), beside the clock. */
function WeatherChip() {
  const v = useSim((st) => weatherView(st), (a, b) => a.kind === b.kind && a.until === b.until && a.tempC === b.tempC && a.next?.at === b.next?.at && a.next?.kind === b.next?.kind && a.lines.length === b.lines.length);
  const Icon = WEATHER_ICON[v.kind];
  const now = `${v.label}${v.until ? ` until ${v.until}` : ''} · ${v.tempC}°C · ${v.month}`;
  const forecast = v.lines.map((l) => `${l.tomorrow ? 'tomorrow ' : ''}${l.when} ${l.label}`).join('\n');
  const title = `${now}${v.effect ? `\n${v.effect}` : ''}\n\nForecast\n${forecast}`;
  const active = !!v.effect;
  return (
    <div className={cx(s.weather, active && s.weatherActive)} title={title} aria-label={`Weather: ${now}`}>
      <Icon size={15} />
      <span className={s.weatherText}>
        <span className={s.weatherLabel}>{v.label}</span>
        {v.until ? <span className={s.weatherUntil}>until {v.until}</span> : v.next ? <span className={s.weatherUntil}>{v.next.label} {v.next.tomorrow ? 'tomorrow' : 'at'} {v.next.at}</span> : null}
      </span>
      <span className={s.weatherTemp}>{v.tempC}°</span>
    </div>
  );
}

function CashChip() {
  const cash = useSim((st) => Math.round(st.economy.cash));
  // the company's day: every open site, not only the one on screen (cash is shared, the day's figures are kept per site)
  const net = useNetwork((n) => ({ today: Math.round(n.states.reduce((a, st) => a + st.economy.revenueToday - st.economy.costsToday - st.economy.penaltiesToday, 0)), sites: n.states.length }));
  // overdrawn: what is left of the credit line before the bank freezes the account
  const credit = cash < 0 ? `${fmtMoney(cash - CREDIT_LIMIT)} of ${fmtMoney(-CREDIT_LIMIT)} credit left` : '';
  return (
    <div className={cx(s.cash, cash < 0 && s.cashNeg)} title={`Net today${net.sites > 1 ? ' (all sites)' : ''} ${fmtMoney(net.today, { sign: true })}${credit ? ` · ${credit}` : ''}`}>
      <span className={s.cashLabel}>Cash</span>
      <span className={s.cashValue}>
        {fmtMoney(cash)}
        {cash < 0 ? <span className={s.cashSub}>{fmtMoney(cash - CREDIT_LIMIT, { compact: true })} credit left</span> : null}
      </span>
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
  // what is new first, then the rest (routine records come in already read), 30 in all
  const items = useSim((st) => {
    const fresh = st.notifications.filter((n) => !n.read);
    const seen = st.notifications.filter((n) => n.read);
    return [...fresh, ...seen].slice(0, 30).map((n) => ({ id: n.id, sev: n.severity, title: n.title, body: n.body, t: n.t, read: n.read, entity: n.entity, link: n.link }));
  }, rowsEqual);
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
            {items.map((n, i) => {
              const Icon = SEV_ICON[n.sev];
              // a line between what is new and what has been seen (or was routine)
              const earlier = n.read && i > 0 && !items[i - 1]!.read;
              return (
                <Fragment key={n.id}>
                  {earlier ? <div className={s.notifDivider}>Earlier</div> : null}
                  <button
                    type="button"
                    className={cx(s.notif, !n.read && s.notifUnread, s[`sev-${n.sev}`])}
                    onClick={() => {
                      const st = useGameStore.getState().sim.state;
                      const item = st.notifications.find((x) => x.id === n.id);
                      if (item) item.read = true;
                      if (n.link) {
                        setOverlay('none');
                        openLink(n.link);
                      } else if (n.entity) {
                        // out of the way of the panel it opens (a pallet's Recount or Repack sits where the list hangs)
                        setOverlay('none');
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
                </Fragment>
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

/**
 * A practice run ("Replay the guided shift") saves nothing: the bar says so for as long as it runs, with the way
 * back to the career, which stands out once the guided shift is over. Only the button leaves the run. Narrower
 * bars keep less of it (the chip's title still says what it is): a shorter note, which stays down to 1000 px wide at
 * every UI size, then a shorter button alone, then on a phone, where the account menu is hidden, the button's icon.
 */
function PracticeChip() {
  const over = useSim((st) => st.tutorial.done);
  return (
    <span className={s.practice} title="Practice run: nothing here is saved. Your career stays as you left it." data-practice-chip>
      <IconGraduationCap size={14} />
      <span className={s.practiceText}>Practice run · not saved</span>
      <span className={s.practiceNote}>Not saved</span>
      <Button
        size="sm"
        variant={over ? 'primary' : 'secondary'}
        icon={IconPlay}
        aria-label="Back to my career"
        onClick={() => {
          useUiStore.getState().setOverlay('none');
          backToCareer();
        }}
      >
        <span className={s.practiceLong}>Back to my career</span>
        <span className={s.practiceShort}>My career</span>
      </Button>
    </span>
  );
}

/** Save now's note when another tab has taken this career's slot (useAutosave). */
const TAKEN_NOTE: Record<SlotClaim, string> = { opened: 'Open in another tab', replaced: 'Replaced in another tab', deleted: 'Deleted in another tab' };

function Profile() {
  const overlay = useUiStore((u) => u.overlay);
  const setOverlay = useUiStore((u) => u.setOverlay);
  const profile = useProfileStore((p) => p.profile);
  // a practice run ("Replay the guided shift") saves nothing: its menu leads back to the career instead
  const practice = useGameStore((g) => g.practice);
  const open = overlay === 'profile';
  const [saved, setSaved] = useState('');
  const [editing, setEditing] = useState(false);
  // where the player is going when the game could not be saved first, until they say so
  const [leaving, setLeaving] = useState<'menu' | 'replay' | 'quit' | null>(null);
  const name = profile?.name ?? 'Your profile';
  const role = profile?.title ?? 'Not set up yet';
  const showEditor = open && editing;
  const close = () => {
    setEditing(false);
    setLeaving(null);
    setOverlay('none');
  };
  const leave = (to: 'menu' | 'replay' | 'quit') => {
    close();
    if (to === 'quit') {
      desktop?.quit();
      return;
    }
    // back to the main menu with a note: New game there runs the guided shift again, as a practice run
    if (to === 'replay') useUiStore.getState().setTitleHint('replay');
    useGameStore.getState().setStarted(false);
  };
  // the title screen (or a closed window) has no way back to the game in memory, so when the save fails
  // (storage blocked in this window) the player decides. A finished run, a practice run and a career another
  // tab plays now save nothing anyway and leave at once
  const saveAndLeave = (to: 'menu' | 'replay' | 'quit') => {
    const ok = saveNow();
    // read after the save, which may just have found the career taken over by another tab
    const g = useGameStore.getState();
    if (ok || g.network.gameOver || g.practice || g.openElsewhere) leave(to);
    else setLeaving(to);
  };
  return (
    <div className={s.profileWrap}>
      <button
        type="button"
        className={cx(s.profile, open && s.siteOpen)}
        onClick={() => {
          if (open) close();
          else {
            setEditing(false);
            setLeaving(null);
            setOverlay('profile');
          }
        }}
        aria-expanded={open}
        aria-haspopup="menu"
        aria-label={`${name}, ${role}: account menu`}
        title={`${name} · ${role}`}
        data-profile-button
      >
        <Avatar profile={profile} />
        <span className={s.profileText}>
          <span className={s.profileName}>{name}</span>
          <span className={s.profileRole}>{role}</span>
        </span>
        <IconChevronDown size={15} />
      </button>
      {showEditor ? (
        <div className={cx(s.popover, s.profilePop)} role="dialog" aria-label={profile ? 'Edit profile' : 'Create your profile'}>
          <ProfileEditor
            heading={profile ? 'Edit profile' : 'Create your profile'}
            intro={profile ? undefined : 'Your name and badge show at the top of the screen. They stay on this computer.'}
            submitLabel={profile ? 'Save' : 'Create profile'}
            cancelLabel="Back"
            onDone={close}
            onCancel={() => setEditing(false)}
          />
        </div>
      ) : null}
      {open && !showEditor ? (
        <div className={cx(s.popover, s.menuPop)} role="menu">
          {profile ? (
            <div className={s.menuHead}>
              <Avatar profile={profile} size={38} />
              <span className={s.menuHeadText}>
                <strong>{profile.name}</strong>
                <span>{profile.title}</span>
              </span>
            </div>
          ) : null}
          <button type="button" role="menuitem" className={s.menuItem} onClick={() => setEditing(true)} data-profile-edit>
            <IconIdCard size={16} /> {profile ? 'Edit profile' : 'Create your profile'}
          </button>
          {practice ? (
            <button
              type="button"
              role="menuitem"
              className={s.menuItem}
              onClick={() => {
                close();
                backToCareer();
              }}
              data-back-to-career
            >
              <IconPlay size={16} /> Back to my career
            </button>
          ) : (
            <button
              type="button"
              role="menuitem"
              className={s.menuItem}
              onClick={() => {
                const ok = saveNow();
                const taken = useGameStore.getState().openElsewhere;
                setSaved(ok ? 'Saved' : taken ? TAKEN_NOTE[taken] : 'Storage unavailable');
                window.setTimeout(() => setSaved(''), 1600);
              }}
            >
              <IconSave size={16} /> Save now {saved ? <em className={s.menuNote}>{saved}</em> : null}
            </button>
          )}
          <button type="button" role="menuitem" className={s.menuItem} onClick={() => saveAndLeave('menu')}>
            <IconGamepad2 size={16} /> Main menu (saved games, new game)
          </button>
          {desktop ? (
            <button type="button" role="menuitem" className={s.menuItem} onClick={() => saveAndLeave('quit')}>
              <IconLogOut size={16} /> {practice ? 'Quit' : 'Save and quit'}
            </button>
          ) : null}
          <button type="button" role="menuitem" className={s.menuItem} onClick={() => setOverlay('goals')}>
            <IconTarget size={16} /> Goals
          </button>
          {practice ? null : (
            <button type="button" role="menuitem" className={s.menuItem} onClick={() => saveAndLeave('replay')}>
              <IconGraduationCap size={16} /> Replay the guided shift
            </button>
          )}
          <button type="button" role="menuitem" className={s.menuItem} onClick={() => setOverlay('settings')}>
            <IconSettings size={16} /> Settings
          </button>
          <button type="button" role="menuitem" className={s.menuItem} onClick={() => setOverlay('help')}>
            <IconCircleHelp size={16} /> Controls &amp; help
          </button>
          {leaving ? (
            <div className={s.menuConfirm} role="alert">
              <span>This game can’t be saved in this window. {leaving === 'quit' ? 'Quit' : 'Leave it'} anyway?</span>
              <span className={s.menuConfirmActions}>
                <Button size="sm" variant="ghost" onClick={() => setLeaving(null)}>
                  Stay
                </Button>
                <Button size="sm" variant="danger" onClick={() => leave(leaving)}>
                  {leaving === 'quit' ? 'Quit' : 'Leave'}
                </Button>
              </span>
            </div>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}

/**
 * Settings opens as a centred modal dialog. It is rendered into <body> (a portal) rather than
 * under the bar: the bar's backdrop-filter would make it the containing block of the fixed
 * backdrop, and the bar's stacking context would keep the dialog under the debug panel.
 * The account menu opens it too, for when the bar is too wide for the gear to show.
 */
function SettingsButton() {
  const overlay = useUiStore((u) => u.overlay);
  const setOverlay = useUiStore((u) => u.setOverlay);
  const open = overlay === 'settings';
  const ref = useRef<HTMLDivElement>(null);
  // focus moves into the dialog and back to this button when it closes
  useFocusTrap(ref, open);
  const close = () => setOverlay('none');
  return (
    <div className={s.bellWrap}>
      <button type="button" className={cx(s.iconBtn, open && s.iconBtnOn)} aria-label="Settings" title="Settings" onClick={() => setOverlay(open ? 'none' : 'settings')}>
        <IconSettings size={18} />
      </button>
      {open
        ? createPortal(
            <div className={s.dialogBackdrop} onPointerDown={(e) => e.target === e.currentTarget && close()}>
              <div ref={ref} className={s.settingsDialog} role="dialog" aria-modal="true" aria-label="Settings" tabIndex={-1} onKeyDown={(e) => {
                  // handled here: the global Escape chain must not go on to deselect or close the open page
                  if (e.key === 'Escape') {
                    e.preventDefault();
                    close();
                  }
                }}
              >
                <button type="button" className={s.dialogClose} aria-label="Close settings" title="Close settings (Esc)" onClick={close}>
                  <IconX size={16} />
                </button>
                <SettingsMenu />
              </div>
            </div>,
            document.body,
          )
        : null}
    </div>
  );
}

export function useCloseOverlaysOnOutsideClick(): void {
  useEffect(() => {
    const onDown = (e: PointerEvent) => {
      const ui = useUiStore.getState();
      if (ui.overlay === 'none' || ui.overlay === 'help' || ui.overlay === 'goals') return;
      const el = e.target as HTMLElement | null;
      // the Settings dialog (and its backdrop, which closes it itself) handles its own clicks
      if (el?.closest(`.${s.popover}, .${s.search}, .${s.siteWrap}, .${s.bellWrap}, .${s.profileWrap}, .${s.dialogBackdrop}`)) return;
      ui.setOverlay('none');
    };
    window.addEventListener('pointerdown', onDown, true);
    return () => window.removeEventListener('pointerdown', onDown, true);
  }, []);
}

