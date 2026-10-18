import { useEffect, useRef, useState } from 'react';
import { useUiStore } from '../../stores/uiStore';
import { useGameStore } from '../../stores/gameStore';
import { useNetwork, useSim } from '../../hooks/useSim';
import { useFocusTrap } from '../../hooks/useFocusTrap';
import { labelsByPosition, refreshKeyLabels, useKeyLabels, type KeyLabels } from '../../hooks/useKeyLabels';
import { boundKey, keyCap, type Keybinds, type ShortcutAction } from '../../game/config/keys';
import { fmtMoney } from '../../utils/format';
import { desktop } from '../../game/desktop';
import { activeSaveSlot, type SlotClaim } from '../../game/save/saveSystem';
import { SAVE } from '../../game/config/balance';
import { backToCareer, slotForNewCareer, startCareer } from './startCareer';
import { Button, Kbd } from '../ui/primitives';
import { IconX, IconMouse, IconKeyboard, IconTarget, IconCircleAlert, IconHand, IconTriangleAlert } from '../ui/icons';
import s from './Overlays.module.css';

const MOUSE: [string, string][] = [
  ['Left click', 'Select a truck, forklift, pallet, dock, slot or the warehouse'],
  ['Right click', 'Give the selected unit an order (or open an object’s actions)'],
  ['Drag', 'Pan the camera'],
  ['Middle drag', 'Rotate freely (snaps to 90° on release)'],
  ['Wheel', 'Zoom towards the pointer'],
  ['Double click', 'Focus the camera on an object'],
];

const TOUCH: [string, string][] = [
  ['Tap', 'Select'],
  ['One-finger drag', 'Pan'],
  ['Pinch', 'Zoom around the fingers'],
  ['Two-finger twist', 'Rotate (snaps to 90° when you let go)'],
  ['Two-finger drag', 'Pan'],
  ['Long press (½ s)', 'Orders menu at that point, like a right-click'],
  ['Double tap', 'Focus the camera on an object'],
];

const hasTouch = () => typeof window !== 'undefined' && ('ontouchstart' in window || (navigator.maxTouchPoints ?? 0) > 0);

/**
 * The keyboard list; pan and rotate show their keys as the player's layout prints them (see useKeyLabels),
 * and say they go by position where the browser cannot tell the layout and the letters are US ones (byPosition).
 */
const keyList = (k: KeyLabels, byPosition: boolean, kb: Keybinds): [string[], string][] => {
  // the lettered shortcuts as the player has bound them (Settings → Controls)
  const key = (id: ShortcutAction) => keyCap(boundKey(id, kb));
  return [
    [['Space'], 'Pause / resume'],
    [['1', '2', '3', '4'], 'Speed: key 1 is 1×, 2 is 2×, 3 is 4×, 4 is 8× (4× and 8× slow to 2× for decisions)'],
    [[key('focus')], 'Focus selected (press twice to follow)'],
    [['Esc'], 'Close a menu, deselect, then close the open page'],
    [['Tab'], 'Cycle trucks and forklifts (Shift+Tab back)'],
    [[key('nextIssue')], `Next thing that needs attention (Shift+${key('nextIssue')} back)`],
    [['[', ']'], 'Previous / next site'],
    [[key('goals')], 'Goals and achievements'],
    [[key('page')], 'Close the open page, or open the last one again'],
    [[k.KeyW, k.KeyA, k.KeyS, k.KeyD], byPosition ? 'Pan, by key position: Z Q S D on a French keyboard (arrow keys too)' : 'Pan (arrow keys too)'],
    [[k.KeyQ, k.KeyE], byPosition ? 'Rotate 90°, by key position: A and E on a French keyboard' : 'Rotate 90°'],
    [['+', '−'], 'Zoom'],
    [[key('reset')], 'Reset camera'],
    [[key('overview')], 'Whole-site view'],
    [[key('roof')], 'Roof: auto / open / closed'],
    [[key('labels')], 'Labels: smart / all / off'],
    [[key('search')], 'Search'],
    [[key('help')], 'This help (the keys can be changed in Settings → Controls)'],
  ];
};

/** Window keys of the desktop app (desktop/main.mjs). */
const DESKTOP_KEYS: [string[], string][] = [
  [['F11'], 'Fullscreen (Alt+Enter too)'],
  [['Ctrl', '+', '−'], 'Window zoom (Ctrl 0 resets)'],
];

const ORDERS: [string, string][] = [
  ['Truck selected', 'Right-click a dock to assign it, a staging bay to park, the gate to depart'],
  ['Forklift selected', 'Right-click a pallet to pick it up, a rack slot to store, a dock to deliver, the floor to drive there (it gives way to traffic, and goes back to automatic work if it would have to move far)'],
  ['Pallet selected', 'Use “Pick up with FL-xx” to send the nearest free forklift'],
];

function TouchList() {
  return (
    <>
      <h3>
        <IconHand size={15} /> Touch
      </h3>
      <dl className={s.list}>
        {TOUCH.map(([k, v]) => (
          <div key={k}>
            <dt>{k}</dt>
            <dd>{v}</dd>
          </div>
        ))}
      </dl>
    </>
  );
}

/** Controls reference. */
export function HelpOverlay() {
  const open = useUiStore((u) => u.overlay === 'help');
  // the guided shift on the site on screen: running, or over (done, skipped, or never taken on a quick start)
  const tutorialActive = useSim((st) => st.tutorial.active);
  const keys = useKeyLabels();
  const binds = useUiStore((u) => u.settings.keybinds);
  const ref = useRef<HTMLDivElement>(null);
  useFocusTrap(ref, open);
  // the layout may have been switched since the game started
  useEffect(() => {
    if (open) void refreshKeyLabels();
  }, [open]);
  if (!open) return null;
  const close = () => useUiStore.getState().setOverlay('none');
  const touchFirst = hasTouch();
  return (
    <div className={s.backdrop} onPointerDown={(e) => e.target === e.currentTarget && close()}>
      <div ref={ref} className={s.dialog} role="dialog" aria-modal="true" aria-labelledby="wf-help-title" tabIndex={-1}
        onKeyDown={(e) => {
          if (e.key === 'Escape') {
            e.preventDefault();
            close();
          }
        }}
      >
        <header className={s.head}>
          <h2 id="wf-help-title">Controls</h2>
          <button type="button" className={s.close} aria-label="Close help" onClick={close}>
            <IconX size={16} />
          </button>
        </header>
        <div className={s.cols}>
          <section>
            {touchFirst ? <TouchList /> : null}
            <h3>
              <IconMouse size={15} /> Mouse
            </h3>
            <dl className={s.list}>
              {MOUSE.map(([k, v]) => (
                <div key={k}>
                  <dt>{k}</dt>
                  <dd>{v}</dd>
                </div>
              ))}
            </dl>
            {touchFirst ? null : <TouchList />}
            <h3>
              <IconTarget size={15} /> Orders
            </h3>
            <dl className={s.list}>
              {ORDERS.map(([k, v]) => (
                <div key={k}>
                  <dt>{k}</dt>
                  <dd>{v}</dd>
                </div>
              ))}
            </dl>
          </section>
          <section>
            <h3>
              <IconKeyboard size={15} /> Keyboard
            </h3>
            <dl className={s.list}>
              {[...keyList(keys, labelsByPosition(), binds), ...(desktop ? DESKTOP_KEYS : [])].map(([k, v]) => (
                <div key={v}>
                  <dt>
                    {k.map((x) => (
                      <Kbd key={x}>{x}</Kbd>
                    ))}
                  </dt>
                  <dd>{v}</dd>
                </div>
              ))}
            </dl>
            <p className={s.tip}>
              {tutorialActive
                ? 'The guided shift is running: its card sits on the left and walks you through each part of the game; Skip ends it.'
                : 'Replay the guided shift from the account menu (top right) or with New game on the main menu.'}
            </p>
          </section>
        </div>
        <p className={s.tip}>
          Goal: keep shipments on time and the cash flowing. The tabs along the top open each part of the business: Overview, Contracts, Stock, Staff,
          Upgrades and Performance; click the tab again, or press Esc, to close it. The work comes from the clients you sign in the Contracts tab:
          check the rush-hour workload before you accept, and keep each client’s on-time share above what they agreed or they walk away. Late
          orders cost penalties and reputation, and a full warehouse stops inbound unloading. You start in a small unit that only takes vans: with the level and reputation for it, grow it (Upgrades → Warehouse size) into a
          warehouse for lorries, then a distribution centre for artics, and the bigger contracts follow.
        </p>
      </div>
    </div>
  );
}

/** Shown when the company runs out of credit. */
export function GameOverOverlay() {
  const over = useSim((st) => st.gameOver);
  const stats = useSim((st) => ({ day: st.day, shipments: st.progress.shipmentsCompleted, level: st.progress.level }));
  // the company's revenue: every site, like the shipment count (cash and progress are shared, revenue is kept per site)
  const revenue = useNetwork((n) => Math.round(n.states.reduce((a, st) => a + st.economy.revenueTotal, 0)));
  // every slot holds a career: Start over asks before it replaces this one
  const [confirmReplace, setConfirmReplace] = useState(false);
  // a practice run has no slot of its own (the active one is the career it came from): it goes back to that career instead
  const practice = useGameStore((g) => g.practice);
  const ref = useRef<HTMLDivElement>(null);
  useFocusTrap(ref, over, { initial: 'first' });
  if (!over) return null;
  // the bankrupt career keeps its last playable save: a new game takes a free slot, like New game on the title screen
  const startOver = () => {
    const slot = slotForNewCareer();
    if (slot === null) setConfirmReplace(true);
    else startCareer(false, slot);
  };
  const replace = () => {
    setConfirmReplace(false);
    startCareer(false, activeSaveSlot());
  };
  const mainMenu = () => {
    setConfirmReplace(false);
    useGameStore.getState().setStarted(false);
  };
  return (
    <div className={s.backdrop}>
      <div ref={ref} className={s.dialog} role="alertdialog" aria-modal="true" aria-labelledby="wf-over-title" tabIndex={-1} style={{ width: 'min(440px, 100%)' }}>
        <header className={s.head}>
          <h2 id="wf-over-title" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <IconCircleAlert size={20} style={{ color: 'var(--red-500)' }} /> Operations suspended
          </h2>
        </header>
        <p className={s.tip} style={{ marginTop: 0 }}>
          WareFlow ran past its credit line and the bank has frozen the account. You kept the doors open for {stats.day} day{stats.day === 1 ? '' : 's'}, completed{' '}
          {stats.shipments} shipments and earned {fmtMoney(revenue)} in revenue.
        </p>
        {confirmReplace ? (
          <p className={s.tip} role="alert">
            All {SAVE.slots} save slots are in use. Starting over here replaces this career in slot {activeSaveSlot()}; to replace another one, go to the main menu.
          </p>
        ) : null}
        <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', marginTop: 16 }}>
          <Button variant="secondary" onClick={mainMenu}>
            Main menu
          </Button>
          {practice ? (
            <Button variant="primary" onClick={backToCareer}>
              Back to my career
            </Button>
          ) : confirmReplace ? (
            <>
              <Button variant="ghost" onClick={() => setConfirmReplace(false)}>
                Keep it
              </Button>
              <Button variant="danger" onClick={replace}>
                Replace and start over
              </Button>
            </>
          ) : (
            <Button variant="primary" onClick={startOver}>
              Start over
            </Button>
          )}
        </div>
      </div>
    </div>
  );
}

/** What another tab did with the career this one plays, in the banner below. */
const TAKEN_ELSEWHERE: Record<SlotClaim, string> = {
  opened: 'This career was opened in another tab.',
  replaced: 'Another tab replaced this career with a new game or an imported save.',
  deleted: 'This career was deleted in another tab.',
};

/** The narrowest the banner sits between the side panels; a narrower window has it across the whole width. */
const BANNER_MIN_WIDTH = 280;

/** How much further in than the operations panel the camera toolbar and the docks table reach (RightColumn.module.css), plus a gap. */
const BANNER_RIGHT_CLEAR = 64;

/**
 * Shown once the player has opened this career in another browser tab (that tab saves it now), or replaced or
 * deleted it there: this one has stopped saving and paused (useAutosave). For a career opened elsewhere, the
 * main menu's Continue takes it back here. It sits just above the tracking panel, between the left column's
 * cards and the camera toolbar (useHudLayout's insets), so they and the KPI cards stay readable.
 */
export function OpenElsewhereBanner() {
  const why = useGameStore((g) => g.openElsewhere);
  const insets = useUiStore((u) => u.insets);
  // read on resize as well: the insets stay the same while a narrowing window leaves the banner less room
  const [width, setWidth] = useState(() => window.innerWidth);
  useEffect(() => {
    const onResize = () => setWidth(window.innerWidth);
    window.addEventListener('resize', onResize);
    return () => window.removeEventListener('resize', onResize);
  }, []);
  if (!why) return null;
  const right = insets.right + BANNER_RIGHT_CLEAR;
  const between = width - insets.left - 8 - right >= BANNER_MIN_WIDTH;
  return (
    <div className={s.banner} style={between ? { left: insets.left + 8, right } : undefined} role="alert" data-open-elsewhere={why}>
      <IconTriangleAlert size={16} />
      <span>{TAKEN_ELSEWHERE[why]} Progress here is no longer saved.</span>
      <Button
        size="sm"
        variant="primary"
        onClick={() => {
          useUiStore.getState().setOverlay('none');
          useGameStore.getState().setStarted(false);
        }}
      >
        Main menu
      </Button>
    </div>
  );
}
