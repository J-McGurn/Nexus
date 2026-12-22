import { dueState, formatDate, localToday } from '../../shared/dates';
import { StatusBadge } from '../../shared/ui/StatusBadge';
import { isOpen, type Task, type TaskStatus } from './api';
import { priorityName, statusLabels, statusLooks } from './taskText';

export function TaskStatusBadge({ status }: { status: TaskStatus }) {
  return <StatusBadge label={statusLabels[status]} {...statusLooks[status]} />;
}

/** `P1` to `P5`. The number says it; colour and weight only support it. */
export function Priority({ value }: { value: number }) {
  return (
    <span className={`priority priority--${value}`} title={priorityName(value)}>
      P{value}
      <span className="visually-hidden">, priority {priorityName(value)}</span>
    </span>
  );
}

/** A due date with "overdue" or "due today" spelled out, never shown by colour alone. */
export function DueDate({ task }: { task: Pick<Task, 'dueDate' | 'status'> }) {
  if (!task.dueDate) return <span className="muted">None</span>;
  const state = dueState(task.dueDate, localToday(), !isOpen(task.status));
  return (
    <span className={state === 'overdue' ? 'due due--overdue' : 'due'}>
      <time dateTime={task.dueDate}>{formatDate(task.dueDate)}</time>
      {state === 'overdue' && ', overdue'}
      {state === 'today' && ', today'}
    </span>
  );
}
