/**
 * The player's profile: the name, job title and badge colour shown in the top
 * bar and on the title screen. The player makes it in the game (there is no
 * online account), and it is kept on this computer under its own key, apart
 * from the save slots: every career on the computer shows it, and saves and
 * exported save files never carry it. Like settings, it is read and written
 * through the guarded storage, so the game still runs (with the profile kept
 * for the session) when storage is unavailable.
 */
import { SAVE } from '../config/balance';
import { storage } from './saveSystem';

/** Badge colours: a light and a dark stop for the avatar's gradient. */
export const BADGE_COLORS = {
  amber: ['#ffcf8a', '#f08a4b'],
  blue: ['#8fb1ff', '#2554e8'],
  teal: ['#7fe0cf', '#11a58c'],
  green: ['#a8e6a1', '#37a24b'],
  violet: ['#c3b8ff', '#6d5ce0'],
  rose: ['#ffb3c1', '#e14b6f'],
  slate: ['#b7c2d6', '#4a5874'],
} as const satisfies Record<string, readonly [string, string]>;

export type BadgeColor = keyof typeof BADGE_COLORS;
export const BADGES = Object.keys(BADGE_COLORS) as BadgeColor[];

export const PROFILE_LIMITS = { name: 32, title: 32 };
export const DEFAULT_TITLE = 'Operations Manager';

export interface PlayerProfile {
  version: 1;
  name: string;
  title: string;
  badge: BadgeColor;
  createdAt: string;
}

/** What the player typed and picked. */
export interface ProfileInput {
  name: string;
  title: string;
  badge: BadgeColor;
}

/** One line of text: no control characters, single spaces, at most `max` characters. */
export function cleanText(text: unknown, max: number): string {
  if (typeof text !== 'string') return '';
  const one = text
    .replace(/\p{Cc}/gu, ' ')
    .replace(/\s+/g, ' ')
    .trim();
  return graphemes(one).slice(0, max).join('').trim();
}

function graphemes(text: string): string[] {
  if (typeof Intl !== 'undefined' && 'Segmenter' in Intl) {
    return Array.from(new Intl.Segmenter(undefined, { granularity: 'grapheme' }).segment(text), (x) => x.segment);
  }
  return Array.from(text);
}

/** "Andrew Epps" → "AE", "Andrew" → "A", "maría josé garcía" → "MG". */
export function initials(name: string): string {
  const words = cleanText(name, PROFILE_LIMITS.name).split(' ').filter(Boolean);
  if (!words.length) return '';
  const first = graphemes(words[0]!)[0] ?? '';
  const last = words.length > 1 ? (graphemes(words[words.length - 1]!)[0] ?? '') : '';
  return (first + last).toLocaleUpperCase();
}

/** The name to greet the player by: the first word of their name. */
export function firstName(profile: Pick<PlayerProfile, 'name'>): string {
  return profile.name.split(' ')[0] ?? profile.name;
}

/** Why the input can't be saved yet, or null when it can. */
export function profileProblem(input: Pick<ProfileInput, 'name'>): string | null {
  return cleanText(input.name, PROFILE_LIMITS.name) ? null : 'Enter your name.';
}

/** A profile from the player's input, keeping when it was first made. Null if the name is empty. */
export function makeProfile(input: ProfileInput, createdAt = new Date().toISOString()): PlayerProfile | null {
  const name = cleanText(input.name, PROFILE_LIMITS.name);
  if (!name) return null;
  return {
    version: 1,
    name,
    title: cleanText(input.title, PROFILE_LIMITS.title) || DEFAULT_TITLE,
    badge: BADGES.includes(input.badge) ? input.badge : 'amber',
    createdAt,
  };
}

/** A stored profile checked over; null when there is none or it is unusable. */
export function readProfile(raw: unknown): PlayerProfile | null {
  if (!raw || typeof raw !== 'object') return null;
  const p = raw as Partial<Record<keyof PlayerProfile, unknown>>;
  const createdAt = typeof p.createdAt === 'string' ? p.createdAt : new Date(0).toISOString();
  return makeProfile({ name: p.name as string, title: p.title as string, badge: p.badge as BadgeColor }, createdAt);
}

export function loadProfile(): PlayerProfile | null {
  try {
    const text = storage()?.getItem(SAVE.profileKey);
    return text ? readProfile(JSON.parse(text)) : null;
  } catch {
    return null;
  }
}

/** Keep the profile on this computer; false when storage is unavailable. */
export function storeProfile(profile: PlayerProfile): boolean {
  const ls = storage();
  if (!ls) return false;
  try {
    ls.setItem(SAVE.profileKey, JSON.stringify(profile));
    return true;
  } catch {
    return false;
  }
}

/** "Skip for now" on the profile form, kept under its own key so the title screen does not ask again at every launch. */
const skippedKey = `${SAVE.profileKey}.skipped`;

export function loadProfileSkipped(): boolean {
  try {
    return storage()?.getItem(skippedKey) === '1';
  } catch {
    return false;
  }
}

export function storeProfileSkipped(skipped: boolean): void {
  const ls = storage();
  if (!ls) return;
  try {
    if (skipped) ls.setItem(skippedKey, '1');
    else ls.removeItem(skippedKey);
  } catch {
    /* ignore */
  }
}
