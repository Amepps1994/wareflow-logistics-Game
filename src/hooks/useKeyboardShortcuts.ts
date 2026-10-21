/**
 * Global keyboard shortcuts and continuous camera panning (keys + optional
 * edge scrolling). Shortcuts are ignored while typing in a text field, while
 * a modal dialog is open (Settings, Help, Goals, Game over: only Escape and
 * the dialog's own key get through) or when another handler already consumed
 * the key (e.g. the context menu).
 *
 * Most shortcuts go by the character typed, so a letter works wherever the
 * layout puts it. Pan (W A S D) and rotate (Q E) go by where the key sits, so
 * the cluster stays together on any layout (Z Q S D and A E on a French
 * keyboard; Help and the tooltips show the layout's letters, see useKeyLabels),
 * except on a layout that puts a lettered shortcut there (Dvorak, Colemak):
 * those keep the letters W A S D and Q E. The top-row keys 1 to 4 set the
 * speed without Shift whatever they type (French & é " ', Czech + on the 1).
 * AltGr, which types [ and ] on most European layouts, is not taken for
 * Ctrl+Alt.
 */
import { useEffect } from 'react';
import type { EntityRef } from '../types/game';
import type { GameSpeed } from '../game/simulation/Simulation';
import { useGameStore } from '../stores/gameStore';
import { TAB_LABEL, shownPage, useUiStore } from '../stores/uiStore';
import { getRenderer } from '../game/render/WorldRenderer';
import { goToSite, jumpToIssue, pingTop } from '../components/hud/actions';
import { siteDef } from '../game/config/sites';
import { DEV_TOOLS } from '../game/devTools';
import { resolveShortcut } from '../game/config/keys';
import { noteKey, panByLetter } from './useKeyLabels';

const PAN_SPEED = 46; // world units per second at zoom 1
const EDGE = 10; // px

/** Game speed of the number keys. */
const SPEED_KEYS: Record<string, GameSpeed> = { 1: 1, 2: 2, 3: 4, 4: 8 };
const ARROWS = ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'];
/** The key bound by position that each letter names on a US keyboard, standing in when the browser does not say which key it was (some on-screen keyboards) and on a layout where pan goes by letter. */
const CODE_OF_LETTER: Record<string, string> = { w: 'KeyW', a: 'KeyA', s: 'KeyS', d: 'KeyD', q: 'KeyQ', e: 'KeyE' };

/** The physical key, by its name on a US keyboard (KeyW, Digit1...), or '' when it is not known. */
function codeOf(e: KeyboardEvent): string {
  if (e.code && e.code !== 'Unidentified') return e.code;
  return CODE_OF_LETTER[e.key.toLowerCase()] ?? '';
}

function isTyping(t: EventTarget | null): boolean {
  const el = t as HTMLElement | null;
  if (!el || !el.tagName) return false;
  const tag = el.tagName;
  return tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || el.isContentEditable;
}

/** A control that Space operates (a button or a button-like switch, radio or menu item). */
function isControl(t: EventTarget | null): boolean {
  const el = t as HTMLElement | null;
  return !!el?.matches?.('button, [role="switch"], [role="radio"], [role="menuitem"]');
}

/** Trucks on site and forklifts, in a stable order, for Tab cycling. */
function cycleList(): EntityRef[] {
  const st = useGameStore.getState().sim.state;
  const trucks = Object.values(st.trucks)
    .filter((t) => t.spawned && t.status !== 'inTransit' && t.status !== 'completed')
    .sort((a, b) => a.id.localeCompare(b.id))
    .map((t) => ({ kind: 'truck' as const, id: t.id }));
  const forklifts = Object.keys(st.forklifts)
    .sort()
    .map((id) => ({ kind: 'forklift' as const, id }));
  return [...trucks, ...forklifts];
}

const ROOF_NEXT = { auto: 'on', on: 'off', off: 'auto' } as const;
const LABEL_NEXT = { smart: 'all', all: 'off', off: 'smart' } as const;

/** Listen for the shortcuts and run the pan loop; returns the cleanup. */
export function installKeyboardShortcuts(): () => void {
  // the pan keys held down, each by the key itself (so one let go after Shift changed what it types still stops) with the way it pans
  const held = new Map<string, string>();
  const panning = (dir: string) => {
    for (const d of held.values()) if (d === dir) return true;
    return false;
  };
  const pointer = { x: -1, y: -1, overWorld: false };
  // focus reached its control by Tab (not by a click): Space then operates the control rather than pausing.
  // Tracked here because Chromium counts any key press as keyboard focus, so :focus-visible cannot tell the two apart.
  let tabbed = false;
  let lastF = 0;
  let raf = 0;
  let last = performance.now();

  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key === 'Tab') tabbed = true;
    // Chromium on Windows reports AltGr as Ctrl+Alt; it types characters, so it is not a browser or system shortcut
    const altGr = e.getModifierState('AltGraph');
    if (e.defaultPrevented || e.metaKey || ((e.ctrlKey || e.altKey) && !altGr)) return;
    // where the browser cannot tell the layout, a press shows whether it puts a lettered shortcut on a pan or rotate key
    if (!altGr) noteKey(e.code, e.key);
    if (isTyping(e.target)) return;
    const game = useGameStore.getState();
    const ui = useUiStore.getState();
    if (!game.started) return;
    const key = e.key;
    // the character typed, as the switch below knows it: a shortcut moved to another key (Settings → Controls) arrives
    // as its default character, and its default key is then inert (config/keys.ts)
    const lower = key.length === 1 ? resolveShortcut(key.toLowerCase(), ui.settings.keybinds) : key;
    const code = codeOf(e);

    // a modal dialog keeps the keys to itself (it handles Escape); only its own toggle key reaches through
    if (key !== 'Escape' && document.querySelector('[aria-modal="true"]')) {
      const own = (ui.overlay === 'help' && (lower === 'h' || lower === '?')) || (ui.overlay === 'goals' && lower === 'g');
      if (!own) return;
    }

    // continuous pan: the arrows here (the number pad's too, with Num Lock off), W A S D below
    if (ARROWS.includes(key)) {
      held.set(code || key, key);
      e.preventDefault();
      return;
    }
    // the top-row 1 to 4 without Shift set the speed whatever they type (French & é " ', Czech and Slovak + on the 1).
    // Not the number pad: it types digits on every layout, and with Num Lock off its 2 and 4 are arrows.
    if (!e.shiftKey && !altGr && /^Digit[1-4]$/.test(code)) {
      game.setSpeed(SPEED_KEYS[code.slice(5)]!);
      return;
    }
    const speed = SPEED_KEYS[key];
    if (speed) {
      game.setSpeed(speed);
      return;
    }

    switch (lower) {
      case ' ': {
        // Space on a control the keyboard focused, or on one in a dialog, presses it; after a mouse click it still pauses
        const t = e.target as HTMLElement | null;
        if (isControl(t) && (tabbed || t?.closest?.('[role="dialog"]'))) return;
        e.preventDefault();
        game.togglePause();
        return;
      }
      case 'f': {
        const sel = ui.selection;
        if (!sel) return;
        const now = performance.now();
        const canFollow = sel.kind === 'truck' || sel.kind === 'forklift';
        if (ui.following) {
          ui.setFollowing(false);
        } else if (canFollow && now - lastF < 900) {
          ui.setFollowing(true);
          ui.requestCamera({ kind: 'focus', entity: sel, follow: true });
        } else {
          ui.requestCamera({ kind: 'focus', entity: sel });
        }
        lastF = now;
        return;
      }
      case 'Escape':
        if (ui.contextMenu) ui.openContextMenu(null);
        else if (ui.overlay !== 'none') ui.setOverlay('none');
        else if (ui.following) ui.setFollowing(false);
        else if (ui.selection) ui.select(null);
        else if (ui.pageOpen) ui.closePage();
        return;
      case 'Tab': {
        // Tab cycles units only while the world (not a UI control) has focus.
        const active = document.activeElement as HTMLElement | null;
        const worldFocused = !active || active === document.body || active.classList.contains('wf-canvas');
        if (!worldFocused) return;
        e.preventDefault();
        const list = cycleList();
        if (!list.length) return;
        const sel = ui.selection;
        const idx = sel ? list.findIndex((r) => r.kind === sel.kind && r.id === sel.id) : -1;
        const next = list[(idx + (e.shiftKey ? -1 : 1) + list.length) % list.length]!;
        ui.select(next);
        ui.requestCamera({ kind: 'focus', entity: next });
        return;
      }
      case 'n':
        jumpToIssue(e.shiftKey ? -1 : 1);
        return;
      case 'g':
        ui.setOverlay(ui.overlay === 'goals' ? 'none' : 'goals');
        return;
      case 'b':
        // the Dock schedule, or closed again when it is the page on screen
        if (shownPage(ui) === 'schedule') ui.closePage();
        else ui.openTab('schedule');
        return;
      case 'v': {
        // close the open page, or bring back the last one
        const closing = ui.pageOpen;
        ui.togglePage();
        // a frame later, once useHudLayout has re-measured the uncovered area the ping is centred in
        if (closing) requestAnimationFrame(() => pingTop(`${TAB_LABEL[ui.rightTab]} closed · V opens it again`));
        return;
      }
      case '[':
      case ']': {
        // previous / next open site, in network order
        const order = game.network.order();
        if (order.length < 2) {
          pingTop(`Only ${siteDef(game.network.activeId).short} is open. More sites open from the site menu.`);
          return;
        }
        const i = order.indexOf(game.network.activeId);
        const id = order[(i + (key === ']' ? 1 : -1) + order.length) % order.length]!;
        goToSite(id);
        pingTop(`${siteDef(id).code} · ${siteDef(id).name}`);
        return;
      }
      case 'r':
        ui.setFollowing(false);
        ui.requestCamera({ kind: 'reset' });
        return;
      case 'o':
        ui.setFollowing(false);
        ui.requestCamera({ kind: 'overview' });
        return;
      case 'i':
        ui.setFollowing(false);
        ui.requestCamera({ kind: 'operations' });
        return;
      case '+':
      case '=':
        ui.requestCamera({ kind: 'zoom', factor: 1.3 });
        return;
      case '-':
      case '_':
        ui.requestCamera({ kind: 'zoom', factor: 1 / 1.3 });
        return;
      case 'c':
        ui.updateSettings({ cutaway: ROOF_NEXT[ui.settings.cutaway] });
        return;
      case 'l':
        ui.updateSettings({ labels: LABEL_NEXT[ui.settings.labels] });
        return;
      case '/':
        e.preventDefault();
        window.dispatchEvent(new Event('wf:focus-search'));
        return;
      case 'h':
      case '?':
        ui.setOverlay(ui.overlay === 'help' ? 'none' : 'help');
        return;
      case '`':
        if (DEV_TOOLS && (import.meta.env.DEV || ui.settings.devTools)) ui.toggleDebug();
        return;
      default:
    }

    // no shortcut on the character: the keys bound by where they sit, or by their letters where the layout put a shortcut
    // on one of them (see panByLetter). With AltGr the character was the point.
    if (altGr) return;
    const bound = panByLetter() ? (CODE_OF_LETTER[lower] ?? '') : code;
    switch (bound) {
      case 'KeyW':
      case 'KeyA':
      case 'KeyS':
      case 'KeyD':
        held.set(code, bound);
        return;
      case 'KeyQ':
        ui.requestCamera({ kind: 'rotate', dir: -1 });
        return;
      case 'KeyE':
        ui.requestCamera({ kind: 'rotate', dir: 1 });
        return;
      default: {
        // with Shift, a top-row 1 to 4 that types neither a digit nor a shortcut (US ! @ # $) still sets the speed
        const bySlot = code.startsWith('Digit') ? SPEED_KEYS[code.slice(5)] : undefined;
        if (bySlot) game.setSpeed(bySlot);
      }
    }
  };

  const onKeyUp = (e: KeyboardEvent) => {
    held.delete(codeOf(e) || e.key);
  };
  const onBlur = () => held.clear();
  const onPointerDown = () => {
    tabbed = false;
  };
  const onMove = (e: PointerEvent) => {
    pointer.x = e.clientX;
    pointer.y = e.clientY;
    const t = e.target as HTMLElement | null;
    // the top bar sits flush with the window edge, so the outer band over it counts as world (its controls sit lower)
    pointer.overWorld = !!t?.classList?.contains('wf-canvas') || (e.clientY <= EDGE && !!t?.closest?.('[data-hud="top"]'));
  };
  const onLeave = () => {
    pointer.overWorld = false;
  };

  const loop = (now: number) => {
    raf = requestAnimationFrame(loop);
    const dt = Math.min(0.05, (now - last) / 1000);
    last = now;
    let dx = 0;
    let dz = 0;
    if (panning('KeyA') || panning('ArrowLeft')) dx -= 1;
    if (panning('KeyD') || panning('ArrowRight')) dx += 1;
    if (panning('KeyW') || panning('ArrowUp')) dz += 1;
    if (panning('KeyS') || panning('ArrowDown')) dz -= 1;
    const ui = useUiStore.getState();
    if (ui.settings.edgePan && pointer.overWorld && useGameStore.getState().started) {
      if (pointer.x <= EDGE) dx -= 1;
      else if (pointer.x >= window.innerWidth - EDGE) dx += 1;
      if (pointer.y <= EDGE) dz += 1;
      else if (pointer.y >= window.innerHeight - EDGE) dz -= 1;
    }
    if (!dx && !dz) return;
    const r = getRenderer();
    if (!r) return;
    if (ui.following) ui.setFollowing(false);
    const len = Math.hypot(dx, dz);
    r.rig.panBy((dx / len) * PAN_SPEED * dt, (dz / len) * PAN_SPEED * dt);
  };
  raf = requestAnimationFrame(loop);

  window.addEventListener('keydown', onKeyDown);
  window.addEventListener('keyup', onKeyUp);
  window.addEventListener('blur', onBlur);
  window.addEventListener('pointerdown', onPointerDown, { capture: true, passive: true });
  window.addEventListener('pointermove', onMove, { passive: true });
  document.addEventListener('pointerleave', onLeave);
  return () => {
    cancelAnimationFrame(raf);
    window.removeEventListener('keydown', onKeyDown);
    window.removeEventListener('keyup', onKeyUp);
    window.removeEventListener('blur', onBlur);
    window.removeEventListener('pointerdown', onPointerDown, { capture: true });
    window.removeEventListener('pointermove', onMove);
    document.removeEventListener('pointerleave', onLeave);
  };
}

export function useKeyboardShortcuts(): void {
  useEffect(() => installKeyboardShortcuts(), []);
}
