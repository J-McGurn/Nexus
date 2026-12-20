import { Dashboard } from '../features/dashboard/Dashboard';
import { Welcome } from '../features/dashboard/Welcome';

export function HomePage() {
  return (
    <>
      <title>Home · NEXUS</title>
      <Welcome />
      <Dashboard />
    </>
  );
}
