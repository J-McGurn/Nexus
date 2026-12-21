import { getJson, requestJson } from '../../shared/api/http';
import { parsePaged, type Paged } from '../../shared/api/paging';
import {
  asCount,
  asNullableString,
  asOneOf,
  asRecord,
  asString,
} from '../../shared/api/parse';

export type ProjectStatus = 'active' | 'archived';
export type ProjectStatusFilter = ProjectStatus | 'all';
export type ProjectSort = 'name' | 'created' | 'updated';
export type SortDirection = 'asc' | 'desc';

export interface ProjectProgress {
  totalTasks: number;
  completedTasks: number;
  percent: number;
}

export interface Project {
  id: string;
  name: string;
  description: string | null;
  status: ProjectStatus;
  createdUtc: string;
  updatedUtc: string;
  archivedUtc: string | null;
  /** Sent back with an update, so that a change made elsewhere is not overwritten. */
  version: string;
  progress: ProjectProgress;
}

export function parseProject(body: unknown): Project {
  const value = asRecord(body);
  const progress = asRecord(value.progress);
  return {
    id: asString(value.id),
    name: asString(value.name),
    description: asNullableString(value.description),
    status: asOneOf(value.status, ['active', 'archived']),
    createdUtc: asString(value.createdUtc),
    updatedUtc: asString(value.updatedUtc),
    archivedUtc: asNullableString(value.archivedUtc),
    version: asString(value.version),
    progress: {
      totalTasks: asCount(progress.totalTasks),
      completedTasks: asCount(progress.completedTasks),
      percent: asCount(progress.percent),
    },
  };
}

const base = '/api/v1/projects';
const pathOf = (id: string) => `${base}/${encodeURIComponent(id)}`;

export interface ProjectListRequest {
  status: ProjectStatusFilter;
  sort: ProjectSort;
  direction: SortDirection;
  search?: string;
  page?: number;
  pageSize?: number;
}

export function listProjects(
  request: ProjectListRequest,
  signal?: AbortSignal,
): Promise<Paged<Project>> {
  const query = new URLSearchParams({
    status: request.status,
    sort: request.sort,
    direction: request.direction,
  });
  if (request.search) query.set('q', request.search);
  if (request.page && request.page > 1) query.set('page', String(request.page));
  if (request.pageSize) query.set('pageSize', String(request.pageSize));
  return getJson(`${base}?${query}`, parsePaged(parseProject), signal);
}

/** The most projects that a picker offers. */
export const projectOptionLimit = 200;

/** The projects offered where a task is filed: all of them by name, up to the limit. */
export function listProjectOptions(
  signal?: AbortSignal,
): Promise<Paged<Project>> {
  return listProjects(
    {
      status: 'all',
      sort: 'name',
      direction: 'asc',
      pageSize: projectOptionLimit,
    },
    signal,
  );
}

export function getProject(id: string, signal?: AbortSignal): Promise<Project> {
  return getJson(pathOf(id), parseProject, signal);
}

export interface ProjectInput {
  name: string;
  description: string | null;
}

export function createProject(input: ProjectInput): Promise<Project> {
  return requestJson('POST', base, { body: input, parse: parseProject });
}

export function updateProject(
  id: string,
  input: ProjectInput & { version: string },
): Promise<Project> {
  return requestJson('PUT', pathOf(id), { body: input, parse: parseProject });
}

export function setProjectArchived(
  id: string,
  archived: boolean,
): Promise<Project> {
  return requestJson(
    'POST',
    `${pathOf(id)}/${archived ? 'archive' : 'unarchive'}`,
    { parse: parseProject },
  );
}

export function deleteProject(id: string): Promise<void> {
  return requestJson('DELETE', pathOf(id), { parse: () => undefined });
}

export function progressText(progress: ProjectProgress): string {
  if (progress.totalTasks === 0) return 'No tasks yet (0%)';
  const noun = progress.totalTasks === 1 ? 'task' : 'tasks';
  return `${progress.completedTasks} of ${progress.totalTasks} ${noun} completed (${progress.percent}%)`;
}
