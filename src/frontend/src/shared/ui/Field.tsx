import { useId, type ReactNode } from 'react';
import { Icon } from './Icon';
import './Field.css';

/** Props shared by every labelled form control. */
export interface FieldProps {
  /** The visible label. Every control has one, so it also provides the accessible name. */
  label: string;
  /** Help that applies before the user acts, such as the expected format. */
  hint?: string;
  /** Why the current value is not accepted. Setting it marks the control invalid. */
  error?: string;
}

interface ControlAttributes {
  id: string;
  'aria-describedby': string | undefined;
  'aria-invalid': true | undefined;
}

interface FieldFrameProps extends FieldProps {
  /** Shows "(required)" after the label. The control itself must also carry `required`. */
  required?: boolean;
  /** Receives the attributes that connect the control to its label, hint and error. */
  children: (attributes: ControlAttributes) => ReactNode;
}

/**
 * The label, hint and error around one control. The hint and error are linked to the control with
 * `aria-describedby`, so a screen reader reads them when the control receives focus. The error
 * carries an icon, so it does not rely on colour alone.
 */
export function FieldFrame({
  label,
  hint,
  error,
  required,
  children,
}: FieldFrameProps) {
  const id = useId();
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;
  const describedBy =
    [hint && hintId, error && errorId].filter(Boolean).join(' ') || undefined;

  return (
    <div className="field">
      <label htmlFor={id} className="field-label">
        {label}
        {required && (
          <span className="field-required" aria-hidden="true">
            {' '}
            (required)
          </span>
        )}
      </label>
      {hint && (
        <p id={hintId} className="field-hint">
          {hint}
        </p>
      )}
      {children({
        id,
        'aria-describedby': describedBy,
        'aria-invalid': error ? true : undefined,
      })}
      {error && (
        <p id={errorId} className="field-error">
          <Icon name="warning" />
          <span>{error}</span>
        </p>
      )}
    </div>
  );
}
