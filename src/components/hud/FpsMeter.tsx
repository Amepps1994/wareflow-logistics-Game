import { useEffect, useState } from 'react';
import { useUiStore } from '../../stores/uiStore';
import { getRenderer } from '../../game/render/WorldRenderer';
import s from './FpsMeter.module.css';

/** Frames per second, bottom centre (Settings → Show FPS). */
export function FpsMeter() {
  const on = useUiStore((u) => u.settings.showFps);
  const [fps, setFps] = useState(0);
  useEffect(() => {
    if (!on) return;
    const id = window.setInterval(() => setFps(Math.round(getRenderer()?.fps ?? 0)), 500);
    return () => window.clearInterval(id);
  }, [on]);
  if (!on) return null;
  return (
    <div className={s.fps} aria-hidden>
      {fps ? `${fps} FPS` : '… FPS'}
    </div>
  );
}
