/**
 * What the title screen and Settings say about a newer release of the desktop
 * app, and the one button they offer for it.
 */
import type { UpdateInfo } from '../desktop';

export interface UpdateView {
  text: string;
  /** download: fetch it now; restart: install the downloaded version and start it; page: open the release page. */
  action: { kind: 'download' | 'restart' | 'page'; label: string } | null;
}

export function describeUpdate(u: UpdateInfo, current: string): UpdateView {
  switch (u.state) {
    case 'downloading':
      return { text: `Downloading WareFlow ${u.version}: ${u.percent}%. Once it has finished, it installs when you quit.`, action: null };
    case 'ready':
      return { text: `WareFlow ${u.version} is ready and installs when you quit; your saves carry over.`, action: { kind: 'restart', label: 'Restart now' } };
    case 'failed':
      return { text: `WareFlow ${u.version} is out, but the download did not finish.`, action: { kind: 'page', label: 'Get it' } };
    case 'available':
      return {
        text: `WareFlow ${u.version} is out. You have ${current}; your saves carry over.`,
        action: u.canInstall ? { kind: 'download', label: 'Update' } : { kind: 'page', label: 'Get it' },
      };
  }
}
