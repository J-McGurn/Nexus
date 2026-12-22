import type { IconName } from '../../shared/ui/Icon';
import { dueState, localToday } from '../../shared/dates';
import {
  isOpen,
  type HistoryEntry,
  type Task,
  type TaskMove,
  type TaskStatus,
} from './api';

export const statusLabels: Record<TaskStatus, string> = {
  toDo: 'To do',
  inProgress: 'In progress',
  blocked: 'Blocked',
  done: 'Done',
  cancelled: 'Cancelled',
};

export const statusLooks: Record<
  TaskStatus,
  { icon: IconName; tone: 'neutral' | 'info' | 'success' | 'danger' }
> = {
  toDo: { icon: 'circle', tone: 'neutral' },
  inProgress: { icon: 'progress', tone: 'info' },
  blocked: { icon: 'warning', tone: 'danger' },
  done: { icon: 'check', tone: 'success' },
  cancelled: { icon: 'close', tone: 'neutral' },
};

export const moveLabels: Record<TaskMove, string> = {
  start: 'Start',
  complete: 'Complete',
  block: 'Block',
  cancel: 'Cancel',
  return: 'Return to To do',
  reopen: 'Reopen',
  unblock: 'Unblock',
};

export const priorities = [1, 2, 3, 4, 5] as const;
export const defaultPriority = 3;

const priorityNames: Record<number, string> = {
  1: 'Highest',
  2: 'High',
  3: 'Medium',
  4: 'Low',
  5: 'Lowest',
};

/** For example "1 · Highest". */
export function priorityName(priority: number): string {
  return `${priority} · ${priorityNames[priority] ?? 'Unknown'}`;
}

export function movedMessage(task: Task): string {
  return `${task.key} moved to ${statusLabels[task.status]}.`;
}

export function moveProblem(error: unknown): string {
  return `The task could not be moved. ${error instanceof Error ? error.message : ''}`;
}

export function isOverdue(task: Pick<Task, 'dueDate' | 'status'>): boolean {
  return (
    dueState(task.dueDate, localToday(), !isOpen(task.status)) === 'overdue'
  );
}

export const fieldLabels: Record<string, string> = {
  title: 'Summary',
  description: 'Description',
  priority: 'Priority',
  startDate: 'Start date',
  dueDate: 'Due date',
  project: 'Project',
};

export function statusName(name: string | null): string {
  return statusLabels[name as TaskStatus] ?? name ?? '';
}

/** A short line naming the task, for a project's recent activity. */
export function historySummary(entry: HistoryEntry): string {
  if (entry.kind === 'created') return `Created ${entry.taskKey}`;
  if (entry.kind === 'moved' && entry.move) {
    return `${moveLabels[entry.move]}: ${entry.taskKey} is ${statusName(entry.newValue)}`;
  }
  const field = entry.field ?? '';
  return `${fieldLabels[field] ?? field} of ${entry.taskKey} changed`;
}
