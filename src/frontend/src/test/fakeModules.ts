import { jsonResponse } from './responses';

/** The project and task routes of the fake API, with the same rules as the real ones. */

export type FakeStatus =
  'toDo' | 'inProgress' | 'blocked' | 'done' | 'cancelled';

export interface FakeProject {
  id: string;
  ownerId: string;
  name: string;
  description: string | null;
  status: 'active' | 'archived';
  keyPrefix: string;
  targetDate: string | null;
  createdUtc: string;
  updatedUtc: string;
  archivedUtc: string | null;
  version: string;
}

export interface FakeTask {
  id: string;
  ownerId: string;
  key: string;
  title: string;
  description: string | null;
  status: FakeStatus;
  statusBeforeBlock: FakeStatus | null;
  statusReason: string | null;
  priority: number;
  startDate: string | null;
  dueDate: string | null;
  projectId: string | null;
  completedUtc: string | null;
  createdUtc: string;
  updatedUtc: string;
  version: string;
}

export interface FakeHistory {
  id: string;
  ownerId: string;
  taskId: string;
  kind: 'created' | 'edited' | 'moved';
  field: string | null;
  oldValue: string | null;
  newValue: string | null;
  move: string | null;
  reason: string | null;
  projectName: string | null;
  priority: number | null;
  occurredUtc: string;
}

export interface FakeComment {
  id: string;
  ownerId: string;
  taskId: string;
  text: string;
  createdUtc: string;
  editedUtc: string | null;
  version: string;
}

const statusOrder: FakeStatus[] = [
  'toDo',
  'inProgress',
  'blocked',
  'done',
  'cancelled',
];
const openStatuses: FakeStatus[] = ['toDo', 'inProgress', 'blocked'];

interface Move {
  move: string;
  to: FakeStatus;
  control: 'next' | 'previous' | 'more';
  needsReason: boolean;
}

const move = (
  name: string,
  to: FakeStatus,
  control: Move['control'],
  needsReason = false,
): Move => ({ move: name, to, control, needsReason });
const block = move('block', 'blocked', 'more', true);
const cancel = move('cancel', 'cancelled', 'more', true);

export function movesFor(task: FakeTask): Move[] {
  switch (task.status) {
    case 'toDo':
      return [move('start', 'inProgress', 'next'), block, cancel];
    case 'inProgress':
      return [
        move('complete', 'done', 'next'),
        move('return', 'toDo', 'previous'),
        block,
        cancel,
      ];
    case 'blocked':
      return [
        move('unblock', task.statusBeforeBlock ?? 'toDo', 'previous'),
        cancel,
      ];
    case 'done':
      return [move('reopen', 'inProgress', 'previous')];
    case 'cancelled':
      return [move('reopen', 'toDo', 'previous')];
  }
}

function problem(status: number, title: string, extra: object = {}): Response {
  return jsonResponse(
    { title, status, ...extra },
    { status },
    'application/problem+json',
  );
}

/** The API never tells the client who owns a record. */
function withoutOwner<T extends { ownerId: string }>(record: T) {
  const copy: Partial<T> = { ...record };
  delete copy.ownerId;
  return copy;
}

const notFound = () => problem(404, 'Not Found');
const invalid = (field: string, message: string) =>
  problem(400, 'One or more validation errors occurred.', {
    errors: { [field]: [message] },
  });
const conflict = () =>
  problem(409, 'The record was changed elsewhere', {
    code: 'concurrency_conflict',
    detail: 'Reload it to see the latest version, then try again.',
  });

const addDays = (date: string, days: number) =>
  new Date(Date.parse(`${date}T00:00:00Z`) + days * 86_400_000)
    .toISOString()
    .slice(0, 10);

export class FakeModules {
  projects: FakeProject[] = [];
  tasks: FakeTask[] = [];
  history: FakeHistory[] = [];
  comments: FakeComment[] = [];
  private sequence = 0;
  private numbers = new Map<string, number>();

  /** Unique, increasing timestamps, so that "newest first" is predictable. */
  private stamp(): string {
    this.sequence += 1;
    return new Date(
      Date.UTC(2026, 0, 1, 12) + this.sequence * 1000,
    ).toISOString();
  }

  private nextId(): string {
    this.sequence += 1;
    return `00000000-0000-4000-8000-${String(this.sequence).padStart(12, '0')}`;
  }

  private nextVersion(): string {
    this.sequence += 1;
    return String(this.sequence);
  }

  private nextKey(ownerId: string, projectId: string | null): string {
    const prefix =
      this.projects.find((project) => project.id === projectId)?.keyPrefix ??
      'TASK';
    const space = `${ownerId}:${prefix}`;
    const number = (this.numbers.get(space) ?? 0) + 1;
    this.numbers.set(space, number);
    return `${prefix}-${number}`;
  }

  private freePrefix(ownerId: string, name: string): string {
    const stem =
      name
        .trim()
        .split(/\s+/)[0]!
        .replace(/[^a-z]/gi, '')
        .slice(0, 3)
        .toUpperCase() || 'PRJ';
    const taken = new Set(
      this.projects
        .filter((project) => project.ownerId === ownerId)
        .map((project) => project.keyPrefix),
    );
    let candidate = stem.length < 2 ? 'PRJ' : stem;
    for (let n = 2; taken.has(candidate) || candidate === 'TASK'; n += 1) {
      candidate = `${stem}${n}`;
    }
    return candidate;
  }

  addProject(
    ownerId: string,
    values: Partial<FakeProject> & { name: string },
  ): FakeProject {
    const now = this.stamp();
    const project: FakeProject = {
      id: this.nextId(),
      ownerId,
      description: null,
      status: 'active',
      keyPrefix: this.freePrefix(ownerId, values.name),
      targetDate: null,
      createdUtc: now,
      updatedUtc: now,
      archivedUtc: null,
      version: this.nextVersion(),
      ...values,
    };
    if (project.status === 'archived') project.archivedUtc ??= now;
    this.projects.push(project);
    return project;
  }

  addTask(
    ownerId: string,
    values: Partial<FakeTask> & { title: string },
  ): FakeTask {
    const now = this.stamp();
    const task: FakeTask = {
      id: this.nextId(),
      ownerId,
      key: this.nextKey(ownerId, values.projectId ?? null),
      description: null,
      status: 'toDo',
      statusBeforeBlock: null,
      statusReason: null,
      priority: 3,
      startDate: null,
      dueDate: null,
      projectId: null,
      completedUtc: null,
      createdUtc: now,
      updatedUtc: now,
      version: this.nextVersion(),
      ...values,
    };
    if (task.status === 'done') task.completedUtc ??= now;
    this.tasks.push(task);
    this.record(task, {
      kind: 'created',
      newValue: task.title,
      priority: task.priority,
      projectName: this.projectName(task.projectId),
    });
    return task;
  }

  /** As if the record had been saved somewhere else. */
  touch(record: FakeProject | FakeTask | FakeComment) {
    record.version = this.nextVersion();
    if ('updatedUtc' in record) record.updatedUtc = this.stamp();
  }

  private record(task: FakeTask, values: Partial<FakeHistory>) {
    this.history.push({
      id: this.nextId(),
      ownerId: task.ownerId,
      taskId: task.id,
      kind: 'edited',
      field: null,
      oldValue: null,
      newValue: null,
      move: null,
      reason: null,
      projectName: null,
      priority: null,
      occurredUtc: this.stamp(),
      ...values,
    });
  }

  private projectName(projectId: string | null): string | null {
    return (
      this.projects.find((project) => project.id === projectId)?.name ?? null
    );
  }

  handle(
    owner: string,
    method: string,
    url: URL,
    body: Record<string, unknown>,
  ): Response {
    const [, , , module, id, action, child] = url.pathname.split('/');
    if (module === 'projects') {
      return this.handleProjects(owner, method, url, body, id, action);
    }
    if (module === 'tasks') {
      return this.handleTasks(owner, method, url, body, id, action, child);
    }
    return notFound();
  }

  private counts(projectId: string) {
    const counts = {
      toDo: 0,
      inProgress: 0,
      blocked: 0,
      done: 0,
      cancelled: 0,
    };
    for (const task of this.tasks) {
      if (task.projectId === projectId) counts[task.status] += 1;
    }
    return counts;
  }

  private figures(project: FakeProject, today: string) {
    const tasks = this.tasks.filter((task) => task.projectId === project.id);
    const live = tasks.filter((task) => task.status !== 'cancelled');
    const done = live.filter((task) => task.status === 'done').length;
    const open = tasks.filter((task) => openStatuses.includes(task.status));
    const late = open.filter((task) => task.dueDate && task.dueDate < today);
    const soon = open.filter(
      (task) =>
        task.dueDate &&
        task.dueDate >= today &&
        task.dueDate <= addDays(today, 6),
    );
    return [
      {
        key: 'progress',
        title: 'Progress',
        format: 'percent',
        value: live.length ? Math.floor((100 * done) / live.length) : 0,
        detail: live.length
          ? `${done} of ${live.length} ${live.length === 1 ? 'task' : 'tasks'} done`
          : 'No tasks yet',
      },
      {
        key: 'overdue',
        title: 'Overdue',
        format: 'count',
        value: late.length,
        detail: late.length
          ? `Oldest ${Math.round((Date.parse(today) - Math.min(...late.map((task) => Date.parse(task.dueDate!)))) / 86_400_000)} days late`
          : 'Nothing overdue',
      },
      {
        key: 'dueSoon',
        title: 'Due in 7 days',
        format: 'count',
        value: soon.length,
        detail: `${soon.filter((task) => task.priority <= 2).length} at P1 or P2`,
      },
    ];
  }

  private projectResponse(project: FakeProject, today?: string | null) {
    const counts = this.counts(project.id);
    const total =
      counts.toDo + counts.inProgress + counts.blocked + counts.done;
    return {
      ...withoutOwner(project),
      keyPrefixLocked: this.numbers.has(
        `${project.ownerId}:${project.keyPrefix}`,
      ),
      progress: {
        totalTasks: total,
        completedTasks: counts.done,
        percent: total ? Math.floor((100 * counts.done) / total) : 0,
      },
      statusCounts: counts,
      kpis: today ? this.figures(project, today) : null,
    };
  }

  private taskResponse(task: FakeTask) {
    const copy = withoutOwner(task) as Partial<FakeTask>;
    delete copy.statusBeforeBlock;
    return {
      ...copy,
      projectName: this.projectName(task.projectId),
      moves: movesFor(task),
    };
  }

  private historyResponse(entry: FakeHistory) {
    const task = this.tasks.find((candidate) => candidate.id === entry.taskId)!;
    return {
      ...withoutOwner(entry),
      taskKey: task.key,
      taskTitle: task.title,
    };
  }

  private page<T>(url: URL, records: T[], map: (record: T) => unknown) {
    const page = Number(url.searchParams.get('page') ?? 1);
    const pageSize = Number(url.searchParams.get('pageSize') ?? 50);
    return jsonResponse({
      items: records.slice((page - 1) * pageSize, page * pageSize).map(map),
      page,
      pageSize,
      totalCount: records.length,
    });
  }

  private handleProjects(
    owner: string,
    method: string,
    url: URL,
    body: Record<string, unknown>,
    id?: string,
    action?: string,
  ): Response {
    const mine = this.projects.filter((project) => project.ownerId === owner);
    if (!id && method === 'GET') {
      const status = url.searchParams.get('status') ?? 'active';
      const search = url.searchParams.get('q')?.toLowerCase();
      const sort = url.searchParams.get('sort') ?? 'name';
      const sign = url.searchParams.get('direction') === 'desc' ? -1 : 1;
      const key = (project: FakeProject) =>
        sort === 'created'
          ? project.createdUtc
          : sort === 'updated'
            ? project.updatedUtc
            : project.name.toLowerCase();
      const found = mine
        .filter((project) => status === 'all' || project.status === status)
        .filter(
          (project) => !search || project.name.toLowerCase().includes(search),
        )
        .sort((a, b) => sign * key(a).localeCompare(key(b)));
      return this.page(url, found, (project) => this.projectResponse(project));
    }
    if (id === 'key-suggestion') {
      return jsonResponse({
        prefix: this.freePrefix(owner, url.searchParams.get('name') ?? ''),
      });
    }

    const name = String(body.name ?? '').trim();
    const description = (body.description as string | null) ?? null;
    const prefix = body.keyPrefix ? String(body.keyPrefix).toUpperCase() : null;
    const targetDate = (body.targetDate as string | null) ?? null;
    const taken = (other?: FakeProject) =>
      prefix !== null &&
      mine.some((project) => project !== other && project.keyPrefix === prefix);
    if (!id && method === 'POST') {
      if (!name) return invalid('name', 'Enter a name.');
      if (taken()) {
        return invalid('keyPrefix', 'That prefix is already used.');
      }
      const project = this.addProject(owner, {
        name,
        description,
        targetDate,
        ...(prefix ? { keyPrefix: prefix } : {}),
      });
      return jsonResponse(this.projectResponse(project), { status: 201 });
    }

    const project = mine.find((candidate) => candidate.id === id);
    if (!project) return notFound();
    if (action === 'target-date') {
      if (body.version !== project.version) return conflict();
      project.targetDate = String(body.targetDate);
      this.touch(project);
      return jsonResponse(this.projectResponse(project));
    }
    if (action === 'activity') {
      const entries = this.history
        .filter((entry) =>
          this.tasks.some(
            (task) => task.id === entry.taskId && task.projectId === id,
          ),
        )
        .reverse();
      return this.page(url, entries, (entry) => this.historyResponse(entry));
    }
    if (method === 'GET') {
      return jsonResponse(
        this.projectResponse(project, url.searchParams.get('today')),
      );
    }
    if (method === 'DELETE') {
      for (const task of this.tasks) {
        if (task.projectId === project.id) {
          this.record(task, { field: 'project', oldValue: project.name });
          task.projectId = null;
          this.touch(task);
        }
      }
      this.projects = this.projects.filter((other) => other !== project);
      return new Response(null, { status: 204 });
    }
    if (method === 'PUT') {
      if (!name) return invalid('name', 'Enter a name.');
      if (body.version !== project.version) return conflict();
      if (taken(project)) {
        return invalid('keyPrefix', 'That prefix is already used.');
      }
      Object.assign(project, {
        name,
        description,
        targetDate,
        keyPrefix: prefix ?? project.keyPrefix,
      });
      this.touch(project);
    } else {
      const status = action === 'archive' ? 'archived' : 'active';
      if (project.status !== status) {
        this.touch(project);
        project.status = status;
        project.archivedUtc = status === 'archived' ? project.updatedUtc : null;
      }
    }
    return jsonResponse(this.projectResponse(project));
  }

  private handleTasks(
    owner: string,
    method: string,
    url: URL,
    body: Record<string, unknown>,
    id?: string,
    action?: string,
    child?: string,
  ): Response {
    const mine = this.tasks.filter((task) => task.ownerId === owner);
    if (!id && method === 'GET') return this.listTasks(url, mine);

    const title = String(body.title ?? '').trim();
    const projectId = (body.projectId as string | null) ?? null;
    const values = {
      title,
      description: (body.description as string | null) ?? null,
      projectId,
      priority: (body.priority as number | null) ?? 3,
      startDate: (body.startDate as string | null) ?? null,
      dueDate: (body.dueDate as string | null) ?? null,
    };
    const validate = () =>
      !title
        ? invalid('title', 'Enter a title.')
        : projectId !== null &&
            !this.projects.some(
              (project) =>
                project.id === projectId && project.ownerId === owner,
            )
          ? invalid('projectId', 'Choose one of your projects.')
          : null;

    if (!id && method === 'POST') {
      return (
        validate() ??
        jsonResponse(this.taskResponse(this.addTask(owner, values)), {
          status: 201,
        })
      );
    }

    const task = mine.find((candidate) => candidate.id === id);
    if (!task) return notFound();
    if (action === 'comments') {
      return this.handleComments(task, method, url, body, child);
    }
    if (action === 'history' || action === 'feed') {
      return this.activity(task, action, url);
    }
    if (action === 'moves') return this.move(task, body);
    if (action === 'due-date') {
      if (body.version !== task.version) return conflict();
      const dueDate = String(body.dueDate);
      if (task.startDate && dueDate < task.startDate) {
        return invalid(
          'dueDate',
          'The due date must be on or after the start date.',
        );
      }
      this.record(task, {
        field: 'dueDate',
        oldValue: task.dueDate,
        newValue: dueDate,
      });
      task.dueDate = dueDate;
      this.touch(task);
      return jsonResponse(this.taskResponse(task));
    }
    if (method === 'GET') return jsonResponse(this.taskResponse(task));
    if (method === 'DELETE') {
      this.tasks = this.tasks.filter((other) => other !== task);
      this.history = this.history.filter((entry) => entry.taskId !== task.id);
      this.comments = this.comments.filter(
        (comment) => comment.taskId !== task.id,
      );
      return new Response(null, { status: 204 });
    }

    const failure = validate();
    if (failure) return failure;
    if (body.version !== task.version) return conflict();
    for (const [field, before, after] of [
      ['title', task.title, values.title],
      ['description', task.description, values.description],
      ['priority', String(task.priority), String(values.priority)],
      ['startDate', task.startDate, values.startDate],
      ['dueDate', task.dueDate, values.dueDate],
      [
        'project',
        this.projectName(task.projectId),
        this.projectName(values.projectId),
      ],
    ] as const) {
      if (before !== after) {
        this.record(task, { field, oldValue: before, newValue: after });
      }
    }
    Object.assign(task, values);
    this.touch(task);
    return jsonResponse(this.taskResponse(task));
  }

  private move(task: FakeTask, body: Record<string, unknown>): Response {
    const allowed = movesFor(task).find((entry) => entry.move === body.move);
    if (!allowed) {
      return problem(409, 'The request does not fit the record as it is now', {
        code: 'move_not_allowed',
        detail: 'That move is not possible from the task’s current status.',
      });
    }
    const reason = String(body.reason ?? '').trim();
    if (allowed.needsReason && !reason) return invalid('reason', 'Say why.');
    const from = task.status;
    task.statusBeforeBlock = allowed.to === 'blocked' ? from : null;
    task.statusReason = allowed.needsReason ? reason : null;
    task.status = allowed.to;
    this.touch(task);
    task.completedUtc = allowed.to === 'done' ? task.updatedUtc : null;
    this.record(task, {
      kind: 'moved',
      move: allowed.move,
      oldValue: from,
      newValue: allowed.to,
      reason: task.statusReason,
    });
    return jsonResponse(this.taskResponse(task));
  }

  private activity(task: FakeTask, action: string, url: URL): Response {
    const changes = this.history
      .filter((entry) => entry.taskId === task.id)
      .map((entry) => ({
        at: entry.occurredUtc,
        feed: {
          type: 'change',
          comment: null,
          change: this.historyResponse(entry),
        },
      }));
    if (action === 'history') {
      return this.page(
        url,
        [...changes].reverse(),
        (entry) => entry.feed.change,
      );
    }
    const comments = this.comments
      .filter((comment) => comment.taskId === task.id)
      .map((comment) => ({
        at: comment.createdUtc,
        feed: {
          type: 'comment',
          comment: this.commentResponse(comment),
          change: null,
        },
      }));
    const all = [...changes, ...comments].sort((a, b) =>
      b.at.localeCompare(a.at),
    );
    return this.page(url, all, (entry) => entry.feed);
  }

  addComment(task: FakeTask, text: string): FakeComment {
    const comment: FakeComment = {
      id: this.nextId(),
      ownerId: task.ownerId,
      taskId: task.id,
      text,
      createdUtc: this.stamp(),
      editedUtc: null,
      version: this.nextVersion(),
    };
    this.comments.push(comment);
    return comment;
  }

  private commentResponse(comment: FakeComment) {
    const copy = withoutOwner(comment) as Partial<FakeComment>;
    delete copy.taskId;
    return copy;
  }

  private handleComments(
    task: FakeTask,
    method: string,
    url: URL,
    body: Record<string, unknown>,
    commentId?: string,
  ): Response {
    const own = this.comments.filter((comment) => comment.taskId === task.id);
    if (!commentId && method === 'GET') {
      return this.page(url, [...own].reverse(), (comment) =>
        this.commentResponse(comment),
      );
    }
    const text = String(body.text ?? '').trim();
    if (!commentId) {
      if (!text) return invalid('text', 'Enter a comment.');
      return jsonResponse(this.commentResponse(this.addComment(task, text)), {
        status: 201,
      });
    }
    const comment = own.find((candidate) => candidate.id === commentId);
    if (!comment) return notFound();
    if (method === 'DELETE') {
      this.comments = this.comments.filter((other) => other !== comment);
      return new Response(null, { status: 204 });
    }
    if (!text) return invalid('text', 'Enter a comment.');
    if (body.version !== comment.version) return conflict();
    if (text !== comment.text) {
      comment.text = text;
      comment.editedUtc = this.stamp();
      comment.version = this.nextVersion();
    }
    return jsonResponse(this.commentResponse(comment));
  }

  private listTasks(url: URL, mine: FakeTask[]): Response {
    const query = url.searchParams;
    const status = query.get('status') ?? 'all';
    const projectId = query.get('projectId');
    const due = query.get('due');
    const today = query.get('today') ?? '';
    const search = query.get('q')?.toLowerCase();
    const sort = query.get('sort');
    const sign = query.get('direction') === 'desc' ? -1 : 1;
    const wanted =
      status === 'all'
        ? statusOrder
        : status === 'open'
          ? openStatuses
          : (status.split(',') as FakeStatus[]);

    const inWindow = (task: FakeTask) => {
      if (!due) return true;
      if (due === 'none') return task.dueDate === null;
      if (task.dueDate === null) return false;
      const open = openStatuses.includes(task.status);
      if (due === 'today') return task.dueDate === today;
      if (due === 'upcoming') return task.dueDate > today;
      if (due === 'overdue') return open && task.dueDate < today;
      return open && task.dueDate <= addDays(today, 6);
    };
    const found = mine.filter(
      (task) =>
        wanted.includes(task.status) &&
        (!projectId || (task.projectId ?? 'none') === projectId) &&
        (!search ||
          `${task.title} ${task.key}`.toLowerCase().includes(search)) &&
        inWindow(task),
    );

    const byKey = (a: FakeTask, b: FakeTask) => {
      const [pa, na] = a.key.split('-');
      const [pb, nb] = b.key.split('-');
      return pa!.localeCompare(pb!) || Number(na) - Number(nb);
    };
    // Tasks without a value come last in both directions.
    const last = (a: string | null, b: string | null, way: number) =>
      !a || !b ? Number(!a) - Number(!b) : way * a.localeCompare(b);
    found.sort((a, b) => {
      const first =
        sort === 'key'
          ? sign * byKey(a, b)
          : sort === 'title'
            ? sign * a.title.localeCompare(b.title)
            : sort === 'status'
              ? sign *
                (statusOrder.indexOf(a.status) - statusOrder.indexOf(b.status))
              : sort === 'priority'
                ? sign * (a.priority - b.priority)
                : sort === 'dueDate'
                  ? last(a.dueDate, b.dueDate, sign)
                  : sort === 'project'
                    ? last(
                        this.projectName(a.projectId),
                        this.projectName(b.projectId),
                        sign,
                      )
                    : a.priority - b.priority || last(a.dueDate, b.dueDate, 1);
      return first || byKey(a, b);
    });
    return this.page(url, found, (task) => this.taskResponse(task));
  }
}
