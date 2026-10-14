import { useEffect, useRef, useState, type MouseEvent } from 'react';
import { useUiStore } from '../../stores/uiStore';
import { useGameStore } from '../../stores/gameStore';
import { useSim } from '../../hooks/useSim';
import type { CommandResult } from '../../game/simulation/commands';
import type { GameSpeed } from '../../game/simulation/Simulation';
import { Button, Segmented } from '../ui/primitives';
import { IconBug, IconX } from '../ui/icons';
import s from './DebugPanel.module.css';

/**
 * Developer panel (dev builds, or Settings → Developer tools in a build started with them: see game/devTools.ts).
 * Toggle with the ` key. Its commands mark the career (commands/debug.ts).
 */
export function DebugPanel() {
  const open = useUiStore((u) => u.debugOpen);
  const speed = useGameStore((g) => g.speed);
  const stats = useSim((st) => {
    const tasks = Object.values(st.tasks);
    return {
      tick: st.tick,
      time: Math.round(st.time),
      trucks: Object.values(st.trucks).filter((t) => t.spawned).length,
      booked: Object.values(st.trucks).filter((t) => !t.spawned).length,
      forklifts: Object.keys(st.forklifts).length,
      pallets: Object.keys(st.pallets).length,
      pending: tasks.filter((t) => t.status === 'pending').length,
      active: tasks.filter((t) => t.status === 'active').length,
      shipments: Object.keys(st.shipments).length,
      locks: Object.keys(st.locks).length,
      xp: st.progress.xp,
      rep: Math.round(st.reputation),
      nextEvent: Math.max(0, Math.round(st.scheduler.nextEventAt - st.time)),
    };
  });
  const fps = useFps(open);
  const [last, setLast] = useState<CommandResult | null>(null);
  if (!open) return null;
  const run = (fn: () => CommandResult) => (e: MouseEvent) => {
    const r = fn();
    setLast(r);
    useUiStore.getState().showPing(e.clientX, e.clientY, r.message, r.ok);
  };
  const dbg = () => useGameStore.getState().commands.debug;
  const bump = () => useGameStore.getState().bump();
  return (
    <aside className={s.panel} aria-label="Debug tools">
      <header className={s.head}>
        <IconBug size={15} />
        <strong>Debug tools</strong>
        <span className={s.fps}>{fps} fps</span>
        <button type="button" className={s.close} aria-label="Close debug tools" onClick={() => useUiStore.getState().toggleDebug()}>
          <IconX size={14} />
        </button>
      </header>
      <div className={s.grid}>
        <Button size="sm" onClick={run(() => withBump(() => dbg().spawnTruck('inbound'), bump))}>
          Spawn inbound
        </Button>
        <Button size="sm" onClick={run(() => withBump(() => dbg().spawnTruck('outbound'), bump))}>
          Spawn outbound
        </Button>
        <Button size="sm" onClick={run(() => withBump(() => dbg().spawnShipment(), bump))}>
          Spawn shipment
        </Button>
        <Button size="sm" onClick={run(() => withBump(() => dbg().addCash(10000), bump))}>
          Add $10,000
        </Button>
        <Button size="sm" onClick={run(() => withBump(() => dbg().completeCurrentTask(useUiStore.getState().selection?.kind === 'forklift' ? useUiStore.getState().selection!.id : undefined), bump))}>
          Complete task
        </Button>
        <Button size="sm" onClick={run(() => withBump(() => dbg().refillBatteries(), bump))}>
          Refill batteries
        </Button>
        <Button size="sm" onClick={run(() => withBump(() => dbg().clearTruckQueue(), bump))}>
          Clear truck queue
        </Button>
        <Button size="sm" onClick={run(() => withBump(() => dbg().levelUp(), bump))}>
          Level up
        </Button>
        <Button size="sm" onClick={run(() => withBump(() => dbg().contractOffer(), bump))}>
          Contract offer
        </Button>
      </div>
      <div className={s.row}>
        <span>Game speed</span>
        <Segmented
          label="Game speed"
          size="sm"
          value={String(speed) as `${GameSpeed}`}
          onChange={(v) => useGameStore.getState().setSpeed(Number(v) as GameSpeed)}
          options={[
            { value: '0', label: '0×' },
            { value: '1', label: '1×' },
            { value: '2', label: '2×' },
            { value: '4', label: '4×' },
            { value: '8', label: '8×' },
          ]}
        />
      </div>
      <dl className={s.stats}>
        <div>
          <dt>tick</dt>
          <dd>{stats.tick}</dd>
        </div>
        <div>
          <dt>sim s</dt>
          <dd>{stats.time}</dd>
        </div>
        <div>
          <dt>trucks</dt>
          <dd>
            {stats.trucks} + {stats.booked} booked
          </dd>
        </div>
        <div>
          <dt>forklifts</dt>
          <dd>{stats.forklifts}</dd>
        </div>
        <div>
          <dt>pallets</dt>
          <dd>{stats.pallets}</dd>
        </div>
        <div>
          <dt>tasks</dt>
          <dd>
            {stats.active} active · {stats.pending} pending
          </dd>
        </div>
        <div>
          <dt>shipments</dt>
          <dd>{stats.shipments}</dd>
        </div>
        <div>
          <dt>zone locks</dt>
          <dd>{stats.locks}</dd>
        </div>
        <div>
          <dt>xp / rep</dt>
          <dd>
            {stats.xp} / {stats.rep}
          </dd>
        </div>
        <div>
          <dt>next event</dt>
          <dd>{stats.nextEvent}s</dd>
        </div>
      </dl>
      {last ? <p className={last.ok ? s.ok : s.fail}>{last.message}</p> : null}
      <p className={s.foot}>
        Console (dev builds): <code>__wf.game.getState().commands</code>
      </p>
    </aside>
  );
}

function withBump(fn: () => CommandResult, bump: () => void): CommandResult {
  const r = fn();
  bump();
  return r;
}

function useFps(active: boolean): number {
  const [fps, setFps] = useState(0);
  const frames = useRef(0);
  useEffect(() => {
    if (!active) return;
    let raf = 0;
    let last = performance.now();
    const loop = (t: number) => {
      frames.current++;
      if (t - last >= 1000) {
        setFps(Math.round((frames.current * 1000) / (t - last)));
        frames.current = 0;
        last = t;
      }
      raf = requestAnimationFrame(loop);
    };
    raf = requestAnimationFrame(loop);
    return () => cancelAnimationFrame(raf);
  }, [active]);
  return fps;
}

