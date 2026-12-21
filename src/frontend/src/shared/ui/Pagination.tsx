import { Button } from './Button';
import './Pagination.css';

interface PaginationProps {
  page: number;
  pageSize: number;
  totalCount: number;
  onChange: (page: number) => void;
}

/**
 * Previous and Next for a paged list. It is not shown when everything is on one page. At the ends the button is
 * marked disabled but stays focusable, so that focus is not lost on reaching the first or last page.
 */
export function Pagination({
  page,
  pageSize,
  totalCount,
  onChange,
}: PaginationProps) {
  const pages = Math.max(1, Math.ceil(totalCount / Math.max(1, pageSize)));
  if (pages === 1 && page === 1) return null;

  const first = Math.min(totalCount, (page - 1) * pageSize + 1);
  const last = Math.min(totalCount, page * pageSize);
  const atStart = page <= 1;
  const atEnd = page >= pages;

  return (
    <nav aria-label="Pagination" className="pagination">
      <Button
        variant="quiet"
        aria-disabled={atStart}
        onClick={() => {
          if (!atStart) onChange(page - 1);
        }}
      >
        Previous
      </Button>
      <span>
        Page {page} of {pages}
      </span>
      <Button
        variant="quiet"
        aria-disabled={atEnd}
        onClick={() => {
          if (!atEnd) onChange(page + 1);
        }}
      >
        Next
      </Button>
      <span role="status" className="visually-hidden">
        Showing {first} to {last} of {totalCount}
      </span>
    </nav>
  );
}
