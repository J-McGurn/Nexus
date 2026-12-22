import { Icon, type IconName } from './Icon';
import './StatusBadge.css';

interface StatusBadgeProps {
  /** The status in words. It is what says the status; the icon and colour only support it. */
  label: string;
  icon: IconName;
  tone?: 'neutral' | 'info' | 'success' | 'danger';
}

export function StatusBadge({
  label,
  icon,
  tone = 'neutral',
}: StatusBadgeProps) {
  return (
    <span className={`badge badge--${tone}`}>
      <Icon name={icon} />
      {label}
    </span>
  );
}
