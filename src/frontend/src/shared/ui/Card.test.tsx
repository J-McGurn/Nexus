import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Card } from './Card';

describe('Card', () => {
  it('is a region named by its level 2 heading', () => {
    render(
      <Card title="Tasks" icon="tasks">
        <p>Content</p>
      </Card>,
    );

    const region = screen.getByRole('region', { name: 'Tasks' });
    expect(region).toHaveTextContent('Content');
    expect(
      screen.getByRole('heading', { level: 2, name: 'Tasks' }),
    ).toBeInTheDocument();
  });

  it('hides its icon from assistive technology', () => {
    const { container } = render(
      <Card title="Tasks" icon="tasks">
        <p>Content</p>
      </Card>,
    );

    expect(container.querySelector('svg')).toHaveAttribute(
      'aria-hidden',
      'true',
    );
  });

  it('reports when it is busy', () => {
    const { rerender } = render(
      <Card title="Tasks" busy>
        <p>Content</p>
      </Card>,
    );
    expect(screen.getByRole('region', { name: 'Tasks' })).toHaveAttribute(
      'aria-busy',
      'true',
    );

    rerender(
      <Card title="Tasks" busy={false}>
        <p>Content</p>
      </Card>,
    );
    expect(screen.getByRole('region', { name: 'Tasks' })).toHaveAttribute(
      'aria-busy',
      'false',
    );
  });
});
