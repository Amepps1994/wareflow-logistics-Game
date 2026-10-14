/**
 * What the title screen and Settings say about a newer release of the desktop
 * app, and the one button they offer for it.
 */
import type { UpdateInfo } from '../desktop';

export interface UpdateView {
  text: string;
  /** download: fetch it now (again, after a failed download); restart: install the downloaded version and start it; page: open the release page. */
  action: { kind: 'download' | 'restart' | 'page'; label: string } | null;
}

export function describeUpdate(u: UpdateInfo, current: string): UpdateView {
  // !installsOnQuit: Automatic updates was turned off after the download had started, so quitting no longer installs it
  switch (u.state) {
    case 'downloading':
      return {
        text: `Downloading WareFlow ${u.version}: ${u.percent}%. ${u.installsOnQuit ? 'Once it has finished, it installs when you quit.' : 'Automatic updates are off, so once it has finished it installs only with Restart now.'}`,
        action: null,
      };
    case 'ready':
      return {
        text: `WareFlow ${u.version} is ready${u.installsOnQuit ? ' and installs when you quit' : '. Automatic updates are off, so it installs only with Restart now'}; your saves carry over.`,
        action: { kind: 'restart', label: 'Restart now' },
      };
    case 'failed':
      // the installed app downloads it again; the portable copy, which never downloads, would only have the page
      return {
        text: `WareFlow ${u.version} is out, but the download did not finish.`,
        action: u.canInstall ? { kind: 'download', label: 'Try again' } : { kind: 'page', label: 'Get it' },
      };
    case 'available':
      return {
        text: `WareFlow ${u.version} is out. You have ${current}; your saves carry over.`,
        action: u.canInstall ? { kind: 'download', label: 'Update' } : { kind: 'page', label: 'Get it' },
      };
  }
}
