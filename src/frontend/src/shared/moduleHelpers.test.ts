import { afterEach, describe, expect, it, vi } from 'vitest';
import { listTasks, parseTask } from '../features/tasks/api';
import { parseProject, progressText } from '../features/projects/api';
import { jsonResponse } from '../test/responses';
import { toFormFailure } from './api/formErrors';
import { ApiError } from './api/http';
import { parsePaged, totalPages } from './api/paging';
import { dueState, formatDate, localToday } from './dates';
import { changeParams, readChoice, readPage } from './listParams';

const project = {
  id: 'p',
  name: 'Name',
  description: null,
  status: 'active',
  createdUtc: '2026-01-01T00:00:00Z',
  updatedUtc: '2026-01-01T00:00:00Z',
  archivedUtc: null,
  version: '1',
  progress: { totalTasks: 0, completedTasks: 0, percent: 0 },
  keyPrefix: 'NAM',
  keyPrefixLocked: false,
  targetDate: null,
  statusCounts: { toDo: 0, inProgress: 0, blocked: 0, done: 0, cancelled: 0 },
  kpis: null,
};
const task = {
  id: 't',
  key: 'NAM-1',
  title: 'Title',
  description: null,
  status: 'toDo',
  statusReason: null,
  priority: 3,
  startDate: null,
  dueDate: null,
  projectId: null,
  projectName: null,
  completedUtc: null,
  createdUtc: '2026-01-01T00:00:00Z',
  updatedUtc: '2026-01-01T00:00:00Z',
  version: '1',
  moves: [
    { move: 'start', to: 'inProgress', control: 'next', needsReason: false },
  ],
};

describe('response parsers', () => {
  it('accept the shape the API sends', () => {
    expect(parseProject(project)).toEqual(project);
    expect(parseTask(task)).toEqual(task);
    expect(
      parsePaged(parseTask)({
        items: [task],
        page: 1,
        pageSize: 50,
        totalCount: 1,
      }),
    ).toEqual({ items: [task], page: 1, pageSize: 50, totalCount: 1 });
  });

  it.each([
    null,
    [],
    'text',
    { ...project, name: 3 },
    { ...project, status: 'deleted' },
    { ...project, version: 12 },
    { ...project, progress: null },
    { ...project, progress: { totalTasks: -1 } },
    { ...project, statusCounts: null },
    { ...project, kpis: {} },
    { ...project, kpis: [{ key: 'a' }] },
  ])('refuse a project of the wrong shape: %j', (body) => {
    expect(() => parseProject(body)).toThrow();
  });

  it.each([
    { ...task, status: 'open' },
    { ...task, priority: 'high' },
    { ...task, key: 1 },
    { ...task, moves: null },
    { ...task, moves: [{ move: 'jump', to: 'done', control: 'next' }] },
    { ...task, dueDate: 20260101 },
    { ...task, title: undefined },
  ])('refuse a task of the wrong shape: %j', (body) => {
    expect(() => parseTask(body)).toThrow();
  });

  it.each([
    {},
    { items: {}, page: 1, pageSize: 1, totalCount: 0 },
    { items: [{}], page: 1, pageSize: 1, totalCount: 0 },
    { items: [], page: 1, pageSize: 1 },
  ])('refuse a page of the wrong shape: %j', (body) => {
    expect(() => parsePaged(parseTask)(body)).toThrow();
  });

  it('count pages, with at least one', () => {
    expect(totalPages({ totalCount: 0, pageSize: 50 })).toBe(1);
    expect(totalPages({ totalCount: 50, pageSize: 50 })).toBe(1);
    expect(totalPages({ totalCount: 51, pageSize: 50 })).toBe(2);
  });

  it('put progress into words', () => {
    expect(progressText(project.progress)).toBe('No tasks yet (0%)');
    expect(
      progressText({ totalTasks: 1, completedTasks: 1, percent: 100 }),
    ).toBe('1 of 1 task completed (100%)');
    expect(
      progressText({ totalTasks: 5, completedTasks: 2, percent: 40 }),
    ).toBe('2 of 5 tasks completed (40%)');
  });
});

describe('dates', () => {
  afterEach(() => vi.unstubAllEnvs());

  it.each(['UTC', 'Pacific/Auckland', 'America/Los_Angeles', 'Asia/Kolkata'])(
    'takes today from the local date parts either side of midnight in %s',
    (zone) => {
      vi.stubEnv('TZ', zone);

      expect(localToday(new Date(2026, 11, 31, 23, 59, 59))).toBe('2026-12-31');
      expect(localToday(new Date(2027, 0, 1, 0, 0, 1))).toBe('2027-01-01');
      expect(localToday(new Date(2026, 2, 5, 12))).toBe('2026-03-05');
    },
  );

  it.each(['Pacific/Kiritimati', 'Pacific/Pago_Pago', 'UTC'])(
    'never moves a date-only value by a day in %s',
    (zone) => {
      vi.stubEnv('TZ', zone);
      const expected = new Intl.DateTimeFormat(undefined, {
        day: 'numeric',
        month: 'short',
        year: 'numeric',
        timeZone: 'UTC',
      }).format(new Date(Date.UTC(2026, 11, 31)));

      expect(formatDate('2026-12-31')).toBe(expected);
      expect(formatDate('2026-12-31')).toContain('31');
    },
  );

  it('says whether an open task is overdue or due today', () => {
    expect(dueState('2026-01-01', '2026-01-02', false)).toBe('overdue');
    expect(dueState('2026-01-02', '2026-01-02', false)).toBe('today');
    expect(dueState('2026-01-03', '2026-01-02', false)).toBeNull();
    expect(dueState(null, '2026-01-02', false)).toBeNull();
    expect(dueState('2026-01-01', '2026-01-02', true)).toBeNull();
  });
});

describe('the today sent with a due window', () => {
  afterEach(() => vi.useRealTimers());

  it('is worked out for each request, and only for the windows that need it', async () => {
    const paths: string[] = [];
    vi.stubGlobal(
      'fetch',
      vi.fn((path: string) => {
        paths.push(path);
        return Promise.resolve(
          jsonResponse({ items: [], page: 1, pageSize: 50, totalCount: 0 }),
        );
      }),
    );
    vi.useFakeTimers({ toFake: ['Date'] });

    vi.setSystemTime(new Date(2026, 5, 30, 23, 59));
    await listTasks({ status: 'open', due: 'today' });
    vi.setSystemTime(new Date(2026, 6, 1, 0, 1));
    await listTasks({ status: 'open', due: 'today' });
    await listTasks({ status: 'open', due: 'none' });
    await listTasks({ status: 'open' });

    const todays = paths.map((path) =>
      new URL(path, 'http://x').searchParams.get('today'),
    );
    expect(todays).toEqual(['2026-06-30', '2026-07-01', null, null]);
  });
});

describe('list parameters', () => {
  const params = new URLSearchParams('status=archived&page=3&q=x');

  it('fall back on anything that is not an allowed value', () => {
    expect(readChoice(params, 'status', ['active', 'archived'], 'active')).toBe(
      'archived',
    );
    expect(readChoice(params, 'status', ['open'], 'open')).toBe('open');
    expect(readChoice(params, 'sort', ['name'], 'name')).toBe('name');
    expect(readPage(params)).toBe(3);
    for (const page of ['0', '-1', '1.5', 'x', '', '9999999999']) {
      expect(readPage(new URLSearchParams({ page }))).toBe(1);
    }
  });

  it('go back to the first page when anything but the page changes', () => {
    expect(changeParams(params, { q: 'y' }).toString()).toBe(
      'status=archived&q=y',
    );
    expect(changeParams(params, { status: null, q: '' }).toString()).toBe('');
    expect(changeParams(params, { page: '4' }).toString()).toBe(
      'status=archived&page=4&q=x',
    );
  });
});

describe('form failures', () => {
  it('put field messages on their fields and everything else on the form', () => {
    const error = new ApiError('One or more validation errors.', 400, {
      fieldErrors: { name: ['Enter a name.'], version: ['Not valid.'] },
    });

    expect(toFormFailure(error, ['name'])).toEqual({
      fields: { name: 'Enter a name.' },
      form: 'Not valid.',
      conflict: false,
    });
  });

  it('recognise a conflict, and describe any other failure', () => {
    expect(
      toFormFailure(
        new ApiError('x', 409, { code: 'concurrency_conflict' }),
        [],
      ).conflict,
    ).toBe(true);
    expect(toFormFailure(new ApiError('Unreachable.'), []).form).toBe(
      'Unreachable.',
    );
    expect(toFormFailure(new Error('boom'), []).form).toBe(
      'Something went wrong.',
    );
  });
});
