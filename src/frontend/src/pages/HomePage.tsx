import { SystemStatus } from '../features/system-status/SystemStatus';

export function HomePage() {
  return (
    <>
      <title>NEXUS</title>
      <h1>NEXUS</h1>
      <p className="muted">Your personal command centre.</p>
      <SystemStatus />
    </>
  );
}
