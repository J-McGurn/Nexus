import { NavLink } from 'react-router';
import { Icon } from '../shared/ui/Icon';
import { navigationItems } from './navigation';

interface PrimaryNavProps {
  /** Whether the navigation is shown on narrow screens. It is always shown on wide screens. */
  open: boolean;
}

export function PrimaryNav({ open }: PrimaryNavProps) {
  return (
    <nav
      id="primary-navigation"
      className={open ? 'app-nav app-nav--open' : 'app-nav'}
      aria-label="Primary"
    >
      <ul className="nav-list">
        {navigationItems.map((item) => (
          <li key={item.label}>
            {/* Home is current only on itself. A module is also current on the pages of its records. */}
            {item.to ? (
              <NavLink to={item.to} end={item.to === '/'} className="nav-item">
                <Icon name={item.icon} />
                {item.label}
              </NavLink>
            ) : (
              <span className="nav-item nav-item--unavailable">
                <Icon name={item.icon} />
                {item.label}
                <span className="visually-hidden"> (not yet available)</span>
              </span>
            )}
          </li>
        ))}
      </ul>
    </nav>
  );
}
