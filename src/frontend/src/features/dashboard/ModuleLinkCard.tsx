import { Link } from 'react-router';
import { Card } from '../../shared/ui/Card';
import type { IconName } from '../../shared/ui/Icon';

interface ModuleLinkCardProps {
  title: string;
  icon: IconName;
  to: string;
}

/** Leads to a module that is implemented and has no widget yet. */
export function ModuleLinkCard({ title, icon, to }: ModuleLinkCardProps) {
  return (
    <Card title={title} icon={icon}>
      <p>
        <Link to={to}>Open {title}</Link>
      </p>
    </Card>
  );
}
