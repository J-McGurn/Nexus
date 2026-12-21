import type { ReactNode } from 'react';
import { Icon, type IconName } from './Icon';
import './EmptyState.css';

interface EmptyStateProps {
  /** What is missing, in a short sentence. */
  title: string;
  icon?: IconName;
  /** An explanation, or what the user can do about it. */
  children?: ReactNode;
  /** The control that fixes it, such as a Button that creates the first item. */
  action?: ReactNode;
}

/**
 * Shown where a list or area has nothing to display. The title is a paragraph, not a heading,
 * because the empty state sits inside a section that already has one.
 */
export function EmptyState({ title, icon, children, action }: EmptyStateProps) {
  return (
    <div className="empty-state">
      {icon && <Icon name={icon} />}
      <p className="empty-state-title">{title}</p>
      {children && <div className="muted">{children}</div>}
      {action}
    </div>
  );
}
