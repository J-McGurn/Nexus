import { getJson, requestJson } from '../../shared/api/http';
import { parsePaged, type Paged } from '../../shared/api/paging';
import {
  asNullableString,
  asOneOf,
  asRecord,
  asString,
} from '../../shared/api/parse';
import { localToday } from '../../shared/dates';
import type { SortDirection } from '../projects/api';

export type TaskStatus = 'open' | 'completed';
export type TaskStatusFilter = TaskStatus | 'all';
export type TaskPriority = 'none' | 'low' | 'medium' | 'high';
export type DueWindow = 'overdue' | 'today' | 'upcoming' | 'none';
export type TaskSort = 'created' | 'title' | 'dueDate' | 'priority';

export const priorities: readonly TaskPriority[] = [
  'none',
  'low',
  'medium',
  'high',
];

export const priorityLabels: Record<TaskPriority, string> = {
  none: 'None',
  low: 'Low',
  medium: 'Medium',
  high: 'High',
};

export interface Task {
  id: string;
  title: string;
  description: string | null;
  status: TaskStatus;
  priority: TaskPriority;
  /** `YYYY-MM-DD`, or null. */
  dueDate: string | null;
  projectId: string | null;
  projectName: string | null;
  completedUtc: string | null;
  createdUtc: string;
  updatedUtc: string;
  version: string;
}

export function parseTask(body: unknown): Task {
  const value = asRecord(body);
  return {
    id: asString(value.id),
    title: asString(value.title),
    description: asNullableString(value.description),
    status: asOneOf(value.status, ['open', 'completed']),
    priority: asOneOf(value.priority, priorities),
    dueDate: asNullableString(value.dueDate),
    projectId: asNullableString(value.projectId),
    projectName: asNullableString(value.projectName),
    completedUtc: asNullableString(value.completedUtc),
    createdUtc: asString(value.createdUtc),
    updatedUtc: asString(value.updatedUtc),
    version: asString(value.version),
  };
}

const base = '/api/v1/tasks';
const pathOf = (id: string) => `${base}/${encodeURIComponent(id)}`;

export interface TaskListRequest {
  status: TaskStatusFilter;
  /** A project's identifier, or `none` for tasks without one. */
  projectId?: string;
  priority?: TaskPriority;
  due?: DueWindow;
  search?: string;
  sort?: TaskSort;
  direction?: SortDirection;
  page?: number;
  pageSize?: number;
}

export function listTasks(
  request: TaskListRequest,
  signal?: AbortSignal,
): Promise<Paged<Task>> {
  const query = new URLSearchParams({ status: request.status });
  if (request.projectId) query.set('projectId', request.projectId);
  if (request.priority) query.set('priority', request.priority);
  if (request.due) {
    query.set('due', request.due);
    // Worked out for each request, so that a page left open past midnight does not ask about yesterday.
    if (request.due !== 'none') query.set('today', localToday());
  }
  if (request.search) query.set('q', request.search);
  if (request.sort) query.set('sort', request.sort);
  if (request.direction) query.set('direction', request.direction);
  if (request.page && request.page > 1) query.set('page', String(request.page));
  if (request.pageSize) query.set('pageSize', String(request.pageSize));
  return getJson(`${base}?${query}`, parsePaged(parseTask), signal);
}

export function getTask(id: string, signal?: AbortSignal): Promise<Task> {
  return getJson(pathOf(id), parseTask, signal);
}

export interface TaskInput {
  title: string;
  description: string | null;
  projectId: string | null;
  priority: TaskPriority;
  dueDate: string | null;
}

export function createTask(input: TaskInput): Promise<Task> {
  return requestJson('POST', base, { body: input, parse: parseTask });
}

export function updateTask(
  id: string,
  input: TaskInput & { version: string },
): Promise<Task> {
  return requestJson('PUT', pathOf(id), { body: input, parse: parseTask });
}

export function setTaskCompleted(
  id: string,
  completed: boolean,
): Promise<Task> {
  return requestJson(
    'POST',
    `${pathOf(id)}/${completed ? 'complete' : 'reopen'}`,
    { parse: parseTask },
  );
}

export function deleteTask(id: string): Promise<void> {
  return requestJson('DELETE', pathOf(id), { parse: () => undefined });
}
