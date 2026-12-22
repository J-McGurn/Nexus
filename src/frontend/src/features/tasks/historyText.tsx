import type { ReactNode } from 'react';
import { formatDate } from '../../shared/dates';
import type { HistoryEntry } from './api';
import { fieldLabels, moveLabels, priorityName, statusName } from './taskText';

function value(field: string, raw: string | null): string {
  if (raw === null) return 'none';
  if (field === 'priority') return `P${raw}`;
  if (field === 'startDate' || field === 'dueDate') return formatDate(raw);
  return raw;
}

/** One recorded change, in words, with the previous and new values. */
export function HistoryText({ entry }: { entry: HistoryEntry }): ReactNode {
  if (entry.kind === 'created') {
    return (
      <p>
        Created “{entry.newValue}”
        {entry.projectName ? ` in ${entry.projectName}` : ''}
        {entry.priority === null
          ? ''
          : ` with priority ${priorityName(entry.priority)}`}
      </p>
    );
  }

  if (entry.kind === 'moved' && entry.move) {
    return (
      <>
        <p>
          {moveLabels[entry.move]}: {statusName(entry.oldValue)} →{' '}
          {statusName(entry.newValue)}
        </p>
        {entry.reason && <p className="feed-text">Reason: {entry.reason}</p>}
      </>
    );
  }

  const field = entry.field ?? '';
  return (
    <p className="feed-text">
      {fieldLabels[field] ?? field}:{' '}
      <span className="visually-hidden">from </span>
      <del>{value(field, entry.oldValue)}</del>
      <span aria-hidden="true"> → </span>
      <span className="visually-hidden"> to </span>
      <ins>{value(field, entry.newValue)}</ins>
    </p>
  );
}
