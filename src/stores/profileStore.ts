/**
 * Profile store: the player's profile (see game/save/profile.ts) for the HUD
 * and the title screen. Saving writes it to this computer at once; skipping
 * leaves the game without one until the player makes one, and the title
 * screen asks again next launch.
 */
import { create } from 'zustand';
import { loadProfile, makeProfile, storeProfile, type PlayerProfile, type ProfileInput } from '../game/save/profile';

export interface ProfileStore {
  profile: PlayerProfile | null;
  /** The player chose to play without a profile for now. */
  skipped: boolean;
  /** Make or change the profile; false when the name is empty. */
  save: (input: ProfileInput) => boolean;
  skip: () => void;
}

export const useProfileStore = create<ProfileStore>((set, get) => ({
  profile: typeof window === 'undefined' ? null : loadProfile(),
  skipped: false,
  save: (input) => {
    const profile = makeProfile(input, get().profile?.createdAt);
    if (!profile) return false;
    storeProfile(profile); // without storage it still lasts the session
    set({ profile, skipped: false });
    return true;
  },
  skip: () => set({ skipped: true }),
}));
