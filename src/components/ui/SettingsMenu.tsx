import { useEffect, useMemo, useState } from 'react';
import { useUiStore } from '../../stores/uiStore';
import { SHORTCUTS, boundKey, keyAllowed, keyCap, usedBy, type Keybinds, type ShortcutAction } from '../../game/config/keys';
import { useGameStore, runCommand } from '../../stores/gameStore';
import { useSim } from '../../hooks/useSim';
import { useDesktopState } from '../../hooks/useDesktopState';
import { RENDER_SCALES, activeSaveSlot, deleteSave, storageAvailable, type GraphicsQuality, type LowLatencyChoice, type RenderScale, type UiScale, type UiSettings, type UpscalerChoice } from '../../game/save/saveSystem';
import { getRenderer } from '../../game/render/WorldRenderer';
import { desktop } from '../../game/desktop';
import { DEV_TOOLS } from '../../game/devTools';
import { describeUpdate } from '../../game/ui-model/update';
import { runUpdateAction, useUpdate } from '../../hooks/useUpdate';
import { APP_VERSION } from '../../game/version';
import { SOUND_CREDITS } from '../../game/audio/credits';
import { siteDef } from '../../game/config/sites';
import type { TaskPolicy } from '../../types/game';
import { Field, Segmented, Toggle, Button, Kbd } from './primitives';
import { IconRotateCcw } from './icons';
import s from './SettingsMenu.module.css';

/**
 * The lettered shortcuts and the key each is on (config/keys.ts): click a key, press the new one. Space, the speed
 * digits, pan and rotate (which go by where the keys sit), zoom and the site keys stay as they are.
 */
function KeyBinder({ keybinds, onChange }: { keybinds: Keybinds; onChange: (kb: Keybinds) => void }) {
  const [listening, setListening] = useState<ShortcutAction | null>(null);
  const [note, setNote] = useState<string | null>(null);
  useEffect(() => {
    if (!listening) return;
    const onKey = (e: KeyboardEvent) => {
      e.preventDefault();
      e.stopPropagation();
      if (e.key === 'Escape') {
        setListening(null);
        return;
      }
      const key = e.key.toLowerCase();
      if (!keyAllowed(key)) {
        setNote(key === ' ' ? 'Space pauses; it cannot be moved.' : `${keyCap(e.key)} is spoken for (pause, speed, pan, rotate, zoom, the sites). Try a letter such as J, K or X.`);
        return;
      }
      const other = usedBy(key, keybinds);
      if (other && other !== listening) {
        setNote(`${keyCap(key)} already ${other === 'help' ? 'opens the' : 'does'} ${SHORTCUTS.find((x) => x.id === other)!.label.toLowerCase()}.`);
        return;
      }
      const def = SHORTCUTS.find((x) => x.id === listening)!;
      const next = { ...keybinds };
      if (key === def.key) delete next[listening];
      else next[listening] = key;
      onChange(next);
      setNote(null);
      setListening(null);
    };
    window.addEventListener('keydown', onKey, { capture: true });
    return () => window.removeEventListener('keydown', onKey, { capture: true });
  }, [listening, keybinds, onChange]);
  const changed = Object.keys(keybinds).length > 0;
  return (
    <>
      <p className={s.hint}>Click a key and press the one you want. Space, the speed keys 1 to 4, pan and rotate, zoom and the site keys stay where they are.</p>
      {SHORTCUTS.map((def) => (
        <Field key={def.id} label={def.label}>
          <Button
            size="sm"
            variant={listening === def.id ? 'primary' : 'secondary'}
            aria-label={`${def.label}: key ${keyCap(boundKey(def.id, keybinds))}${listening === def.id ? ', press a key' : ''}`}
            onClick={() => {
              setNote(null);
              setListening(listening === def.id ? null : def.id);
            }}
          >
            {listening === def.id ? 'Press a key…' : <Kbd>{keyCap(boundKey(def.id, keybinds))}</Kbd>}
          </Button>
        </Field>
      ))}
      {note ? (
        <p className={s.hint} role="status">
          {note}
        </p>
      ) : null}
      {changed ? (
        <Field label="Default keys">
          <Button size="sm" variant="ghost" icon={IconRotateCcw} onClick={() => onChange({})}>
            Reset
          </Button>
        </Field>
      ) : null}
    </>
  );
}

/** Settings popover: view, display, sound, operations policy and developer options. */
export function SettingsMenu() {
  const settings = useUiStore((u) => u.settings);
  const update = useUiStore((u) => u.updateSettings);
  // the operations settings belong to the site on screen: each site keeps its own
  const sim = useSim((st) => ({
    site: siteDef(st.siteId).short,
    autopilot: st.settings.autopilot,
    policy: st.settings.taskPolicy,
    charge: st.settings.chargeThreshold,
    perDoor: st.settings.forkliftsPerDoor === 1 ? '1' : '2',
    tutorial: st.tutorial.active,
  }));
  const [confirmReset, setConfirmReset] = useState(false);
  // a practice run saves nothing, and a career opened in another tab is saved there: Reset would delete a career this game is not
  const practice = useGameStore((g) => g.practice);
  const openElsewhere = useGameStore((g) => g.openElsewhere);
  const resetting = confirmReset && !practice && !openElsewhere;
  // probed once per opening, like the title screen: storage does not come and go while the dialog is up
  const canStore = useMemo(() => storageAvailable(), []);
  const win = useDesktopState();
  const newer = useUpdate();
  const newerView = newer ? describeUpdate(newer, APP_VERSION) : null;
  // the graphics card drawing the world, once the view is up
  const gpu = getRenderer()?.gpu ?? null;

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
        <Field label="Reduced motion" hint="The camera jumps instead of gliding, and fewer UI animations. Also follows the system setting.">
          <Toggle label="Reduced motion" checked={settings.reducedMotion} onChange={(reducedMotion) => update({ reducedMotion })} />
        </Field>
        <Field label="Weather" hint="Rain, snow, fog and grey skies in the world, and a wet yard after a shower. Off keeps the picture fine; the forecast and its effect on the trucks stay.">
          <Toggle label="Weather" checked={settings.weather} onChange={(weather) => update({ weather })} />
        </Field>
        <Field label="Day report" hint="A summary of each day when it closes at midnight.">
          <Toggle label="Day report" checked={settings.dayReport} onChange={(dayReport) => update({ dayReport })} />
        </Field>
        <Field label="Pause for decisions" hint="Stops the clock when an event needs your call, and carries on once you decide.">
          <Toggle label="Pause for decisions" checked={settings.pauseForDecisions} onChange={(pauseForDecisions) => update({ pauseForDecisions })} />
        </Field>
      </section>

      <section className={s.group} aria-label="Display">
        <h3>Display</h3>
        {win && desktop ? (
          <>
            <Field label="Fullscreen" hint="F11 or Alt+Enter also switch it.">
              <Toggle label="Fullscreen" checked={win.fullscreen} onChange={(on) => desktop?.setFullscreen(on)} />
            </Field>
            {Math.abs(win.zoom - 1) > 0.001 ? (
              <Field label="Window zoom" hint="Ctrl + and Ctrl − zoom the whole window, world included. Ctrl 0 or Reset returns to 100%.">
                <Button size="sm" onClick={() => desktop?.setZoom(1)}>
                  Reset {Math.round(win.zoom * 100)}%
                </Button>
              </Field>
            ) : null}
          </>
        ) : null}
        <Field label="UI size" hint="Text, panels and controls. The warehouse view does not change.">
          <Segmented<UiScale>
            label="UI size"
            size="sm"
            value={settings.uiScale}
            onChange={(uiScale) => update({ uiScale })}
            options={[
              { value: 'compact', label: 'Compact' },
              { value: 'standard', label: 'Standard' },
              { value: 'large', label: 'Large' },
            ]}
          />
        </Field>
        <Field label="Graphics" hint="Ultra and High draw sharper, softer shadows. Balanced and Low draw the world at a lower resolution, Low without shadows or reflections: for integrated graphics and older laptops.">
          <Segmented<GraphicsQuality>
            label="Graphics quality"
            size="sm"
            value={settings.graphics}
            onChange={(graphics) => update({ graphics })}
            options={[
              { value: 'ultra', label: 'Ultra' },
              { value: 'high', label: 'High' },
              { value: 'balanced', label: 'Balanced' },
              { value: 'low', label: 'Low' },
            ]}
          />
        </Field>
        <Field
          label="Graphics card"
          hint={
            gpu?.software
              ? 'No usable graphics driver: the processor draws the world, so upscaling stays off.'
              : gpu
                ? `Auto upscaling uses ${gpu.vendor === 'nvidia' ? "NVIDIA's Image Scaling" : "AMD's FSR"} on it.`
                : undefined
          }
        >
          <span className={s.readout}>{gpu?.name ?? 'Not known yet'}</span>
        </Field>
        <Field label="Upscaling" hint="AMD FSR 1 and NVIDIA Image Scaling draw the world at a lower resolution and scale it up sharply, for more frames a second. Both work on any graphics card; Auto picks the card's own.">
          <Segmented<UpscalerChoice>
            label="Upscaling"
            size="sm"
            value={settings.upscaler}
            onChange={(upscaler) => update({ upscaler })}
            options={[
              { value: 'auto', label: 'Auto' },
              { value: 'fsr', label: 'AMD FSR' },
              { value: 'nis', label: 'NVIDIA NIS' },
              { value: 'off', label: 'Off' },
            ]}
          />
        </Field>
        <Field label="Render scale" hint="The world's resolution as a share of the display's: lower is faster. 100% keeps full resolution and only sharpens.">
          <Segmented
            label="Render scale"
            size="sm"
            value={String(settings.renderScale) as `${RenderScale}`}
            onChange={(v) => update({ renderScale: Number(v) as RenderScale })}
            options={RENDER_SCALES.map((v) => ({ value: String(v) as `${RenderScale}`, label: `${v}%` }))}
          />
        </Field>
        <Field label="Sharpness" hint="How much the upscaler sharpens; 50% is the strength AMD and NVIDIA tune around.">
          <span className={s.rangeWrap}>
            <input
              className={s.range}
              type="range"
              min={0}
              max={1}
              step={0.05}
              value={settings.sharpness}
              disabled={settings.upscaler === 'off'}
              aria-label="Sharpness"
              onChange={(e) => update({ sharpness: Number(e.target.value) })}
            />
            <span className={s.rangeValue}>{Math.round(settings.sharpness * 100)}%</span>
          </span>
        </Field>
        <Field
          label="Low-latency 3D view"
          hint="The 3D view goes straight to the screen instead of being combined with the panels by the browser engine first. On Intel graphics that stops the game's graphics memory from climbing while panels are open, at the same frame rate; Auto turns it on there. Turn it off if the picture tears or flickers."
        >
          <Segmented<LowLatencyChoice>
            label="Low-latency 3D view"
            size="sm"
            value={settings.lowLatency}
            onChange={(lowLatency) => update({ lowLatency })}
            options={[
              { value: 'auto', label: 'Auto' },
              { value: 'on', label: 'On' },
              { value: 'off', label: 'Off' },
            ]}
          />
        </Field>
        <Field label="Day and night" hint="Light follows the site clock: sunrise, golden evenings, and lamps and lit windows after dark. Off keeps it daytime.">
          <Toggle label="Day and night" checked={settings.dayNight} onChange={(dayNight) => update({ dayNight })} />
        </Field>
        <Field label="Vest colours" hint="Standard: orange operators, lime checkers, blue clerks, yellow sorters. Distinct: orange, white, blue and dark grey, told apart by brightness as well as hue, for colour-blind players. The Staff tab shows a role icon beside everyone either way.">
          <Segmented
            label="Vest colours"
            size="sm"
            value={settings.vestPalette}
            onChange={(v) => update({ vestPalette: v })}
            options={[
              { value: 'standard', label: 'Standard' },
              { value: 'distinct', label: 'Distinct' },
            ]}
          />
        </Field>
        <Field label="Frame rate limit" hint="A cap saves power and keeps a laptop cooler.">
          <Segmented
            label="Frame rate limit"
            size="sm"
            value={String(settings.frameCap) as `${UiSettings['frameCap']}`}
            onChange={(v) => update({ frameCap: Number(v) as UiSettings['frameCap'] })}
            options={[
              { value: '0', label: 'Off' },
              { value: '60', label: '60' },
              { value: '30', label: '30' },
            ]}
          />
        </Field>
        <Field label="Show FPS">
          <Toggle label="Show FPS" checked={settings.showFps} onChange={(showFps) => update({ showFps })} />
        </Field>
        <Field label="Pause in background" hint="On: pauses when you switch to another window and carries on when you come back. Off: keeps running while the window can be seen (on a second monitor, say); a minimized window always stops.">
          <Toggle label="Pause in background" checked={settings.pauseInBackground} onChange={(pauseInBackground) => update({ pauseInBackground })} />
        </Field>
      </section>

      <section className={s.group} aria-label="Controls">
        <h3>Controls</h3>
        <KeyBinder keybinds={settings.keybinds} onChange={(keybinds) => update({ keybinds })} />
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

      <section className={s.group} aria-label={`Operations at ${sim.site}`}>
        <h3>Operations at {sim.site}</h3>
        <p className={s.groupNote}>Each site keeps its own autopilot, job priority, forklifts per door and charge level. These apply to the site on screen.</p>
        <Field label="Yard autopilot" hint={sim.tutorial ? 'Turns on when the tutorial ends.' : 'Assigns free docks to waiting trucks. When storage is full it moves a stuck delivery to staging to let an outbound truck in, or sends it away if staging is full too. Your own orders always win.'}>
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
        <Field label="Forklifts per door" hint="Two is a relay: one at the door while the other puts the pallet away and comes back, so trucks turn round sooner. One leaves the door idle between trips but keeps the cross aisle calmer with a big fleet.">
          <Segmented
            label="Forklifts per door"
            size="sm"
            value={sim.perDoor}
            onChange={(v) => runCommand('setForkliftsPerDoor', Number(v))}
            options={[
              { value: '2', label: 'Two' },
              { value: '1', label: 'One' },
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
        {desktop?.checkForUpdate ? (
          <Field label="Check for updates" hint={`Version ${APP_VERSION}. Asks GitHub at launch whether a newer version is out.`}>
            <Toggle label="Check for updates" checked={settings.updateCheck} onChange={(updateCheck) => update({ updateCheck })} />
          </Field>
        ) : null}
        {desktop?.canInstallUpdates ? (
          <Field
            label="Automatic updates"
            hint={settings.updateCheck ? 'Downloads a new version in the background and installs it when you quit. Off: the title screen asks first.' : 'Needs Check for updates.'}
          >
            <Toggle label="Automatic updates" checked={settings.autoUpdate} disabled={!settings.updateCheck} onChange={(autoUpdate) => update({ autoUpdate })} />
          </Field>
        ) : null}
        {newer && newerView ? (
          <Field label={`Version ${newer.version}`} hint={newerView.text}>
            {newerView.action ? (
              <Button size="sm" variant="secondary" onClick={() => runUpdateAction(newer, newerView.action!)}>
                {newerView.action.label}
              </Button>
            ) : null}
          </Field>
        ) : null}
        {DEV_TOOLS ? (
          <Field
            label="Developer tools"
            hint={
              <>
                Shows the debug panel (the <Kbd>`</Kbd> backtick key also toggles it). A career changed with the panel is marked “Developer tools used” on its saved game.
              </>
            }
          >
            <Toggle
              label="Developer tools"
              checked={settings.devTools}
              onChange={(devTools) => {
                update({ devTools });
                if (devTools !== useUiStore.getState().debugOpen) useUiStore.getState().toggleDebug();
              }}
            />
          </Field>
        ) : null}
        <Field
          label="Saved game"
          hint={
            practice
              ? `Practice run: not saved. Your career in slot ${activeSaveSlot()} stays as you left it.`
              : openElsewhere
                ? `Not saving: this career ${openElsewhere === 'opened' ? 'is open' : `was ${openElsewhere}`} in another tab.`
                : resetting
                  ? `This deletes the career in slot ${activeSaveSlot()}. Sure?`
                  : canStore
                    ? `Saves to slot ${activeSaveSlot()} automatically every 30 seconds.`
                    : 'Not saving: storage is blocked in this window.'
          }
        >
          {resetting ? (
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
            <Button size="sm" variant="secondary" icon={IconRotateCcw} disabled={practice || !!openElsewhere} onClick={() => setConfirmReset(true)}>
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
