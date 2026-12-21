import { useId, type ComponentProps } from 'react';

import './Choice.css';

interface CheckboxProps extends Omit<ComponentProps<'input'>, 'id' | 'type'> {
  /** The visible label, which also provides the accessible name. */
  label: string;
  /** Help shown under the label and linked to the checkbox. */
  hint?: string;
}

/** A single checkbox with a label that is also its click target. */
export function Checkbox({
  label,
  hint,
  className,
  ...inputProps
}: CheckboxProps) {
  const id = useId();
  const hintId = `${id}-hint`;

  return (
    <div className="choice">
      <input
        {...inputProps}
        id={id}
        type="checkbox"
        className={['choice-input', className].filter(Boolean).join(' ')}
        aria-describedby={hint ? hintId : undefined}
      />
      <label htmlFor={id} className="choice-label">
        {label}
      </label>
      {hint && (
        <p id={hintId} className="choice-hint">
          {hint}
        </p>
      )}
    </div>
  );
}
