import type { ComponentProps } from 'react';
import { FieldFrame, type FieldProps } from './Field';

interface TextAreaProps
  extends FieldProps, Omit<ComponentProps<'textarea'>, 'id' | 'children'> {}

/** A multi-line text input with a label, and an optional hint and error. */
export function TextArea({
  label,
  hint,
  error,
  required,
  className,
  rows = 4,
  ...textareaProps
}: TextAreaProps) {
  return (
    <FieldFrame label={label} hint={hint} error={error} required={required}>
      {(attributes) => (
        <textarea
          className={['control', className].filter(Boolean).join(' ')}
          required={required}
          rows={rows}
          {...textareaProps}
          {...attributes}
        />
      )}
    </FieldFrame>
  );
}
