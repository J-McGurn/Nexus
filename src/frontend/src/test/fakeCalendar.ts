import { parseTime, zonedInstant } from '../features/calendar/dates';
import type { FakeModules } from './fakeModules';
import { jsonResponse } from './responses';

/** The calendar routes of the fake API, with the same rules as the real ones. */

export interface FakeCalendarRecord {
  id: string;
  ownerId: string;
  kind: 'personal' | 'tasks' | 'projects';
  name: string;
  colourKey: string;
  isVisible: boolean;
  sortOrder: number;
  version: string;
}

export interface FakeEvent {
  id: string;
  ownerId: string;
  calendarId: string;
  title: string;
  description: string | null;
  location: string | null;
  allDay: boolean;
  startDate: string | null;
  endDate: string | null;
  startLocal: string | null;
  endLocal: string | null;
  timeZoneId: string | null;
  version: string;
}

function problem(status: number, title: string, extra: object = {}): Response {
  return jsonResponse(
    { title, status, ...extra },
    { status },
    'application/problem+json',
  );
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

function instant(local: string, zone: string): string {
  return zonedInstant(
    local.slice(0, 10),
    parseTime(local.slice(11))!,
    zone,
  ).instant.toISOString();
}

export class FakeCalendar {
  calendars: FakeCalendarRecord[] = [];
  events: FakeEvent[] = [];
  private sequence = 0;
  private readonly modules: FakeModules;

  constructor(modules: FakeModules) {
    this.modules = modules;
  }

  private nextId(): string {
    this.sequence += 1;
    return `00000000-0000-4000-9000-${String(this.sequence).padStart(12, '0')}`;
  }

  private nextVersion(): string {
    this.sequence += 1;
    return String(this.sequence);
  }

  /** The three calendars of an account, created the first time they are asked for. */
  calendarsOf(ownerId: string): FakeCalendarRecord[] {
    const mine = () =>
      this.calendars.filter((calendar) => calendar.ownerId === ownerId);
    if (mine().length === 0) {
      (
        [
          ['personal', 'NEXUS Personal', 'blue'],
          ['tasks', 'NEXUS Tasks', 'teal'],
          ['projects', 'NEXUS Projects', 'violet'],
        ] as const
      ).forEach(([kind, name, colourKey], sortOrder) =>
        this.calendars.push({
          id: this.nextId(),
          ownerId,
          kind,
          name,
          colourKey,
          isVisible: true,
          sortOrder,
          version: this.nextVersion(),
        }),
      );
    }
    return mine();
  }

  addEvent(
    ownerId: string,
    values: Partial<FakeEvent> & { title: string },
  ): FakeEvent {
    const event: FakeEvent = {
      id: this.nextId(),
      ownerId,
      calendarId: this.calendarsOf(ownerId)[0]!.id,
      description: null,
      location: null,
      allDay: values.startDate !== undefined,
      startDate: null,
      endDate: null,
      startLocal: null,
      endLocal: null,
      timeZoneId: values.startLocal ? 'Europe/London' : null,
      version: this.nextVersion(),
      ...values,
    };
    this.events.push(event);
    return event;
  }

  /** As if the event had been saved somewhere else. */
  touch(event: FakeEvent) {
    event.version = this.nextVersion();
  }

  handle(
    owner: string,
    method: string,
    url: URL,
    body: Record<string, unknown>,
    zone: string,
  ): Response {
    const [, , , module, resource, id, action] = url.pathname.split('/');
    const calendars = this.calendarsOf(owner);
    if (module === 'calendars') {
      if (!resource) {
        return jsonResponse({
          calendars: calendars.map((calendar) => this.response(calendar)),
        });
      }
      const calendar = calendars.find((candidate) => candidate.id === resource);
      if (!calendar) return notFound();
      if (body.version !== calendar.version) return conflict();
      Object.assign(calendar, {
        isVisible: body.isVisible,
        colourKey: body.colourKey,
        sortOrder: body.sortOrder,
        version: this.nextVersion(),
      });
      return jsonResponse(this.response(calendar));
    }
    if (resource === 'items') return this.items(owner, url, zone);
    if (resource !== 'events') return notFound();

    if (!id) {
      if (!String(body.title ?? '').trim()) {
        return invalid('title', 'Enter a title.');
      }
      const event = this.addEvent(owner, {
        ...this.values(body),
        calendarId: String(body.calendarId),
        title: String(body.title).trim(),
      });
      return jsonResponse(this.eventResponse(event), { status: 201 });
    }

    const event = this.events.find(
      (candidate) => candidate.id === id && candidate.ownerId === owner,
    );
    if (!event) return notFound();
    if (method === 'GET') return jsonResponse(this.eventResponse(event));
    if (method === 'DELETE') {
      if (url.searchParams.get('version') !== event.version) return conflict();
      this.events = this.events.filter((other) => other !== event);
      return new Response(null, { status: 204 });
    }
    if (body.version !== event.version) return conflict();
    if (action === 'reschedule') {
      Object.assign(event, this.schedule(body, event.allDay));
    } else {
      Object.assign(event, this.values(body), {
        title: String(body.title).trim(),
      });
    }
    this.touch(event);
    return jsonResponse(this.eventResponse(event));
  }

  private values(body: Record<string, unknown>) {
    const allDay = body.allDay === true;
    return {
      description: (body.description as string | null) ?? null,
      location: (body.location as string | null) ?? null,
      allDay,
      ...this.schedule(body, allDay),
    };
  }

  private schedule(body: Record<string, unknown>, allDay: boolean) {
    const text = (name: string) => (body[name] as string | undefined) ?? null;
    return allDay
      ? {
          startDate: text('startDate'),
          endDate: text('endDate'),
          startLocal: null,
          endLocal: null,
          timeZoneId: null,
        }
      : {
          startDate: null,
          endDate: null,
          startLocal: text('startLocal'),
          endLocal: text('endLocal'),
          timeZoneId: text('timeZoneId'),
        };
  }

  private response(calendar: FakeCalendarRecord) {
    const { ownerId, ...rest } = calendar;
    void ownerId;
    return rest;
  }

  private eventResponse(event: FakeEvent) {
    const { ownerId, ...rest } = event;
    void ownerId;
    return {
      ...rest,
      startUtc: event.allDay
        ? null
        : instant(event.startLocal!, event.timeZoneId!),
      endUtc: event.allDay ? null : instant(event.endLocal!, event.timeZoneId!),
      origin: 'nexus',
      createdUtc: '2026-12-01T00:00:00Z',
      updatedUtc: '2026-12-01T00:00:00Z',
      warnings: [],
    };
  }

  private items(owner: string, url: URL, zone: string): Response {
    const from = url.searchParams.get('from')!;
    const to = url.searchParams.get('to')!;
    const day = (at: string) =>
      new Intl.DateTimeFormat('en-CA', {
        timeZone: zone,
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
      }).format(new Date(at));
    const fromDay = day(from);
    const toDay = day(to);
    const inDays = (date: string | null) =>
      date !== null && date >= fromDay && date < toDay;
    const [, tasksCalendar, projectsCalendar] = this.calendarsOf(owner);
    const today = day(new Date().toISOString());
    const base = {
      startDate: null as string | null,
      endDate: null as string | null,
      startUtc: null as string | null,
      endUtc: null as string | null,
      timeZoneId: null as string | null,
      key: null as string | null,
      status: null as string | null,
      completed: false,
      overdue: false,
      archived: false,
    };

    const events = this.events
      .filter((event) => event.ownerId === owner)
      .map((event) => this.eventResponse(event))
      .filter((event) =>
        event.allDay
          ? event.startDate! < toDay && event.endDate! > fromDay
          : Date.parse(event.startUtc!) < Date.parse(to) &&
            Date.parse(event.endUtc!) > Date.parse(from),
      )
      .map((event) => ({
        ...base,
        kind: 'event',
        id: event.id,
        calendarId: event.calendarId,
        title: event.title,
        allDay: event.allDay,
        startDate: event.startDate,
        endDate: event.endDate,
        startUtc: event.startUtc,
        endUtc: event.endUtc,
        timeZoneId: event.timeZoneId,
        version: event.version,
      }));
    const tasks = this.modules.tasks
      .filter(
        (task) =>
          task.ownerId === owner &&
          task.status !== 'cancelled' &&
          inDays(task.dueDate),
      )
      .map((task) => ({
        ...base,
        kind: 'task',
        id: task.id,
        calendarId: tasksCalendar!.id,
        title: task.title,
        allDay: true,
        startDate: task.dueDate,
        endDate: addDays(task.dueDate!, 1),
        version: task.version,
        key: task.key,
        status: task.status,
        completed: task.status === 'done',
        overdue: task.status !== 'done' && task.dueDate! < today,
      }));
    const projects = this.modules.projects
      .filter(
        (project) => project.ownerId === owner && inDays(project.targetDate),
      )
      .map((project) => ({
        ...base,
        kind: 'project',
        id: project.id,
        calendarId: projectsCalendar!.id,
        title: project.name,
        allDay: true,
        startDate: project.targetDate,
        endDate: addDays(project.targetDate!, 1),
        version: project.version,
        archived: project.status === 'archived',
      }));
    return jsonResponse({
      items: [...events, ...tasks, ...projects],
      truncated: false,
    });
  }
}
