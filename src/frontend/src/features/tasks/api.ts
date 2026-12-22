import { getJson, requestJson } from '../../shared/api/http';
import { parsePaged, type Paged } from '../../shared/api/paging';
import {
  asCount,
  asNullableString,
  asOneOf,
  asRecord,
  asString,
} from '../../shared/api/parse';
import { localToday } from '../../shared/dates';
import type { SortDirection } from '../projects/api';

export const taskStatuses = [
  'toDo',
  'inProgress',
  'blocked',
  'done',
  'cancelled',
] as const;
export type TaskStatus = (typeof taskStatuses)[number];
/** `open` is to do, in progress and blocked. */
export type TaskStatusFilter = TaskStatus | 'open' | 'all';

export const taskMoves = [
  'start',
  'complete',
  'block',
  'cancel',
  'return',
  'reopen',
  'unblock',
] as const;
export type TaskMove = (typeof taskMoves)[number];

export type DueWindow = 'overdue' | 'today' | 'upcoming' | 'none' | 'attention';
export type TaskSort =
  'key' | 'title' | 'status' | 'priority' | 'dueDate' | 'project' | 'created';

/** A move the server allows from the task's current status. The client never decides this itself. */
export interface AllowedMove {
  move: TaskMove;
  to: TaskStatus;
  control: 'next' | 'previous' | 'more';
  needsReason: boolean;
}

export interface Task {
  id: string;
  /** Such as `WEB-3`. It never changes. */
  key: string;
  title: string;
  description: string | null;
  status: TaskStatus;
  /** Why it is blocked or cancelled. */
  statusReason: string | null;
  /** 1 is the highest and 5 the lowest. */
  priority: number;
  /** `YYYY-MM-DD`, or null. */
  startDate: string | null;
  dueDate: string | null;
  projectId: string | null;
  projectName: string | null;
  completedUtc: string | null;
  createdUtc: string;
  updatedUtc: string;
  version: string;
  moves: AllowedMove[];
}

export function isOpen(status: TaskStatus): boolean {
  return status !== 'done' && status !== 'cancelled';
}

function parseList<T>(value: unknown, item: (entry: unknown) => T): T[] {
  if (!Array.isArray(value)) throw new Error('A list is missing.');
  return value.map(item);
}

function parseAllowedMove(body: unknown): AllowedMove {
  const value = asRecord(body);
  return {
    move: asOneOf(value.move, taskMoves),
    to: asOneOf(value.to, taskStatuses),
    control: asOneOf(value.control, ['next', 'previous', 'more']),
    needsReason: value.needsReason === true,
  };
}

export function parseTask(body: unknown): Task {
  const value = asRecord(body);
  return {
    id: asString(value.id),
    key: asString(value.key),
    title: asString(value.title),
    description: asNullableString(value.description),
    status: asOneOf(value.status, taskStatuses),
    statusReason: asNullableString(value.statusReason),
    priority: asCount(value.priority),
    startDate: asNullableString(value.startDate),
    dueDate: asNullableString(value.dueDate),
    projectId: asNullableString(value.projectId),
    projectName: asNullableString(value.projectName),
    completedUtc: asNullableString(value.completedUtc),
    createdUtc: asString(value.createdUtc),
    updatedUtc: asString(value.updatedUtc),
    version: asString(value.version),
    moves: parseList(value.moves, parseAllowedMove),
  };
}

const base = '/api/v1/tasks';
const pathOf = (id: string) => `${base}/${encodeURIComponent(id)}`;

export interface TaskListRequest {
  status: TaskStatusFilter;
  /** A project's identifier, or `none` for tasks without one. */
  projectId?: string;
  due?: DueWindow;
  search?: string;
  /** Without one the server's default order applies: priority, due date, key. */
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
  if (request.due) {
    query.set('due', request.due);
    // Worked out for each request, so that a page left open past midnight does not ask about yesterday.
    if (request.due !== 'none') query.set('today', localToday());
  }
  if (request.search) query.set('q', request.search);
  if (request.sort) {
    query.set('sort', request.sort);
    query.set('direction', request.direction ?? 'asc');
  }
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
  priority: number;
  startDate: string | null;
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

export function moveTask(
  id: string,
  move: TaskMove,
  reason?: string,
): Promise<Task> {
  return requestJson('POST', `${pathOf(id)}/moves`, {
    body: { move, reason: reason ?? null },
    parse: parseTask,
  });
}

export function deleteTask(id: string): Promise<void> {
  return requestJson('DELETE', pathOf(id), { parse: () => undefined });
}

export interface HistoryEntry {
  id: string;
  taskId: string;
  taskKey: string;
  taskTitle: string;
  kind: 'created' | 'edited' | 'moved';
  field: string | null;
  oldValue: string | null;
  newValue: string | null;
  move: TaskMove | null;
  reason: string | null;
  projectName: string | null;
  priority: number | null;
  occurredUtc: string;
}

export interface Comment {
  id: string;
  text: string;
  createdUtc: string;
  editedUtc: string | null;
  version: string;
}

export type FeedEntry =
  | { type: 'comment'; comment: Comment }
  | { type: 'change'; change: HistoryEntry };

export function parseHistoryEntry(body: unknown): HistoryEntry {
  const value = asRecord(body);
  return {
    id: asString(value.id),
    taskId: asString(value.taskId),
    taskKey: asString(value.taskKey),
    taskTitle: asString(value.taskTitle),
    kind: asOneOf(value.kind, ['created', 'edited', 'moved']),
    field: asNullableString(value.field),
    oldValue: asNullableString(value.oldValue),
    newValue: asNullableString(value.newValue),
    move: value.move === null ? null : asOneOf(value.move, taskMoves),
    reason: asNullableString(value.reason),
    projectName: asNullableString(value.projectName),
    priority: value.priority === null ? null : asCount(value.priority),
    occurredUtc: asString(value.occurredUtc),
  };
}

export function parseComment(body: unknown): Comment {
  const value = asRecord(body);
  return {
    id: asString(value.id),
    text: asString(value.text),
    createdUtc: asString(value.createdUtc),
    editedUtc: asNullableString(value.editedUtc),
    version: asString(value.version),
  };
}

function parseFeedEntry(body: unknown): FeedEntry {
  const value = asRecord(body);
  const type = asOneOf(value.type, ['comment', 'change']);
  return type === 'comment'
    ? { type, comment: parseComment(value.comment) }
    : { type, change: parseHistoryEntry(value.change) };
}

export const activityPageSize = 20;

function paged(path: string, page: number, pageSize: number) {
  return `${path}?page=${page}&pageSize=${pageSize}`;
}

export function getFeed(id: string, page: number, signal?: AbortSignal) {
  return getJson(
    paged(`${pathOf(id)}/feed`, page, activityPageSize),
    parsePaged(parseFeedEntry),
    signal,
  );
}

export function getHistory(id: string, page: number, signal?: AbortSignal) {
  return getJson(
    paged(`${pathOf(id)}/history`, page, activityPageSize),
    parsePaged(parseHistoryEntry),
    signal,
  );
}

export function getComments(id: string, page: number, signal?: AbortSignal) {
  return getJson(
    paged(`${pathOf(id)}/comments`, page, activityPageSize),
    parsePaged(parseComment),
    signal,
  );
}

export function getProjectActivity(
  projectId: string,
  pageSize: number,
  signal?: AbortSignal,
) {
  return getJson(
    paged(
      `/api/v1/projects/${encodeURIComponent(projectId)}/activity`,
      1,
      pageSize,
    ),
    parsePaged(parseHistoryEntry),
    signal,
  );
}

export function addComment(taskId: string, text: string): Promise<Comment> {
  return requestJson('POST', `${pathOf(taskId)}/comments`, {
    body: { text },
    parse: parseComment,
  });
}

export function editComment(
  taskId: string,
  comment: Comment,
  text: string,
): Promise<Comment> {
  return requestJson(
    'PUT',
    `${pathOf(taskId)}/comments/${encodeURIComponent(comment.id)}`,
    { body: { text, version: comment.version }, parse: parseComment },
  );
}

export function deleteComment(
  taskId: string,
  commentId: string,
): Promise<void> {
  return requestJson(
    'DELETE',
    `${pathOf(taskId)}/comments/${encodeURIComponent(commentId)}`,
    { parse: () => undefined },
  );
}
