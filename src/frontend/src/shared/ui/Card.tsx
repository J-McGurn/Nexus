import { useId, type ReactNode } from 'react';
import { Icon, type IconName } from './Icon';
import './Card.css';

interface CardProps {
  title: string;
  icon?: IconName;
  /** Set while the card's content is loading, so assistive technology knows it is not final. */
  busy?: boolean;
  children: ReactNode;
}

/** A titled surface. It is a named region, so it can be reached through landmark navigation. */
export function Card({ title, icon, busy, children }: CardProps) {
  const headingId = useId();

  return (
    <section className="card" aria-labelledby={headingId} aria-busy={busy}>
      <h2 id={headingId} className="card-title">
        {icon && <Icon name={icon} />}
        {title}
      </h2>
      {children}
    </section>
  );
}
