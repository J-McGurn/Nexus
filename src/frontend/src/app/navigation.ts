import type { IconName } from '../shared/ui/Icon';

export interface NavigationItem {
  label: string;
  icon: IconName;
  /** The route. An item without one is shown as unavailable and cannot be navigated to. */
  to?: string;
}

/** Notes and Calendar have no route: they are not implemented. */
export const navigationItems: readonly NavigationItem[] = [
  { label: 'Home', icon: 'home', to: '/' },
  { label: 'Tasks', icon: 'tasks', to: '/tasks' },
  { label: 'Notes', icon: 'notes' },
  { label: 'Projects', icon: 'projects', to: '/projects' },
  { label: 'Calendar', icon: 'calendar' },
];
