import { SystemStatus } from '../system-status/SystemStatus';
import type { IconName } from '../../shared/ui/Icon';
import { ModuleLinkCard } from './ModuleLinkCard';
import './Dashboard.css';

/** The modules that have no widget yet. Each card leads to its module. */
const modules: readonly { title: string; icon: IconName; to: string }[] = [
  { title: 'Tasks', icon: 'tasks', to: '/tasks' },
  { title: 'Notes', icon: 'notes', to: '/notes' },
  { title: 'Projects', icon: 'projects', to: '/projects' },
  { title: 'Calendar', icon: 'calendar', to: '/calendar' },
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
          <ModuleLinkCard title={title} icon={icon} to={to} />
        </li>
      ))}
    </ul>
  );
}
