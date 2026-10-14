import type { EntityRef } from '../../types/game';
import { useUiStore, type RightTab } from '../../stores/uiStore';
import { useSim } from '../../hooks/useSim';
import { UPGRADES, upgradeCost } from '../../game/config/upgrades';
import { upgradeLimit } from '../../game/config/sites';
import { uncrewedForklifts } from '../../game/systems/staffSystem';
import { cx, IconButton } from '../ui/primitives';
import { IconChevronLeft, IconPanelRightClose, IconPanelRightOpen, IconLayoutDashboard, IconChartColumn, IconSparkles, IconUsers, IconHandshake } from '../ui/icons';
import { OverviewPanel } from './panels/OverviewPanel';
import { PerformancePanel } from './panels/PerformancePanel';
import { UpgradesPanel } from './panels/UpgradesPanel';
import { TruckPanel } from './panels/TruckPanel';
import { ForkliftPanel } from './panels/ForkliftPanel';
import { DockPanel } from './panels/DockPanel';
import { PalletPanel, SlotPanel, StallPanel, ChargerPanel, GatePanel, ShipmentPanel } from './panels/MiscPanels';
import { TractorPanel } from './panels/TractorPanel';
import { StaffPanel } from './panels/StaffPanel';
import { PersonPanel } from './panels/PersonPanel';
import { ContractsPanel } from './panels/ContractsPanel';
import s from './RightPanel.module.css';

const TAB_LABEL: Record<RightTab, string> = {
  overview: 'Overview',
  contracts: 'Contracts',
  performance: 'Performance',
  upgrades: 'Upgrades',
  staff: 'Staff',
};

function TabBody({ tab }: { tab: RightTab }) {
  switch (tab) {
    case 'contracts':
      return <ContractsPanel />;
    case 'performance':
      return <PerformancePanel />;
    case 'upgrades':
      return <UpgradesPanel />;
    case 'staff':
      return <StaffPanel />;
    default:
      return <OverviewPanel />;
  }
}

const KIND_LABEL: Record<EntityRef['kind'], string> = {
  truck: 'Truck',
  forklift: 'Forklift',
  pallet: 'Pallet',
  dock: 'Loading dock',
  slot: 'Storage position',
  stall: 'Staging bay',
  charger: 'Charger',
  warehouse: 'Warehouse',
  gate: 'Gate',
  shipment: 'Shipment',
  site: 'Site',
  tractor: 'Yard tractor',
  staff: 'Member of staff',
};

function Detail({ sel }: { sel: EntityRef }) {
  switch (sel.kind) {
    case 'truck':
      return <TruckPanel id={sel.id} />;
    case 'forklift':
      return <ForkliftPanel id={sel.id} />;
    case 'dock':
      return <DockPanel id={sel.id} />;
    case 'pallet':
      return <PalletPanel id={sel.id} />;
    case 'slot':
      return <SlotPanel id={sel.id} />;
    case 'stall':
      return <StallPanel id={sel.id} />;
    case 'charger':
      return <ChargerPanel id={sel.id} />;
    case 'tractor':
      return <TractorPanel />;
    case 'staff':
      return <PersonPanel id={sel.id} />;
    case 'gate':
      return <GatePanel />;
    case 'shipment':
      return <ShipmentPanel id={sel.id} />;
    default:
      return <OverviewPanel />;
  }
}

/** Contextual operations panel: site overview / performance / upgrades, or the selected object's details. */
export function RightPanel() {
  const sel = useUiStore((u) => u.selection);
  const tab = useUiStore((u) => u.rightTab);
  const setTab = useUiStore((u) => u.setRightTab);
  const collapsed = useUiStore((u) => u.rightCollapsed);
  // upgrades the player could buy right now, within what this site's building can take
  const affordable = useSim((st) => UPGRADES.filter((u) => (st.upgrades[u.id] ?? 0) < upgradeLimit(u, st.siteId) && st.progress.level >= u.requiresLevel && st.economy.cash >= upgradeCost(u, st.upgrades[u.id] ?? 0)).length);
  const staffIssues = useSim((st) => uncrewedForklifts(st).length);
  const clients = useSim((st) => ({ offers: st.contracts.offers.length, unhappy: Object.values(st.contracts.active).filter((c) => c.warnedAt >= 0).length }));

  const tabs: { id: RightTab; label: string; icon: typeof IconSparkles; badge?: number; alarm?: boolean }[] = [
    { id: 'overview', label: TAB_LABEL.overview, icon: IconLayoutDashboard },
    { id: 'contracts', label: TAB_LABEL.contracts, icon: IconHandshake, badge: clients.offers + clients.unhappy, alarm: clients.unhappy > 0 },
    { id: 'performance', label: TAB_LABEL.performance, icon: IconChartColumn },
    { id: 'upgrades', label: TAB_LABEL.upgrades, icon: IconSparkles, badge: affordable },
    { id: 'staff', label: TAB_LABEL.staff, icon: IconUsers, badge: staffIssues },
  ];

  if (collapsed) {
    return (
      <aside className={cx(s.panel, s.collapsed)} aria-label="Operations panel (collapsed)" data-hud="right">
        <IconButton icon={IconPanelRightOpen} label={sel ? 'Show details' : 'Expand panel'} active={!!sel} onClick={() => useUiStore.getState().setRightCollapsed(false)} />
        {tabs.map((t) => (
          <IconButton
            key={t.id}
            icon={t.icon}
            label={t.label}
            active={!sel && tab === t.id}
            badge={t.badge}
            onClick={() => useUiStore.getState().openTab(t.id)}
          />
        ))}
      </aside>
    );
  }

  return (
    <aside className={s.panel} aria-label="Operations panel" data-hud="right">
      {sel ? (
        <div className={s.bar}>
          <button type="button" className={s.back} onClick={() => useUiStore.getState().select(null)}>
            <IconChevronLeft size={15} /> {TAB_LABEL[tab]}
          </button>
          <span className={s.kind}>{KIND_LABEL[sel.kind]}</span>
          <IconButton icon={IconPanelRightClose} label="Collapse panel" size="sm" onClick={() => useUiStore.getState().setRightCollapsed(true)} />
        </div>
      ) : (
        <div className={s.bar}>
          <div className={s.tabs} role="tablist" aria-label="Operations views">
            {tabs.map((t) => (
              <button
                key={t.id}
                type="button"
                role="tab"
                aria-selected={tab === t.id}
                aria-label={t.badge ? `${t.label} (${t.badge})` : t.label}
                title={t.label}
                className={cx(s.tab, tab === t.id && s.tabOn)}
                onClick={() => setTab(t.id)}
              >
                <t.icon size={15} />
                <span className={s.tabLabel}>{t.label}</span>
                {t.badge ? <span className={cx(s.tabBadge, t.alarm && s.tabBadgeAlarm)}>{t.badge}</span> : null}
              </button>
            ))}
          </div>
          <IconButton icon={IconPanelRightClose} label="Collapse panel" size="sm" onClick={() => useUiStore.getState().setRightCollapsed(true)} />
        </div>
      )}
      <div className={s.body} key={sel ? `${sel.kind}:${sel.id}` : tab}>
        {sel ? <Detail sel={sel} /> : <TabBody tab={tab} />}
      </div>
    </aside>
  );
}
