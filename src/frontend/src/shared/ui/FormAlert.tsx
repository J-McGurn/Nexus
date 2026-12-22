import type { ComponentProps } from 'react';
import { Icon } from './Icon';
import './FormAlert.css';

/** A problem that is announced at once. It carries an icon as well as colour. */
export function FormAlert({ children, ...props }: ComponentProps<'div'>) {
  return (
    <div {...props} role="alert" className="form-alert">
      <Icon name="warning" />
      <div>{children}</div>
    </div>
  );
}
