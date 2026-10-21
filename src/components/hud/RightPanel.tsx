import type { EntityRef } from '../../types/game';
import { TAB_LABEL, useUiStore, type RightTab } from '../../stores/uiStore';
import { IconButton, cx } from '../ui/primitives';
import { IconChevronLeft, IconPanelRightClose, IconPanelRightOpen, IconLayoutDashboard, IconChartColumn, IconSparkles, IconUsers, IconHandshake, IconBoxes, IconX, IconCalendarClock, type IconComponent } from '../ui/icons';
import { OverviewPanel } from './panels/OverviewPanel';
import { PerformancePanel } from './panels/PerformancePanel';
import { UpgradesPanel } from './panels/UpgradesPanel';
import { StockPanel } from './panels/StockPanel';
import { TruckPanel } from './panels/TruckPanel';
import { ForkliftPanel } from './panels/ForkliftPanel';
import { DockPanel } from './panels/DockPanel';
import { PalletPanel, SlotPanel, StallPanel, ChargerPanel, GatePanel, ShipmentPanel } from './panels/MiscPanels';
import { TractorPanel } from './panels/TractorPanel';
import { StaffPanel } from './panels/StaffPanel';
import { PersonPanel } from './panels/PersonPanel';
import { ContractsPanel } from './panels/ContractsPanel';
import { SchedulePanel } from './panels/SchedulePanel';
import s from './RightPanel.module.css';

/** Each page's icon, as on its tab along the top of the screen (ui/NavTabs). */
const TAB_ICON: Record<RightTab, IconComponent> = {
  overview: IconLayoutDashboard,
  contracts: IconHandshake,
  stock: IconBoxes,
  staff: IconUsers,
  upgrades: IconSparkles,
  performance: IconChartColumn,
  schedule: IconCalendarClock,
};

function TabBody({ tab }: { tab: RightTab }) {
  switch (tab) {
    case 'contracts':
      return <ContractsPanel />;
    case 'stock':
      return <StockPanel />;
    case 'performance':
      return <PerformancePanel />;
    case 'upgrades':
      return <UpgradesPanel />;
    case 'staff':
      return <StaffPanel />;
    case 'schedule':
      return <SchedulePanel />;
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

/**
 * Contextual operations panel: the page of the tab open along the top of the
 * screen (overview, contracts, stock, staff, upgrades, performance), or the
 * selected object's details, with a way back to that page when one is open.
 * App hides the panel while neither is there.
 */
export function RightPanel() {
  const sel = useUiStore((u) => u.selection);
  const tab = useUiStore((u) => u.rightTab);
  const pageOpen = useUiStore((u) => u.pageOpen);
  const collapsed = useUiStore((u) => u.rightCollapsed);
  const label = TAB_LABEL[tab];
  const Icon = TAB_ICON[tab];
  const ui = useUiStore.getState;

  if (collapsed) {
    return (
      <aside className={`${s.panel} ${s.collapsed}`} aria-label="Operations panel (collapsed)" data-hud="right">
        <IconButton icon={IconPanelRightOpen} label={sel ? 'Show details' : `Show ${label}`} active={!!sel} onClick={() => ui().setRightCollapsed(false)} />
      </aside>
    );
  }

  return (
    <aside className={s.panel} aria-label="Operations panel" data-hud="right">
      {sel ? (
        <div className={s.bar}>
          {pageOpen ? (
            <button type="button" className={s.back} title={`Back to ${label} (Esc)`} onClick={() => ui().select(null)}>
              <IconChevronLeft size={15} /> {label}
            </button>
          ) : null}
          <span className={cx(s.kind, !pageOpen && s.kindAlone)}>{KIND_LABEL[sel.kind]}</span>
          <IconButton icon={IconPanelRightClose} label="Collapse panel" size="sm" onClick={() => ui().setRightCollapsed(true)} />
          {pageOpen ? null : <IconButton icon={IconX} label="Close (Esc)" size="sm" onClick={() => ui().select(null)} />}
        </div>
      ) : (
        <div className={s.bar}>
          <h2 className={s.heading}>
            <Icon size={17} />
            {label}
          </h2>
          <IconButton icon={IconX} label={`Close ${label} (Esc)`} size="sm" onClick={() => ui().closePage()} />
        </div>
      )}
      <div className={s.body} key={sel ? `${sel.kind}:${sel.id}` : tab}>
        {sel ? <Detail sel={sel} /> : <TabBody tab={tab} />}
      </div>
    </aside>
  );
}
