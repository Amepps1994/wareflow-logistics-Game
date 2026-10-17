import { useEffect, useState } from 'react';
import { useUiStore } from '../../stores/uiStore';
import { getRenderer } from '../../game/render/WorldRenderer';
import s from './FpsMeter.module.css';

/** Frames per second, bottom centre (Settings → Show FPS), with the upscaler in use. */
export function FpsMeter() {
  const on = useUiStore((u) => u.settings.showFps);
  const [fps, setFps] = useState(0);
  const [idle, setIdle] = useState(false);
  const [upscale, setUpscale] = useState('');
  useEffect(() => {
    if (!on) return;
    const id = window.setInterval(() => {
      const r = getRenderer();
      setFps(Math.round(r?.fps ?? 0));
      setIdle(!!r?.idling);
      setUpscale(r?.upscaleLabel ?? '');
    }, 500);
    return () => window.clearInterval(id);
  }, [on]);
  if (!on) return null;
  // while nothing moves the game draws fewer frames to save power: say so, or 30 reads as a slowdown
  return (
    <div className={s.fps} aria-hidden>
      {fps ? `${fps} FPS${upscale ? ` · ${upscale}` : ''}${idle ? ' · idle' : ''}` : '… FPS'}
    </div>
  );
}
