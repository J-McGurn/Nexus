import type { IconName } from '../shared/ui/Icon';

export interface NavigationItem {
  label: string;
  icon: IconName;
  /** The route. An item without one is shown as unavailable and cannot be navigated to. */
  to?: string;
}

/** Only Home has a route. The other modules are not implemented. */
export const navigationItems: readonly NavigationItem[] = [
  { label: 'Home', icon: 'home', to: '/' },
  { label: 'Tasks', icon: 'tasks' },
  { label: 'Notes', icon: 'notes' },
  { label: 'Projects', icon: 'projects' },
  { label: 'Calendar', icon: 'calendar' },
];
