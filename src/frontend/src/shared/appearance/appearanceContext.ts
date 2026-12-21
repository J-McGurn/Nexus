import { createContext, useContext } from 'react';
import type { Appearance } from './appearance';

interface AppearanceContextValue {
  appearance: Appearance;
  setAppearance: (appearance: Appearance) => void;
  /** Where a change is kept: on this device only, or with the signed-in user's account. */
  storage: 'device' | 'account';
  /** True after a change could not be saved to the account. It still applies on this device. */
  saveFailed: boolean;
}

export const AppearanceContext = createContext<AppearanceContextValue | null>(
  null,
);

/** The current appearance and a way to change it. Must be used inside `AppearanceProvider`. */
export function useAppearance(): AppearanceContextValue {
  const value = useContext(AppearanceContext);
  if (!value) {
    throw new Error('useAppearance must be used inside AppearanceProvider.');
  }
  return value;
}
