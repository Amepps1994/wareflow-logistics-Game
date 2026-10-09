import { useSim, deepEqual } from '../../../hooks/useSim';
import { personView } from '../../../game/ui-model/staff';
import { useUiStore } from '../../../stores/uiStore';
import { KV, Section, IconButton } from '../../ui/primitives';
import { IconFocus, IconHardHat, IconLocateFixed, IconUsers } from '../../ui/icons';
import { focusAction, followAction, perform, pointOf } from '../actions';
import { EntityLink, Note, PanelHead, panelStyles as s } from './common';
import { Gone } from './TruckPanel';

/** A member of staff: who they are, their shift, and what they are doing. */
export function PersonPanel({ id }: { id: string }) {
  const v = useSim((st) => personView(st, id), deepEqual);
  if (!v) return <Gone what="This person is no longer on the payroll." />;
  const ref = { kind: 'staff' as const, id };
  return (
    <div className={s.view}>
      <PanelHead
        icon={IconHardHat}
        tone={v.role === 'operator' ? 'warn' : v.role === 'checker' ? 'good' : 'info'}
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
      {v.dismissed ? <Note tone="warn">Taken off the roster: goes home at the end of this visit.</Note> : null}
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
