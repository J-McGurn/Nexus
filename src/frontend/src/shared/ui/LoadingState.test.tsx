import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { LoadingState } from './LoadingState';

describe('LoadingState', () => {
  it('is a status message with a default label', () => {
    render(<LoadingState />);

    expect(screen.getByRole('status')).toHaveTextContent('Loading…');
  });

  it('says what is loading, and hides the spinner from assistive technology', () => {
    const { container } = render(<LoadingState label="Loading your tasks…" />);

    expect(screen.getByRole('status')).toHaveTextContent('Loading your tasks…');
    expect(container.querySelector('.spinner')).toHaveAttribute(
      'aria-hidden',
      'true',
    );
  });
});
