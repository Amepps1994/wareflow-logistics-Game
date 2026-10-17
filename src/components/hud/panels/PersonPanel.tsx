import type { MouseEvent } from 'react';
import { useSim, deepEqual } from '../../../hooks/useSim';
import { personView } from '../../../game/ui-model/staff';
import { runCommand } from '../../../stores/gameStore';
import { useUiStore } from '../../../stores/uiStore';
import { fmtMoney } from '../../../utils/format';
import { Button, KV, Progress, Section, IconButton } from '../../ui/primitives';
import { IconBuilding2, IconFocus, IconGraduationCap, IconHardHat, IconLocateFixed, IconUsers } from '../../ui/icons';
import { audio } from '../../../game/audio/audioService';
import { focusAction, followAction, perform, pointOf } from '../actions';
import { EntityLink, Note, PanelHead, panelStyles as s } from './common';
import { Gone } from './TruckPanel';
import { SkillPips } from './StaffPanel';
import st from './StaffPanel.module.css';

/** A member of staff: who they are, their shift, and what they are doing. */
export function PersonPanel({ id }: { id: string }) {
  const v = useSim((g) => {
    const p = personView(g, id);
    return p ? { ...p, cash: Math.round(g.economy.cash) } : null;
  }, deepEqual);
  if (!v) return <Gone what="This person is no longer on the payroll." />;
  const ref = { kind: 'staff' as const, id };
  const affordable = v.trainCost !== null && v.cash >= v.trainCost;
  const train = (e: MouseEvent) => {
    // the second click of a double-click would train the next level too
    if (e.detail > 1) return;
    const r = runCommand('trainStaff', id);
    useUiStore.getState().showPing(e.clientX, e.clientY, r.message, r.ok);
    if (!r.ok) audio.play('warning');
  };
  return (
    <div className={s.view}>
      <PanelHead
        icon={v.officeText ? IconBuilding2 : IconHardHat}
        tone={v.role === 'operator' ? 'warn' : v.role === 'checker' ? 'good' : v.role === 'clerk' ? 'info' : 'accent'}
        eyebrow={`${v.roleLabel} · ${v.id}`}
        title={v.name}
        subtitle={`${v.shiftLabel} · ${v.hours}`}
        chip={v.status}
        chipTone={v.tone}
        actions={
          <>
            <IconButton icon={IconFocus} label="Focus camera (F)" size="sm" onClick={(e) => perform(focusAction(ref), pointOf(e))} />
            <IconButton icon={IconLocateFixed} label="Follow with camera" size="sm" onClick={(e) => perform(followAction(ref), pointOf(e))} />
          </>
        }
      />
      <p className={s.hint} style={{ marginTop: 6 }}>
        {v.activity}
      </p>
      {v.officeText ? <Note>{v.officeText}</Note> : null}
      {v.dismissed ? <Note tone="warn">{v.dismissed}</Note> : null}
      <Section title="Skills" aside={v.learnText || undefined}>
        <div className={s.progressBlock}>
          <div className={s.progressHead}>
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
              <b>{v.levelLabel}</b>
              <SkillPips level={v.level} label={v.levelLabel} />
            </span>
            <span>{v.progressText}</span>
          </div>
          <Progress value={v.progress} tone={v.level === 3 ? 'good' : 'info'} label={v.progressText} />
          <span className={s.tileSub} style={{ whiteSpace: 'normal' }}>
            {v.skillText}
          </span>
        </div>
        <div className={s.kvs}>
          <KV label="Trait">
            <span className={st.trait}>{v.trait}</span>
          </KV>
        </div>
        <p className={s.hint} style={{ marginTop: 4 }}>
          {v.traitText}
        </p>
        {v.trainCost !== null && !v.dismissed ? (
          <Button
            block
            size="sm"
            icon={IconGraduationCap}
            variant={affordable ? 'primary' : 'secondary'}
            disabled={!affordable}
            title={affordable ? undefined : `Need ${fmtMoney(v.trainCost - v.cash)} more`}
            onClick={train}
            style={{ marginTop: 8 }}
          >
            {`Train to ${v.trainTo} · ${fmtMoney(v.trainCost)}`}
          </Button>
        ) : null}
      </Section>
      <Section title="Details">
        <div className={s.kvs}>
          <KV label="Role">
            <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
              <i style={{ display: 'inline-block', width: 10, height: 14, borderRadius: 3, background: v.vest, boxShadow: 'inset 0 -4px 0 rgba(255,255,255,0.55)' }} aria-hidden />
              {v.roleLabel}
            </span>
          </KV>
          {v.post.map((p) => (
            <KV key={p.kind} label={p.kind === 'forklift' ? 'Forklift' : p.kind === 'dock' ? 'Dock' : 'Truck'}>
              <EntityLink entity={{ kind: p.kind, id: p.id }}>{p.label}</EntityLink>
            </KV>
          ))}
          <KV label="On site for">{v.onSiteFor}</KV>
          <KV label="Pay">{`$${v.wage.toFixed(2)} per hour`}</KV>
        </div>
      </Section>
      <Section title="Crew">
        <button
          type="button"
          className={s.link}
          onClick={() => {
            const u = useUiStore.getState();
            u.select(null);
            u.setRightTab('staff');
          }}
          style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}
        >
          <IconUsers size={14} /> Open the Staff tab
        </button>
      </Section>
    </div>
  );
}
