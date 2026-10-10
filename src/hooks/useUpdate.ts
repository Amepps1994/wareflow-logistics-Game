/**
 * The newer release the desktop app found at launch, kept current while it
 * downloads (null in a browser, when up to date, or with the check off). The
 * desktop app asks GitHub once per launch, whoever calls first.
 */
import { useEffect, useState } from 'react';
import { useUiStore } from '../stores/uiStore';
import { desktop, type UpdateInfo } from '../game/desktop';
import type { UpdateView } from '../game/ui-model/update';
import { saveNow } from './useAutosave';

export function useUpdate(): UpdateInfo | null {
  const check = useUiStore((u) => u.settings.updateCheck);
  const auto = useUiStore((u) => u.settings.autoUpdate);
  const [info, setInfo] = useState<UpdateInfo | null>(null);
  useEffect(() => {
    if (!check || !desktop?.checkForUpdate) return;
    let live = true;
    const off = desktop.onUpdate?.((next) => {
      if (live) setInfo(next);
    });
    desktop.checkForUpdate(auto).then(
      (next) => {
        if (live) setInfo(next);
      },
      () => undefined,
    );
    return () => {
      live = false;
      off?.();
    };
  }, [check, auto]);
  return check ? info : null;
}

/** The update notice's button: download, restart into the new version (saving the game first), or open the release page. */
export function runUpdateAction(info: UpdateInfo, action: NonNullable<UpdateView['action']>): void {
  if (action.kind === 'page') {
    window.open(info.url, '_blank');
    return;
  }
  if (action.kind === 'restart') saveNow();
  desktop?.installUpdate?.();
}
