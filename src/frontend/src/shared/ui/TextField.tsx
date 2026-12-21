import type { ComponentProps } from 'react';
import { FieldFrame, type FieldProps } from './Field';

interface TextFieldProps
  extends FieldProps, Omit<ComponentProps<'input'>, 'id' | 'children'> {}

/** A single-line text input with a label, and an optional hint and error. */
export function TextField({
  label,
  hint,
  error,
  required,
  className,
  ...inputProps
}: TextFieldProps) {
  return (
    <FieldFrame label={label} hint={hint} error={error} required={required}>
      {(attributes) => (
        <input
          type="text"
          className={['control', className].filter(Boolean).join(' ')}
          required={required}
          {...inputProps}
          {...attributes}
        />
      )}
    </FieldFrame>
  );
}
