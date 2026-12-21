import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { expectNoAccessibilityViolations } from '../../test/axe';
import { ConfirmDialog } from './ConfirmDialog';
import { Pagination } from './Pagination';
import { ProgressBar } from './ProgressBar';
import { SearchForm } from './SearchForm';
import { StatusBadge } from './StatusBadge';

function confirmDialog(
  overrides: Partial<Parameters<typeof ConfirmDialog>[0]> = {},
) {
  const props = {
    open: true,
    title: 'Delete this project?',
    confirmLabel: 'Delete project',
    pendingLabel: 'Deleting…',
    pending: false,
    onConfirm: vi.fn(),
    onCancel: vi.fn(),
    children: <p>This cannot be undone.</p>,
    ...overrides,
  };
  return { props, ...render(<ConfirmDialog {...props} />) };
}

describe('ConfirmDialog', () => {
  it('starts on Cancel, so that Enter alone destroys nothing', async () => {
    const user = userEvent.setup();
    const { props } = confirmDialog();
    expect(screen.getByRole('button', { name: 'Cancel' })).toHaveFocus();

    await user.keyboard('{Enter}');

    expect(props.onCancel).toHaveBeenCalledOnce();
    expect(props.onConfirm).not.toHaveBeenCalled();
    await expectNoAccessibilityViolations({ fragment: true });
  });

  it('confirms with the named action, which is disabled while pending', async () => {
    const user = userEvent.setup();
    const { props, rerender } = confirmDialog();

    await user.click(screen.getByRole('button', { name: 'Delete project' }));
    expect(props.onConfirm).toHaveBeenCalledOnce();

    rerender(<ConfirmDialog {...props} pending />);
    expect(screen.getByRole('button', { name: 'Deleting…' })).toBeDisabled();
  });

  it('shows why the action failed and stays open', async () => {
    confirmDialog({ error: 'It could not be deleted.' });

    expect(screen.getByRole('alert')).toHaveTextContent(
      'It could not be deleted.',
    );
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    await expectNoAccessibilityViolations({ fragment: true });
  });
});

describe('StatusBadge and ProgressBar', () => {
  it('say what they show in words', async () => {
    render(
      <>
        <StatusBadge label="Archived" icon="archive" />
        <ProgressBar
          label="Progress of Kitchen"
          percent={40}
          text="2 of 5 tasks completed (40%)"
        />
      </>,
    );

    expect(screen.getByText('Archived')).toBeInTheDocument();
    const bar = screen.getByRole('progressbar', {
      name: 'Progress of Kitchen',
    });
    expect(bar).toHaveAttribute('aria-valuenow', '40');
    expect(bar).toHaveAttribute('aria-valuemin', '0');
    expect(bar).toHaveAttribute('aria-valuemax', '100');
    expect(bar).toHaveAttribute(
      'aria-valuetext',
      '2 of 5 tasks completed (40%)',
    );
    await expectNoAccessibilityViolations({ fragment: true });
  });
});

describe('Pagination', () => {
  function Paged({ total }: { total: number }) {
    const [page, setPage] = useState(1);
    return (
      <Pagination
        page={page}
        pageSize={50}
        totalCount={total}
        onChange={setPage}
      />
    );
  }

  it('is not shown when everything fits on one page', () => {
    render(<Paged total={50} />);

    expect(screen.queryByRole('navigation')).not.toBeInTheDocument();
  });

  it('moves between pages by keyboard, announces the range and keeps focus at the ends', async () => {
    const user = userEvent.setup();
    render(<Paged total={120} />);
    const nav = screen.getByRole('navigation', { name: 'Pagination' });
    const previous = within(nav).getByRole('button', { name: 'Previous' });
    const next = within(nav).getByRole('button', { name: 'Next' });
    expect(previous).toHaveAttribute('aria-disabled', 'true');
    expect(within(nav).getByRole('status')).toHaveTextContent(
      'Showing 1 to 50 of 120',
    );

    next.focus();
    await user.keyboard('{Enter}{Enter}');

    expect(nav).toHaveTextContent('Page 3 of 3');
    expect(within(nav).getByRole('status')).toHaveTextContent(
      'Showing 101 to 120 of 120',
    );
    expect(next).toHaveAttribute('aria-disabled', 'true');
    expect(next).toHaveFocus();
    await user.keyboard('{Enter}');
    expect(nav).toHaveTextContent('Page 3 of 3');
    await user.click(previous);
    expect(nav).toHaveTextContent('Page 2 of 3');
    await expectNoAccessibilityViolations({ fragment: true });
  });
});

describe('SearchForm', () => {
  it('searches on submit with the text trimmed, and can be cleared', async () => {
    const user = userEvent.setup();
    const onSearch = vi.fn();
    function Searched() {
      const [value, setValue] = useState('');
      return (
        <SearchForm
          label="Search task titles"
          value={value}
          onSearch={(next) => {
            onSearch(next);
            setValue(next);
          }}
        />
      );
    }
    render(<Searched />);
    const field = screen.getByRole('searchbox', { name: 'Search task titles' });
    expect(
      screen.getByRole('search', { name: 'Search task titles' }),
    ).toBeInTheDocument();

    await user.type(field, '  milk  ');
    expect(onSearch).not.toHaveBeenCalled();
    await user.keyboard('{Enter}');
    expect(onSearch).toHaveBeenLastCalledWith('milk');

    await user.click(screen.getByRole('button', { name: 'Clear search' }));
    expect(onSearch).toHaveBeenLastCalledWith('');
    expect(field).toHaveValue('');
    expect(field).toHaveFocus();
  });

  it('refuses a search that is too long, on the field', async () => {
    const user = userEvent.setup();
    const onSearch = vi.fn();
    render(<SearchForm label="Search" value="" onSearch={onSearch} />);

    await user.type(screen.getByRole('searchbox'), 'a'.repeat(101));
    await user.keyboard('{Enter}');

    expect(onSearch).not.toHaveBeenCalled();
    expect(screen.getByRole('searchbox')).toHaveAttribute(
      'aria-invalid',
      'true',
    );
    await expectNoAccessibilityViolations({ fragment: true });
  });

  it('follows the value when it changes from outside, as with the back button', () => {
    const { rerender } = render(
      <SearchForm label="Search" value="one" onSearch={() => {}} />,
    );

    rerender(<SearchForm label="Search" value="two" onSearch={() => {}} />);

    expect(screen.getByRole('searchbox')).toHaveValue('two');
  });
});
