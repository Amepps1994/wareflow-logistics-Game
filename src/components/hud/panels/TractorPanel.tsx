import { useSim } from '../../../hooks/useSim';
import { TRACTOR_STATUS_LABEL, TRACTOR_STATUS_TONE, tractorActivity, tractorSpotText } from '../../../game/ui-model/describe';
import { fmtDuration, fmtSpeedKmh, gameMinutes } from '../../../utils/format';
import { KV, Section, IconButton } from '../../ui/primitives';
import { IconTractor, IconFocus, IconLocateFixed } from '../../ui/icons';
import { focusAction, followAction, perform, pointOf, tractorActions } from '../actions';
import { ActionButtons, EntityLink, Note, PanelHead, panelStyles as s } from './common';
import { Gone } from './TruckPanel';

const cap = (t: string) => t.charAt(0).toUpperCase() + t.slice(1);

/** Yard tractor (YT-1) detail panel: what it is doing, the help it has given, and orders. */
export function TractorPanel() {
  const v = useSim((st) => {
    const y = st.yard?.tractor;
    if (!y) return null;
    const truck = y.truckId ? st.trucks[y.truckId] : undefined;
    return {
      id: y.id,
      status: y.status,
      activity: tractorActivity(st, y),
      where: cap(y.at ? tractorSpotText(st, y.at) : y.dest ? `heading ${tractorSpotText(st, y.dest)}` : 'in the yard'),
      dockId: y.dockId && st.docks[y.dockId] ? y.dockId : null,
      truckId: truck?.spawned ? truck.id : null,
      helped: y.helpedToday,
      saved: gameMinutes(y.savedToday),
      speed: Math.round(y.speed * 10) / 10,
      manual: y.manual,
      blocked: Math.round(y.blockedFor),
    };
  });
  if (!v) return <Gone what="This site has no yard tractor. Buy one under Upgrades (Fleet)." />;
  const ref = { kind: 'tractor' as const, id: v.id };
  return (
    <div className={s.view}>
      <PanelHead
        icon={IconTractor}
        tone="warn"
        eyebrow="Yard tractor · terminal tractor"
        title={v.id}
        subtitle="Guides trucks onto the docks"
        chip={TRACTOR_STATUS_LABEL[v.status]}
        chipTone={TRACTOR_STATUS_TONE[v.status]}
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
      {v.status === 'yielding' && v.blocked > 6 ? <Note tone="warn">Waiting {v.blocked}s for trucks to pass. It backs off if it is in a truck's way.</Note> : null}

      <Section title="Today">
        <div className={s.kvs}>
          <KV label="Trucks guided in">{v.helped}</KV>
          <KV label="Docking time saved" tone={v.saved >= 0.05 ? 'good' : undefined}>
            {v.saved < 0.05 ? '—' : v.saved < 1 ? `${Math.round(v.saved * 60)} s` : fmtDuration(v.saved)}
          </KV>
        </div>
      </Section>

      <Section title="Details">
        <div className={s.kvs}>
          <KV label="Position">{v.where}</KV>
          {v.dockId ? (
            <KV label="Dock">
              <EntityLink entity={{ kind: 'dock', id: v.dockId }}>{`Dock ${v.dockId.slice(1)}`}</EntityLink>
            </KV>
          ) : null}
          {v.truckId ? (
            <KV label={v.status === 'assisting' ? 'Guiding' : 'Expecting'}>
              <EntityLink entity={{ kind: 'truck', id: v.truckId }}>{v.truckId}</EntityLink>
            </KV>
          ) : null}
          <KV label="Speed">{fmtSpeedKmh(v.speed)}</KV>
          <KV label="Control">{v.manual ? 'Your orders' : 'Automatic'}</KV>
        </div>
      </Section>

      <Section title="Orders">
        <ActionButtons build={(st) => tractorActions(st)} />
        <p className={s.hint}>
          With YT-1 selected, right-click a dock to send it there. It still drives off to help any truck that heads for another dock.
        </p>
      </Section>
    </div>
  );
}
