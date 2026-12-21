import { jsonResponse } from './responses';

/** The project and task routes of the fake API, with the same rules as the real ones. */
export interface FakeProject {
  id: string;
  ownerId: string;
  name: string;
  description: string | null;
  status: 'active' | 'archived';
  createdUtc: string;
  updatedUtc: string;
  archivedUtc: string | null;
  version: string;
}

export interface FakeTask {
  id: string;
  ownerId: string;
  title: string;
  description: string | null;
  status: 'open' | 'completed';
  priority: 'none' | 'low' | 'medium' | 'high';
  dueDate: string | null;
  projectId: string | null;
  completedUtc: string | null;
  createdUtc: string;
  updatedUtc: string;
  version: string;
}

const priorityOrder = ['none', 'low', 'medium', 'high'];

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

export class FakeModules {
  projects: FakeProject[] = [];
  tasks: FakeTask[] = [];
  private sequence = 0;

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
      description: null,
      status: 'open',
      priority: 'none',
      dueDate: null,
      projectId: null,
      completedUtc: null,
      createdUtc: now,
      updatedUtc: now,
      version: this.nextVersion(),
      ...values,
    };
    if (task.status === 'completed') task.completedUtc ??= now;
    this.tasks.push(task);
    return task;
  }

  /** As if the record had been saved somewhere else. */
  touch(record: FakeProject | FakeTask) {
    record.version = this.nextVersion();
    record.updatedUtc = this.stamp();
  }

  handle(
    owner: string,
    method: string,
    url: URL,
    body: Record<string, unknown>,
  ): Response {
    const [, , , module, id, action] = url.pathname.split('/');
    if (module === 'projects') {
      return this.handleProjects(owner, method, url, body, id, action);
    }
    if (module === 'tasks') {
      return this.handleTasks(owner, method, url, body, id, action);
    }
    return notFound();
  }

  private projectResponse(project: FakeProject) {
    const own = this.tasks.filter((task) => task.projectId === project.id);
    const completed = own.filter((task) => task.status === 'completed').length;
    return {
      ...withoutOwner(project),
      progress: {
        totalTasks: own.length,
        completedTasks: completed,
        percent: own.length ? Math.floor((100 * completed) / own.length) : 0,
      },
    };
  }

  private taskResponse(task: FakeTask) {
    return {
      ...withoutOwner(task),
      projectName:
        this.projects.find((project) => project.id === task.projectId)?.name ??
        null,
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

    const name = String(body.name ?? '').trim();
    const description = (body.description as string | null) ?? null;
    if (!id && method === 'POST') {
      if (!name) return invalid('name', 'Enter a name.');
      const project = this.addProject(owner, { name, description });
      return jsonResponse(this.projectResponse(project), { status: 201 });
    }

    const project = mine.find((candidate) => candidate.id === id);
    if (!project) return notFound();
    if (method === 'GET') return jsonResponse(this.projectResponse(project));
    if (method === 'DELETE') {
      for (const task of this.tasks) {
        if (task.projectId === project.id) {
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
      Object.assign(project, { name, description });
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
  ): Response {
    const mine = this.tasks.filter((task) => task.ownerId === owner);
    if (!id && method === 'GET') return this.listTasks(url, mine);

    const title = String(body.title ?? '').trim();
    const projectId = (body.projectId as string | null) ?? null;
    const values = {
      title,
      description: (body.description as string | null) ?? null,
      projectId,
      priority: (body.priority as FakeTask['priority'] | null) ?? 'none',
      dueDate: (body.dueDate as string | null) ?? null,
    };
    const foreignProject =
      projectId !== null &&
      !this.projects.some(
        (project) => project.id === projectId && project.ownerId === owner,
      );
    const validate = () =>
      !title
        ? invalid('title', 'Enter a title.')
        : foreignProject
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
    if (method === 'GET') return jsonResponse(this.taskResponse(task));
    if (method === 'DELETE') {
      this.tasks = this.tasks.filter((other) => other !== task);
      return new Response(null, { status: 204 });
    }
    if (method === 'PUT') {
      const failure = validate();
      if (failure) return failure;
      if (body.version !== task.version) return conflict();
      Object.assign(task, values);
      this.touch(task);
    } else {
      const status = action === 'complete' ? 'completed' : 'open';
      if (task.status !== status) {
        this.touch(task);
        task.status = status;
        task.completedUtc = status === 'completed' ? task.updatedUtc : null;
      }
    }
    return jsonResponse(this.taskResponse(task));
  }

  private listTasks(url: URL, mine: FakeTask[]): Response {
    const query = url.searchParams;
    const status = query.get('status') ?? 'all';
    const projectId = query.get('projectId');
    const priority = query.get('priority');
    const due = query.get('due');
    const today = query.get('today') ?? '';
    const search = query.get('q')?.toLowerCase();
    const sort = query.get('sort') ?? 'created';
    const sign = query.get('direction') === 'asc' ? 1 : -1;

    const found = mine.filter(
      (task) =>
        (status === 'all' || task.status === status) &&
        (!projectId || (task.projectId ?? 'none') === projectId) &&
        (!priority || task.priority === priority) &&
        (!search || task.title.toLowerCase().includes(search)) &&
        (!due ||
          (due === 'none'
            ? task.dueDate === null
            : task.dueDate !== null &&
              (due === 'today'
                ? task.dueDate === today
                : due === 'upcoming'
                  ? task.dueDate > today
                  : task.status === 'open' && task.dueDate < today))),
    );
    found.sort((a, b) => {
      if (sort === 'title') return sign * a.title.localeCompare(b.title);
      if (sort === 'priority') {
        return (
          sign *
          (priorityOrder.indexOf(a.priority) -
            priorityOrder.indexOf(b.priority))
        );
      }
      if (sort === 'dueDate') {
        // Undated tasks come last in both directions.
        if (!a.dueDate || !b.dueDate) {
          return Number(!a.dueDate) - Number(!b.dueDate);
        }
        return sign * a.dueDate.localeCompare(b.dueDate);
      }
      return sign * a.createdUtc.localeCompare(b.createdUtc);
    });
    return this.page(url, found, (task) => this.taskResponse(task));
  }
}
