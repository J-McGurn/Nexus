import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { Checkbox } from './Checkbox';
import { RadioGroup } from './RadioGroup';
import { SelectField } from './SelectField';
import { TextArea } from './TextArea';
import { TextField } from './TextField';

describe('TextField', () => {
  it('is named by its label and passes input attributes through', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(
      <TextField
        label="Project name"
        name="name"
        autoComplete="off"
        onChange={onChange}
      />,
    );

    const input = screen.getByRole('textbox', { name: 'Project name' });
    expect(input).toHaveAttribute('name', 'name');
    expect(input).toHaveAttribute('autocomplete', 'off');
    expect(input).not.toHaveAttribute('aria-invalid');
    expect(input).not.toHaveAttribute('aria-describedby');
    await user.type(input, 'Garden');

    expect(onChange).toHaveBeenCalledTimes(6);
  });

  it('describes the control with its hint and its error, and marks it invalid', () => {
    render(
      <TextField
        label="Project name"
        hint="Up to 80 characters."
        error="Enter a name."
      />,
    );

    const input = screen.getByRole('textbox', { name: 'Project name' });
    expect(input).toBeInvalid();
    expect(input).toHaveAccessibleDescription(
      'Up to 80 characters. Enter a name.',
    );
  });

  it('is required for assistive technology, and says so visibly', () => {
    render(<TextField label="Project name" required />);

    expect(
      screen.getByRole('textbox', { name: 'Project name' }),
    ).toBeRequired();
    expect(screen.getByText('(required)')).toBeVisible();
  });

  it('gives every field its own id, so labels do not cross over', () => {
    render(
      <>
        <TextField label="First" />
        <TextField label="Second" />
      </>,
    );

    const first = screen.getByRole('textbox', { name: 'First' });
    const second = screen.getByRole('textbox', { name: 'Second' });
    expect(first.id).not.toBe(second.id);
  });

  it('supports a disabled control', () => {
    render(<TextField label="Project name" disabled />);

    expect(
      screen.getByRole('textbox', { name: 'Project name' }),
    ).toBeDisabled();
  });
});

describe('TextArea', () => {
  it('is named by its label and described by its hint and error', () => {
    render(
      <TextArea
        label="Notes"
        hint="Markdown is not supported."
        error="Notes are too long."
      />,
    );

    const textarea = screen.getByRole('textbox', { name: 'Notes' });
    expect(textarea).toBeInvalid();
    expect(textarea).toHaveAccessibleDescription(
      'Markdown is not supported. Notes are too long.',
    );
    expect(textarea).toHaveAttribute('rows', '4');
  });
});

describe('SelectField', () => {
  it('is a combobox named by its label, with its options', async () => {
    const user = userEvent.setup();
    render(
      <SelectField label="Priority" hint="How soon it must be done.">
        <option value="low">Low</option>
        <option value="high">High</option>
      </SelectField>,
    );

    const select = screen.getByRole('combobox', { name: 'Priority' });
    expect(select).toHaveAccessibleDescription('How soon it must be done.');
    await user.selectOptions(select, 'High');

    expect(select).toHaveValue('high');
  });
});

describe('Checkbox', () => {
  it('is toggled by its label and described by its hint', async () => {
    const user = userEvent.setup();
    render(<Checkbox label="Archive it" hint="It can be restored later." />);

    const checkbox = screen.getByRole('checkbox', { name: 'Archive it' });
    expect(checkbox).toHaveAccessibleDescription('It can be restored later.');
    expect(checkbox).not.toBeChecked();

    await user.click(screen.getByText('Archive it'));

    expect(checkbox).toBeChecked();
  });
});

describe('RadioGroup', () => {
  function Example({ onChange }: { onChange?: (value: string) => void }) {
    const [value, setValue] = useState('week');
    return (
      <RadioGroup
        legend="Show"
        value={value}
        options={[
          { value: 'day', label: 'Day' },
          { value: 'week', label: 'Week', hint: 'Seven days.' },
          { value: 'month', label: 'Month' },
        ]}
        onChange={(next) => {
          setValue(next);
          onChange?.(next);
        }}
      />
    );
  }

  it('is a group named by its legend, with the current value selected', () => {
    render(<Example />);

    const group = screen.getByRole('group', { name: 'Show' });
    expect(group).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: 'Week' })).toBeChecked();
    expect(screen.getByRole('radio', { name: 'Day' })).not.toBeChecked();
    expect(
      screen.getByRole('radio', { name: 'Week' }),
    ).toHaveAccessibleDescription('Seven days.');
  });

  it('reports a choice made with the pointer', async () => {
    const user = userEvent.setup();
    const onChange = vi.fn();
    render(<Example onChange={onChange} />);

    await user.click(screen.getByRole('radio', { name: 'Month' }));

    expect(onChange).toHaveBeenCalledWith('month');
    expect(screen.getByRole('radio', { name: 'Month' })).toBeChecked();
  });

  it('is one tab stop, and the arrow keys move between the options', async () => {
    const user = userEvent.setup();
    render(<Example />);

    await user.tab();
    expect(screen.getByRole('radio', { name: 'Week' })).toHaveFocus();

    await user.keyboard('{ArrowDown}');
    expect(screen.getByRole('radio', { name: 'Month' })).toHaveFocus();
    expect(screen.getByRole('radio', { name: 'Month' })).toBeChecked();
  });
});
