import { useId, type ReactNode } from 'react';

import './Choice.css';

interface RadioOption<Value extends string> {
  value: Value;
  label: string;
  hint?: string;
}

interface RadioGroupProps<Value extends string> {
  /** The question the options answer. It is the group's accessible name. */
  legend: ReactNode;
  options: readonly RadioOption<Value>[];
  value: Value;
  onChange: (value: Value) => void;
}

/**
 * A group of mutually exclusive options. It is a `fieldset` of native radio buttons, so arrow keys
 * move between the options and the group is announced with its legend.
 */
export function RadioGroup<Value extends string>({
  legend,
  options,
  value,
  onChange,
}: RadioGroupProps<Value>) {
  const name = useId();

  return (
    <fieldset className="radio-group">
      <legend className="choice-legend">{legend}</legend>
      {options.map((option) => {
        const id = `${name}-${option.value}`;
        const hintId = `${id}-hint`;
        return (
          <div className="choice" key={option.value}>
            <input
              id={id}
              type="radio"
              name={name}
              className="choice-input"
              value={option.value}
              checked={option.value === value}
              aria-describedby={option.hint ? hintId : undefined}
              onChange={() => onChange(option.value)}
            />
            <label htmlFor={id} className="choice-label">
              {option.label}
            </label>
            {option.hint && (
              <p id={hintId} className="choice-hint">
                {option.hint}
              </p>
            )}
          </div>
        );
      })}
    </fieldset>
  );
}
