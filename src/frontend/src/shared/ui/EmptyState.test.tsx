import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Button } from './Button';
import { EmptyState } from './EmptyState';

describe('EmptyState', () => {
  it('shows what is missing, an explanation and the action that fixes it', () => {
    render(
      <EmptyState
        title="No tasks yet"
        icon="tasks"
        action={<Button>Add a task</Button>}
      >
        Tasks you add appear here.
      </EmptyState>,
    );

    expect(screen.getByText('No tasks yet')).toBeVisible();
    expect(screen.getByText('Tasks you add appear here.')).toBeVisible();
    expect(screen.getByRole('button', { name: 'Add a task' })).toBeVisible();
  });

  it('does not add a heading, so it fits under any section heading', () => {
    render(<EmptyState title="No tasks yet" />);

    expect(screen.queryByRole('heading')).not.toBeInTheDocument();
  });

  it('hides its icon from assistive technology', () => {
    const { container } = render(
      <EmptyState title="No tasks yet" icon="empty" />,
    );

    expect(container.querySelector('svg')).toHaveAttribute(
      'aria-hidden',
      'true',
    );
  });
});
