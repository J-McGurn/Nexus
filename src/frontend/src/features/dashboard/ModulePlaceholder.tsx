import { Card } from '../../shared/ui/Card';
import type { IconName } from '../../shared/ui/Icon';

interface ModulePlaceholderProps {
  title: string;
  icon: IconName;
}

/** Stands in for a module's widget until that module is implemented. */
export function ModulePlaceholder({ title, icon }: ModulePlaceholderProps) {
  return (
    <Card title={title} icon={icon}>
      <p className="muted">The {title} module is not yet available.</p>
    </Card>
  );
}
