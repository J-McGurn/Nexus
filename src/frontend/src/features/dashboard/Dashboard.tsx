import { SystemStatus } from '../system-status/SystemStatus';
import type { IconName } from '../../shared/ui/Icon';
import { ModuleLinkCard } from './ModuleLinkCard';
import { ModulePlaceholder } from './ModulePlaceholder';
import './Dashboard.css';

/** The modules that have no widget yet. One with a route is implemented, and its card leads to it. */
const modules: readonly { title: string; icon: IconName; to?: string }[] = [
  { title: 'Tasks', icon: 'tasks', to: '/tasks' },
  { title: 'Notes', icon: 'notes', to: '/notes' },
  { title: 'Projects', icon: 'projects', to: '/projects' },
  { title: 'Calendar', icon: 'calendar' },
];

/** A fixed grid of cards. The widget registry and per-user layout are not yet implemented. */
export function Dashboard() {
  return (
    <ul className="widget-grid" aria-label="Dashboard widgets">
      <li>
        <SystemStatus />
      </li>
      {modules.map(({ title, icon, to }) => (
        <li key={title}>
          {to ? (
            <ModuleLinkCard title={title} icon={icon} to={to} />
          ) : (
            <ModulePlaceholder title={title} icon={icon} />
          )}
        </li>
      ))}
    </ul>
  );
}
