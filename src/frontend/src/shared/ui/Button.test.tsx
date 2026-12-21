import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { Button } from './Button';

describe('Button', () => {
  it('is a plain button that does not submit forms, and can be clicked', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    render(<Button onClick={onClick}>Save</Button>);

    const button = screen.getByRole('button', { name: 'Save' });
    expect(button).toHaveAttribute('type', 'button');
    await user.click(button);

    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it('uses the primary variant unless told otherwise', () => {
    const { rerender } = render(<Button>Save</Button>);
    expect(screen.getByRole('button', { name: 'Save' })).toHaveClass(
      'button--primary',
    );

    rerender(<Button variant="quiet">Save</Button>);
    expect(screen.getByRole('button', { name: 'Save' })).toHaveClass(
      'button--quiet',
    );
  });

  it('keeps extra class names and passes other attributes through', () => {
    render(
      <Button className="extra" aria-expanded={false}>
        Save
      </Button>,
    );

    const button = screen.getByRole('button', { name: 'Save' });
    expect(button).toHaveClass('button', 'extra');
    expect(button).toHaveAttribute('aria-expanded', 'false');
  });
});

describe('Button when disabled', () => {
  it('cannot be clicked or focused', async () => {
    const user = userEvent.setup();
    const onClick = vi.fn();
    render(
      <Button disabled onClick={onClick}>
        Save
      </Button>,
    );

    const button = screen.getByRole('button', { name: 'Save' });
    await user.click(button);
    await user.tab();

    expect(button).toBeDisabled();
    expect(button).not.toHaveFocus();
    expect(onClick).not.toHaveBeenCalled();
  });
});
