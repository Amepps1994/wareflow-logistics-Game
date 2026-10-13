import { useEffect, useRef, useState } from 'react';
import { WorldRenderer } from '../../game/render/WorldRenderer';
import { useUiStore } from '../../stores/uiStore';
import styles from './GameViewport.module.css';

export interface GameViewportProps {
  onReady?: (r: WorldRenderer) => void;
}

/** Mounts the imperative Three.js world renderer, and mounts it again if the graphics driver resets under it. */
export function GameViewport({ onReady }: GameViewportProps) {
  const ref = useRef<HTMLDivElement>(null);
  const readyRef = useRef(onReady);
  readyRef.current = onReady;
  const [generation, setGeneration] = useState(0);
  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    // the renderer starts asynchronously (backend.ts); unmounted before then, it is thrown away once made
    let r: WorldRenderer | null = null;
    let gone = false;
    void WorldRenderer.create(el).then(async (made) => {
      if (gone) return made.dispose();
      r = made;
      made.onLost = () => {
        useUiStore.getState().pushToast({ severity: 'info', title: 'The graphics driver restarted', body: 'The warehouse view has been rebuilt. Your game carried on.' });
        setGeneration((g) => g + 1);
      };
      await made.init();
      if (!gone) readyRef.current?.(made);
    });
    return () => {
      gone = true;
      r?.dispose();
    };
  }, [generation]);
  return <div ref={ref} className={styles.viewport} />;
}
