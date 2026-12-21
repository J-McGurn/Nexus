import { dueState, formatDate, localToday } from '../../shared/dates';
import { StatusBadge } from '../../shared/ui/StatusBadge';
import { priorityLabels, type Task } from './api';

/** Priority and due date in words, with "Overdue" or "Due today" spelled out and never shown by colour alone. */
export function TaskPriorityAndDue({ task }: { task: Task }) {
  const state = dueState(
    task.dueDate,
    localToday(),
    task.status === 'completed',
  );
  return (
    <>
      {task.priority !== 'none' && (
        <span>{priorityLabels[task.priority]} priority</span>
      )}
      {task.dueDate && (
        <span>
          Due <time dateTime={task.dueDate}>{formatDate(task.dueDate)}</time>
        </span>
      )}
      {state === 'overdue' && (
        <StatusBadge label="Overdue" icon="warning" tone="danger" />
      )}
      {state === 'today' && <StatusBadge label="Due today" icon="calendar" />}
    </>
  );
}
