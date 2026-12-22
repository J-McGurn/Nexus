import type { ReactNode } from 'react';
import './DataTable.css';

/** One column of a table. The table is built from a list of these, so columns can be chosen later. */
export interface Column<Row> {
  key: string;
  header: string;
  cell: (row: Row) => ReactNode;
  /** The value of the sort parameter. A column without one cannot be sorted. */
  sort?: string;
  className?: string;
}

interface DataTableProps<Row> {
  /** The table's accessible name. */
  label: string;
  columns: readonly Column<Row>[];
  rows: readonly Row[];
  rowKey: (row: Row) => string;
  sort?: string;
  direction?: 'asc' | 'desc';
  onSort?: (sort: string, direction: 'asc' | 'desc') => void;
}

/**
 * A table whose column headings sort it: ascending first, then descending. The sorted column says which way in
 * `aria-sort`. Narrow screens scroll the table, never the page.
 */
export function DataTable<Row>({
  label,
  columns,
  rows,
  rowKey,
  sort,
  direction,
  onSort,
}: DataTableProps<Row>) {
  return (
    <div className="table-wrap">
      <table className="data-table" aria-label={label}>
        <thead>
          <tr>
            {columns.map((column) => {
              const active = column.sort !== undefined && column.sort === sort;
              return (
                <th
                  key={column.key}
                  scope="col"
                  className={column.className}
                  aria-sort={
                    active
                      ? direction === 'desc'
                        ? 'descending'
                        : 'ascending'
                      : undefined
                  }
                >
                  {column.sort && onSort ? (
                    <button
                      type="button"
                      className="sort-button"
                      onClick={() =>
                        onSort(
                          column.sort!,
                          active && direction !== 'desc' ? 'desc' : 'asc',
                        )
                      }
                    >
                      {column.header}
                      <span className="sort-arrow" aria-hidden="true">
                        {active ? (direction === 'desc' ? '▼' : '▲') : ''}
                      </span>
                    </button>
                  ) : (
                    column.header
                  )}
                </th>
              );
            })}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={rowKey(row)}>
              {columns.map((column) => (
                <td key={column.key} className={column.className}>
                  {column.cell(row)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
