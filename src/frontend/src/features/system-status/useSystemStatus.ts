import { useCallback, useEffect, useState } from 'react';
import { fetchHealth, type HealthReport } from './api';

export type SystemStatusState =
  | { kind: 'loading' }
  | { kind: 'success'; report: HealthReport }
  | { kind: 'error'; message: string };

export function useSystemStatus() {
  const [state, setState] = useState<SystemStatusState>({ kind: 'loading' });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    fetchHealth(controller.signal).then(
      (report) => setState({ kind: 'success', report }),
      (error: unknown) => {
        if (controller.signal.aborted) return;
        setState({
          kind: 'error',
          message:
            error instanceof Error
              ? error.message
              : 'The system status could not be loaded.',
        });
      },
    );
    return () => controller.abort();
  }, [attempt]);

  const retry = useCallback(() => {
    setState({ kind: 'loading' });
    setAttempt((current) => current + 1);
  }, []);

  return { state, retry };
}
