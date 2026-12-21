import { render } from '@testing-library/react';
import { describe, it } from 'vitest';
import { expectNoAccessibilityViolations } from '../../test/axe';
import { Button } from './Button';
import { Checkbox } from './Checkbox';
import { Dialog } from './Dialog';
import { EmptyState } from './EmptyState';
import { LoadingState } from './LoadingState';
import { RadioGroup } from './RadioGroup';
import { SelectField } from './SelectField';
import { TextArea } from './TextArea';
import { TextField } from './TextField';

describe('design system patterns, accessibility audit', () => {
  it('finds no violations in a form using every control, with hints and errors', async () => {
    render(
      <form aria-label="Project">
        <TextField label="Name" hint="Up to 80 characters." required />
        <TextField label="Owner" error="Enter an owner." />
        <TextArea label="Notes" hint="Plain text." />
        <SelectField label="Priority" error="Choose a priority.">
          <option value="">Choose…</option>
          <option value="low">Low</option>
        </SelectField>
        <Checkbox label="Archive it" hint="It can be restored." />
        <RadioGroup
          legend="Show"
          value="week"
          onChange={() => {}}
          options={[
            { value: 'day', label: 'Day' },
            { value: 'week', label: 'Week', hint: 'Seven days.' },
          ]}
        />
        <Button type="submit">Save</Button>
        <Button variant="quiet" disabled>
          Cancel
        </Button>
      </form>,
    );

    await expectNoAccessibilityViolations({ fragment: true });
  });

  it('finds no violations in the loading and empty states', async () => {
    render(
      <>
        <LoadingState label="Loading your tasks…" />
        <EmptyState
          title="No tasks yet"
          icon="empty"
          action={<Button>Add a task</Button>}
        >
          Tasks you add appear here.
        </EmptyState>
      </>,
    );

    await expectNoAccessibilityViolations({ fragment: true });
  });

  it('finds no violations in an open dialog', async () => {
    render(
      <Dialog open onClose={() => {}} title="Rename project">
        <TextField label="Name" />
      </Dialog>,
    );

    await expectNoAccessibilityViolations({ fragment: true });
  });
});
