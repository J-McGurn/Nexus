import { useCallback, useEffect, useEffectEvent, useState } from 'react';
import { ApiError } from './http';

export type ResourceState<T> =
  | { kind: 'loading' }
  | { kind: 'success'; value: T }
  | { kind: 'error'; message: string; status: number | null };

export interface ApiResource<T> {
  state: ResourceState<T>;
  /**
   * The most recent value that loaded successfully, for any key. A list uses it to keep its paging controls
   * in place while the next page loads.
   */
  lastValue: T | undefined;
  /**
   * Why the last refresh failed, while the content from before it is still shown. A 404 is not kept here: the
   * record is gone, so the state is that error.
   */
  refreshError: string | null;
  /** Loads again and shows loading, for a retry after a failure. */
  reload: () => void;
  /** Loads again while the current content stays on screen, after a change to the data. */
  refresh: () => void;
}

/**
 * Loads data from the API. `key` names what is loaded: a new key starts a new load and abandons the previous one.
 * Loading is derived rather than set: every answer is stored with the request it answers, and the state is
 * `loading` until the stored answer belongs to the current request. Nothing is cached between components.
 */
export function useApiResource<T>(
  key: string,
  load: (signal: AbortSignal) => Promise<T>,
): ApiResource<T> {
  const [attempt, setAttempt] = useState(0);
  const [revision, setRevision] = useState(0);
  const [answer, setAnswer] = useState<{
    request: string;
    state: ResourceState<T>;
    refreshError: string | null;
  } | null>(null);
  const [lastValue, setLastValue] = useState<T>();
  const request = `${attempt} ${key}`;

  // Read when the effect runs, so that a new function on every render does not start a new load.
  const run = useEffectEvent((signal: AbortSignal) => load(signal));

  useEffect(() => {
    const controller = new AbortController();
    run(controller.signal).then(
      (value) => {
        if (controller.signal.aborted) return;
        setAnswer({
          request,
          state: { kind: 'success', value },
          refreshError: null,
        });
        setLastValue(() => value);
      },
      (error: unknown) => {
        if (controller.signal.aborted) return;
        const message =
          error instanceof Error
            ? error.message
            : 'The data could not be loaded.';
        const status = error instanceof ApiError ? error.status : null;
        setAnswer((previous) =>
          previous?.request === request &&
          previous.state.kind === 'success' &&
          status !== 404
            ? { ...previous, refreshError: message }
            : {
                request,
                state: { kind: 'error', message, status },
                refreshError: null,
              },
        );
      },
    );
    return () => controller.abort();
  }, [request, revision]);

  const reload = useCallback(() => setAttempt((current) => current + 1), []);
  const refresh = useCallback(() => setRevision((current) => current + 1), []);

  return {
    state: answer?.request === request ? answer.state : { kind: 'loading' },
    lastValue,
    refreshError: answer?.request === request ? answer.refreshError : null,
    reload,
    refresh,
  };
}
