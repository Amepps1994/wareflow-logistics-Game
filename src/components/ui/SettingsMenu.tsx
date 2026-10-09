import { useState } from 'react';
import { useUiStore } from '../../stores/uiStore';
import { useGameStore, runCommand } from '../../stores/gameStore';
import { useSim } from '../../hooks/useSim';
import { deleteSave } from '../../game/save/saveSystem';
import { SOUND_CREDITS } from '../../game/audio/credits';
import type { TaskPolicy } from '../../types/game';
import { Field, Segmented, Toggle, Button } from './primitives';
import { IconRotateCcw } from './icons';
import s from './SettingsMenu.module.css';

/** Settings popover: view, sound, operations policy and developer options. */
export function SettingsMenu() {
  const settings = useUiStore((u) => u.settings);
  const update = useUiStore((u) => u.updateSettings);
  const sim = useSim((st) => ({ autopilot: st.settings.autopilot, policy: st.settings.taskPolicy, charge: st.settings.chargeThreshold, tutorial: st.tutorial.active }));
  const [confirmReset, setConfirmReset] = useState(false);

  return (
    <div className={s.menu}>
      <h2 className={s.title}>Settings</h2>

      <section className={s.group} aria-label="View">
        <h3>View</h3>
        <Field label="World labels" hint="Smart shows trucks at docks and anything that needs attention.">
          <Segmented
            label="World labels"
            size="sm"
            value={settings.labels}
            onChange={(labels) => update({ labels })}
            options={[
              { value: 'smart', label: 'Smart' },
              { value: 'all', label: 'All' },
              { value: 'off', label: 'Off' },
            ]}
          />
        </Field>
        <Field label="Warehouse roof" hint="Auto opens the roof when you zoom in or select something inside.">
          <Segmented
            label="Warehouse roof"
            size="sm"
            value={settings.cutaway}
            onChange={(cutaway) => update({ cutaway })}
            options={[
              { value: 'auto', label: 'Auto' },
              { value: 'on', label: 'Open' },
              { value: 'off', label: 'Closed' },
            ]}
          />
        </Field>
        <Field label="Edge scrolling" hint="Pan when the pointer touches the screen edge.">
          <Toggle label="Edge scrolling" checked={settings.edgePan} onChange={(edgePan) => update({ edgePan })} />
        </Field>
        <Field label="Reduced motion" hint="Calmer camera and fewer UI animations.">
          <Toggle label="Reduced motion" checked={settings.reducedMotion} onChange={(reducedMotion) => update({ reducedMotion })} />
        </Field>
      </section>

      <section className={s.group} aria-label="Sound">
        <h3>Sound</h3>
        <Field label="Sound effects">
          <Toggle label="Sound effects" checked={settings.sound} onChange={(sound) => update({ sound })} />
        </Field>
        <Field label="Volume">
          <input
            className={s.range}
            type="range"
            min={0}
            max={1}
            step={0.05}
            value={settings.volume}
            disabled={!settings.sound}
            aria-label="Volume"
            onChange={(e) => update({ volume: Number(e.target.value) })}
          />
        </Field>
        <Field label="Ambience" hint="Truck engines, forklift motors and the yard in the background.">
          <Toggle label="Ambience" checked={settings.ambience} disabled={!settings.sound} onChange={(ambience) => update({ ambience })} />
        </Field>
        <SoundCredits />
      </section>

      <section className={s.group} aria-label="Operations">
        <h3>Operations</h3>
        <Field label="Yard autopilot" hint={sim.tutorial ? 'Turns on when the tutorial ends.' : 'Assigns free docks to waiting trucks. Your own orders always win.'}>
          <Toggle label="Yard autopilot" checked={sim.autopilot} onChange={(v) => runCommand('setAutopilot', v)} />
        </Field>
        <Field label="Job priority" hint="Which work forklifts pick first when both are waiting.">
          <Segmented<TaskPolicy>
            label="Forklift priority"
            size="sm"
            value={sim.policy}
            onChange={(v) => runCommand('setTaskPolicy', v)}
            options={[
              { value: 'balanced', label: 'Balanced' },
              { value: 'inbound', label: 'Inbound' },
              { value: 'outbound', label: 'Outbound' },
            ]}
          />
        </Field>
        <Field label="Auto-charge below" hint="Forklifts head to a charger after their job.">
          <span className={s.rangeWrap}>
            <input
              className={s.range}
              type="range"
              min={10}
              max={60}
              step={5}
              value={sim.charge}
              aria-label="Auto-charge threshold"
              onChange={(e) => runCommand('setChargeThreshold', Number(e.target.value))}
            />
            <span className={s.rangeValue}>{sim.charge}%</span>
          </span>
        </Field>
      </section>

      <section className={s.group} aria-label="Advanced">
        <h3>Advanced</h3>
        <Field label="Developer tools" hint="Shows the debug panel (also toggled with the ` key).">
          <Toggle
            label="Developer tools"
            checked={settings.devTools}
            onChange={(devTools) => {
              update({ devTools });
              if (devTools !== useUiStore.getState().debugOpen) useUiStore.getState().toggleDebug();
            }}
          />
        </Field>
        <Field label="Saved game" hint={confirmReset ? 'This deletes your saved progress. Sure?' : 'Progress saves automatically every 30 seconds.'}>
          {confirmReset ? (
            <span className={s.confirm}>
              <Button size="sm" variant="ghost" onClick={() => setConfirmReset(false)}>
                Keep
              </Button>
              <Button
                size="sm"
                variant="danger"
                onClick={() => {
                  deleteSave();
                  setConfirmReset(false);
                  useUiStore.getState().setOverlay('none');
                  useGameStore.getState().setStarted(false);
                }}
              >
                Delete
              </Button>
            </span>
          ) : (
            <Button size="sm" variant="secondary" icon={IconRotateCcw} onClick={() => setConfirmReset(true)}>
              Reset
            </Button>
          )}
        </Field>
      </section>
    </div>
  );
}

const SOUND_LABEL: Record<string, string> = {
  click: 'Click',
  chime: 'Chime',
  success: 'Success',
  warning: 'Warning',
  cash: 'Cash register',
  'load-clunk': 'Pallet clunk',
  'reverse-beep': 'Reversing beeper',
  'engine-idle': 'Truck engines',
  'forklift-motor': 'Forklift motors',
  'yard-ambience': 'Yard ambience',
};

/** Who recorded each sound, with licences (the files list their edits in audio/CREDITS.md). */
function SoundCredits() {
  return (
    <details className={s.credits}>
      <summary>Sound credits</summary>
      <ul>
        {SOUND_CREDITS.map((c) => (
          <li key={c.file}>
            <b>{SOUND_LABEL[c.file] ?? c.file}</b>
            {c.sources.map((src) => (
              <span key={src.link}>
                {src.title} by{' '}
                <a href={src.link} target="_blank" rel="noreferrer">
                  {src.author}
                </a>{' '}
                ({src.license})
              </span>
            ))}
            {c.license !== 'CC0 1.0' ? <small>This sample: {c.license}</small> : null}
          </li>
        ))}
      </ul>
    </details>
  );
}
