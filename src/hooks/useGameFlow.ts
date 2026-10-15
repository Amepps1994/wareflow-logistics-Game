/**
 * Glue between player selection, the shipment tracker, the tutorial and audio:
 * - selecting a truck/pallet/shipment shows its shipment in the tracking panel
 * - the tutorial's arrival step completes when the arriving truck is selected (or its shipment, or one of its pallets)
 * - the camera is guided at the start of each tutorial step
 * - audio is unlocked on the first user gesture (browser autoplay rules)
 */
import { useEffect } from 'react';
import { useGameStore, runCommand } from '../stores/gameStore';
import { useUiStore } from '../stores/uiStore';
import { TUTORIAL_STEP, TUTORIAL_TRUCK, TUTORIAL_OUTBOUND_TRUCK } from '../game/systems/progressionSystem';
import { audio } from '../game/audio/audioService';

export function useGameFlow(): void {
  // selection → tracking panel
  useEffect(
    () =>
      useUiStore.subscribe((u, prev) => {
        if (u.selection === prev.selection || !u.selection) return;
        const sel = u.selection;
        const st = useGameStore.getState().sim.state;
        // following a selection does not pin a shipment under way: the tracker moves on once it is done. One already
        // done is what the player asked to see, so it stays; a pick made along with the selection (a notice, a search)
        // has tracked it already, and is kept as it is.
        const follow = (id: string) => {
          if (id === u.trackedShipment) return;
          const sh = st.shipments[id];
          u.trackShipment(id, !sh || sh.status === 'delivered' || sh.status === 'cancelled');
        };
        if (sel.kind === 'truck') {
          const t = st.trucks[sel.id];
          if (t && st.shipments[t.shipmentId]) follow(t.shipmentId);
        } else if (sel.kind === 'shipment') follow(sel.id);
        else if (sel.kind === 'pallet') {
          const p = st.pallets[sel.id];
          if (p?.shipmentId && st.shipments[p.shipmentId]) follow(p.shipmentId);
        } else if (sel.kind === 'dock') {
          const d = st.docks[sel.id];
          const t = d?.truckId ? st.trucks[d.truckId] : undefined;
          if (t && st.shipments[t.shipmentId]) follow(t.shipmentId);
        }
      }),
    [],
  );

  // tutorial: advance the arrival step on selection, guide the camera at each step
  useEffect(() => {
    let lastStep = -1;
    let lastSession = -1;
    const check = () => {
      const g = useGameStore.getState();
      const st = g.sim.state;
      const ui = useUiStore.getState();
      if (!g.started || !st.tutorial.active) {
        lastStep = -1;
        return;
      }
      if (g.session !== lastSession) {
        lastSession = g.session;
        lastStep = -1;
      }
      const truck = st.trucks[TUTORIAL_TRUCK];
      if (st.tutorial.step === TUTORIAL_STEP.arrival && truck) {
        // the truck itself, its shipment (the tracking panel's card, the Trucks table's link) or one of its pallets all count as finding it
        const sel = ui.selection;
        const found =
          !!sel &&
          (sel.id === TUTORIAL_TRUCK ||
            (sel.kind === 'shipment' && sel.id === truck.shipmentId) ||
            (sel.kind === 'pallet' && st.pallets[sel.id]?.shipmentId === truck.shipmentId));
        if (found || truck.assignedDock) runCommand('tutorialAdvance', TUTORIAL_STEP.dock);
      }
      const step = st.tutorial.step;
      if (step === lastStep) return;
      lastStep = step;
      if (step === TUTORIAL_STEP.arrival) {
        ui.requestCamera({ kind: 'focus', entity: { kind: 'truck', id: TUTORIAL_TRUCK } });
        // the step names the Trucks table, so that is the table on screen
        ui.setFleetTab('trucks');
        ui.setBottomCollapsed(false);
      }
      // the dock the truck was given (usually Dock 1, once TRK-2206 has left it), like the card's Show me
      else if (step === TUTORIAL_STEP.unload) ui.requestCamera({ kind: 'focus', entity: { kind: 'dock', id: truck?.assignedDock ?? 'D2' } });
      else if (step === TUTORIAL_STEP.load && st.trucks[TUTORIAL_OUTBOUND_TRUCK]) ui.requestCamera({ kind: 'focus', entity: { kind: 'truck', id: TUTORIAL_OUTBOUND_TRUCK } });
    };
    const unsubGame = useGameStore.subscribe(check);
    const unsubUi = useUiStore.subscribe((u, prev) => {
      if (u.selection !== prev.selection) check();
    });
    return () => {
      unsubGame();
      unsubUi();
    };
  }, []);

  // audio unlock on first gesture
  useEffect(() => {
    const unlock = () => {
      audio.unlock();
      window.removeEventListener('pointerdown', unlock);
      window.removeEventListener('keydown', unlock);
    };
    window.addEventListener('pointerdown', unlock);
    window.addEventListener('keydown', unlock);
    return () => {
      window.removeEventListener('pointerdown', unlock);
      window.removeEventListener('keydown', unlock);
    };
  }, []);
}
