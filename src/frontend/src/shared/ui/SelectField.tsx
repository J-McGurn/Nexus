import type { ComponentProps } from 'react';
import { FieldFrame, type FieldProps } from './Field';

interface SelectFieldProps
  extends FieldProps, Omit<ComponentProps<'select'>, 'id'> {}

/**
 * A native select with a label, and an optional hint and error. Pass `option` elements as
 * children. A native select is used because it is accessible and works with every input method.
 */
export function SelectField({
  label,
  hint,
  error,
  required,
  className,
  children,
  ...selectProps
}: SelectFieldProps) {
  return (
    <FieldFrame label={label} hint={hint} error={error} required={required}>
      {(attributes) => (
        <select
          className={['control', 'control--select', className]
            .filter(Boolean)
            .join(' ')}
          required={required}
          {...selectProps}
          {...attributes}
        >
          {children}
        </select>
      )}
    </FieldFrame>
  );
}
