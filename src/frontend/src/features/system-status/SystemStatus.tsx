import { Button } from '../../shared/ui/Button';
import { Card } from '../../shared/ui/Card';
import { useSystemStatus } from './useSystemStatus';

export function SystemStatus() {
  const { state, retry } = useSystemStatus();

  return (
    <Card title="System status" icon="status" busy={state.kind === 'loading'}>
      <div aria-live="polite">
        {state.kind === 'loading' && (
          <p className="muted">Checking the NEXUS API…</p>
        )}
        {state.kind === 'success' && (
          <>
            <p className="status-ok">
              The NEXUS API is {state.report.status.toLowerCase()}.
            </p>
            <ul className="check-list">
              {Object.entries(state.report.checks).map(([name, status]) => (
                <li key={name}>
                  <span className="check-name">{name}</span>: {status}
                </li>
              ))}
            </ul>
          </>
        )}
        {state.kind === 'error' && (
          <>
            <p role="alert" className="status-error">
              {state.message}
            </p>
            <Button onClick={retry}>Try again</Button>
          </>
        )}
      </div>
    </Card>
  );
}
