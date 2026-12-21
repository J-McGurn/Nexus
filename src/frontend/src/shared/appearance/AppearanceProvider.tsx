import {
  useCallback,
  useLayoutEffect,
  useMemo,
  useState,
  type ReactNode,
} from 'react';
import {
  applyAppearance,
  getLocalStorage,
  readAppearance,
  writeAppearance,
  type Appearance,
} from './appearance';
import { AppearanceContext } from './appearanceContext';

/**
 * Holds the theme and accent colour. They are applied to the root element before the browser
 * paints, so a saved choice does not flash the wrong colours, and are saved in the browser.
 */
export function AppearanceProvider({ children }: { children: ReactNode }) {
  const [appearance, setCurrent] = useState(() =>
    readAppearance(getLocalStorage()),
  );

  useLayoutEffect(() => {
    applyAppearance(document.documentElement, appearance);
  }, [appearance]);

  const setAppearance = useCallback((next: Appearance) => {
    setCurrent(next);
    writeAppearance(getLocalStorage(), next);
  }, []);

  const value = useMemo(
    () => ({ appearance, setAppearance }),
    [appearance, setAppearance],
  );

  return <AppearanceContext value={value}>{children}</AppearanceContext>;
}
