import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import {
  applyAppearance,
  clearAccountAppearance,
  getLocalStorage,
  readAccountAppearance,
  readAppearance,
  writeAccountAppearance,
  writeAppearance,
  type Appearance,
} from './appearance';
import { AppearanceContext } from './appearanceContext';
import { createSaveQueue } from './saveQueue';

/** Where a signed-in user's appearance is kept. The provider does not know how, only that it can load and save. */
export interface AccountAppearance {
  userId: string;
  /** Resolves with the saved appearance, or `isSaved: false` when the account has none yet. */
  load: (
    signal: AbortSignal,
  ) => Promise<{ appearance: Appearance; isSaved: boolean }>;
  save: (appearance: Appearance) => Promise<void>;
}

interface AppearanceProviderProps {
  children: ReactNode;
  /**
   * `undefined` while it is not yet known who is signed in, `null` for an anonymous visitor, and the account's
   * store for a signed-in user. Without it the appearance is kept on this device only.
   */
  account?: AccountAppearance | null;
}

interface AccountSession {
  userId: string;
  /** True once the account's appearance has arrived, or failed to. */
  loaded: boolean;
  /** The appearance that was shown when loading began, to tell which parts the user changed. */
  baseline: Appearance;
  /** The parts the user changed before the account's appearance arrived. They win over what arrives. */
  pending: Partial<Appearance> | null;
  queue: ReturnType<typeof createSaveQueue>;
}

/**
 * Holds the theme and accent colour, applies them to the root element before the browser paints, and keeps them.
 *
 * - An anonymous visitor's choice is kept in browser storage, on this device. That is the original behaviour.
 * - A signed-in user's choice is kept with their account. Once it has loaded it is the authority. If the account
 *   has none yet, the appearance of this device is adopted and saved to it. Their choice is also cached in browser
 *   storage, tagged with their account, only so that the next page load paints it without a flash.
 * - Signing out removes the cache and returns to the device appearance, so the next person on this device never
 *   starts from the previous user's choice, and the device appearance is never overwritten by an account's.
 * - If the account cannot be reached, the appearance still works and applies on this device.
 */
export function AppearanceProvider({
  children,
  account,
}: AppearanceProviderProps) {
  const accountKey =
    account === undefined
      ? 'unknown'
      : account === null
        ? 'anonymous'
        : account.userId;

  // What to paint first. The cached appearance of the last signed-in user is shown only until it is known who is
  // signed in, and then only for that same user.
  const [appearance, setCurrent] = useState(() => {
    const storage = getLocalStorage();
    return (
      readAccountAppearance(storage)?.appearance ?? readAppearance(storage)
    );
  });
  const [saveFailed, setSaveFailed] = useState(false);

  // When the answer to "who is signed in" changes, replace an appearance that belongs to nobody who is signed in.
  // This is done while rendering, so that no frame is painted with the wrong colours.
  const [seenKey, setSeenKey] = useState(accountKey);
  if (seenKey !== accountKey) {
    setSeenKey(accountKey);
    setSaveFailed(false);
    const cached = readAccountAppearance(getLocalStorage());
    if (account === null || (account && cached?.userId !== account.userId)) {
      setCurrent(readAppearance(getLocalStorage()));
    }
  }

  const session = useRef<AccountSession | null>(null);
  const appearanceRef = useRef(appearance);
  useEffect(() => {
    appearanceRef.current = appearance;
  }, [appearance]);

  useLayoutEffect(() => {
    applyAppearance(document.documentElement, appearance);
  }, [appearance]);

  useEffect(() => {
    if (account === null) {
      clearAccountAppearance(getLocalStorage());
    }
    if (!account) return;

    const controller = new AbortController();
    const queue = createSaveQueue(account.save, (succeeded) => {
      if (!controller.signal.aborted) setSaveFailed(!succeeded);
    });
    const current: AccountSession = {
      userId: account.userId,
      loaded: false,
      baseline: appearanceRef.current,
      pending: null,
      queue,
    };
    session.current = current;

    account.load(controller.signal).then(
      ({ appearance: saved, isSaved }) => {
        if (controller.signal.aborted) return;
        current.loaded = true;
        const storage = getLocalStorage();
        // If the account has none yet, it starts with the appearance of this device.
        const base = isSaved ? saved : readAppearance(storage);
        // What the user changed while this was loading is newer than anything on the server. Only the parts
        // they changed are applied, so the rest of the account's own choice is kept.
        const next = { ...base, ...current.pending };
        current.pending = null;
        setCurrent(next);
        writeAccountAppearance(storage, account.userId, next);
        if (
          !isSaved ||
          next.theme !== base.theme ||
          next.accent !== base.accent
        ) {
          queue.save(next);
        }
      },
      () => {
        // The account could not be reached. The appearance in use stays, and the next change tries to save.
        if (controller.signal.aborted) return;
        current.loaded = true;
        if (current.pending) {
          queue.save({ ...appearanceRef.current, ...current.pending });
          current.pending = null;
        }
      },
    );

    return () => {
      controller.abort();
      if (session.current === current) session.current = null;
    };
  }, [account]);

  const setAppearance = useCallback((next: Appearance) => {
    setCurrent(next);
    const storage = getLocalStorage();
    const current = session.current;
    if (!current) {
      writeAppearance(storage, next);
      return;
    }
    writeAccountAppearance(storage, current.userId, next);
    if (current.loaded) {
      current.queue.save(next);
    } else {
      current.pending = {
        ...current.pending,
        ...(next.theme !== current.baseline.theme && { theme: next.theme }),
        ...(next.accent !== current.baseline.accent && { accent: next.accent }),
      };
    }
  }, []);

  const value = useMemo(
    () => ({
      appearance,
      setAppearance,
      storage: account ? ('account' as const) : ('device' as const),
      saveFailed,
    }),
    [appearance, setAppearance, account, saveFailed],
  );

  return <AppearanceContext value={value}>{children}</AppearanceContext>;
}
