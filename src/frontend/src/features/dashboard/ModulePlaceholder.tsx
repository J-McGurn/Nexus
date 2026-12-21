import { Card } from '../../shared/ui/Card';
import { EmptyState } from '../../shared/ui/EmptyState';
import type { IconName } from '../../shared/ui/Icon';

interface ModulePlaceholderProps {
  title: string;
  icon: IconName;
}

/** Stands in for a module's widget until that module is implemented. */
export function ModulePlaceholder({ title, icon }: ModulePlaceholderProps) {
  return (
    <Card title={title} icon={icon}>
      <EmptyState title={`The ${title} module is not yet available.`} />
    </Card>
  );
}
