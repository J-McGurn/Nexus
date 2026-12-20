import { useSystemStatus } from './useSystemStatus';

export function SystemStatus() {
  const { state, retry } = useSystemStatus();

  return (
    <section
      className="panel"
      aria-labelledby="system-status-heading"
      aria-busy={state.kind === 'loading'}
    >
      <h2 id="system-status-heading">System status</h2>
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
            <button type="button" className="button" onClick={retry}>
              Try again
            </button>
          </>
        )}
      </div>
    </section>
  );
}
