import { SystemStatus } from '../system-status/SystemStatus';
import type { IconName } from '../../shared/ui/Icon';
import { ModulePlaceholder } from './ModulePlaceholder';
import './Dashboard.css';

/** The modules that have no widget yet. */
const placeholders: readonly { title: string; icon: IconName }[] = [
  { title: 'Tasks', icon: 'tasks' },
  { title: 'Notes', icon: 'notes' },
  { title: 'Projects', icon: 'projects' },
  { title: 'Calendar', icon: 'calendar' },
];

/** A fixed grid of cards. The widget registry and per-user layout are not yet implemented. */
export function Dashboard() {
  return (
    <ul className="widget-grid" aria-label="Dashboard widgets">
      <li>
        <SystemStatus />
      </li>
      {placeholders.map(({ title, icon }) => (
        <li key={title}>
          <ModulePlaceholder title={title} icon={icon} />
        </li>
      ))}
    </ul>
  );
}
