import { useEffect, useRef } from 'react';
import { WorldRenderer } from '../../game/render/WorldRenderer';
import styles from './GameViewport.module.css';

export interface GameViewportProps {
  onReady?: (r: WorldRenderer) => void;
}

/** Mounts the imperative Three.js world renderer. */
export function GameViewport({ onReady }: GameViewportProps) {
  const ref = useRef<HTMLDivElement>(null);
  const readyRef = useRef(onReady);
  readyRef.current = onReady;
  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const r = new WorldRenderer(el);
    void r.init().then(() => readyRef.current?.(r));
    return () => r.dispose();
  }, []);
  return <div ref={ref} className={styles.viewport} />;
}
