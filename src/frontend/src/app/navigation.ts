import type { IconName } from '../shared/ui/Icon';

export interface NavigationItem {
  label: string;
  icon: IconName;
  to: string;
}

export const navigationItems: readonly NavigationItem[] = [
  { label: 'Home', icon: 'home', to: '/' },
  { label: 'Tasks', icon: 'tasks', to: '/tasks' },
  { label: 'Notes', icon: 'notes', to: '/notes' },
  { label: 'Projects', icon: 'projects', to: '/projects' },
  { label: 'Calendar', icon: 'calendar', to: '/calendar' },
];
