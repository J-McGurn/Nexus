import type { Recurrence, RecurrenceInput } from '../features/calendar/api';
import {
  dateMaximum,
  daysBetween,
  parseTime,
  zonedInstant,
} from '../features/calendar/dates';
import { occurrenceDays } from '../features/calendar/recurrence';
import type { FakeModules } from './fakeModules';
import { jsonResponse } from './responses';

/** The calendar routes of the fake API, with the same rules as the real ones. */

export interface FakeCalendarRecord {
  id: string;
  ownerId: string;
  kind: 'personal' | 'tasks' | 'projects' | 'google';
  name: string;
  colourKey: string;
  isVisible: boolean;
  sortOrder: number;
  version: string;
  isSelected: boolean;
  canModify: boolean;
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
  /** The rule of a series. */
  recurrence: Recurrence | null;
  version: string;
  /** Set for an event mirrored from Google, which cannot be changed. */
  origin?: 'google';
  webLink?: string | null;
  guestCount?: number;
  sync?: 'sent' | 'pending' | 'failed';
  syncError?: string | null;
}

/** The connection to Google as the fake API answers it. It is not set up unless a test says so. */
export interface FakeGoogle {
  configured: boolean;
  state: 'none' | 'connected' | 'needsReconnection';
  accountLabel: string | null;
  lastSyncUtc: string | null;
  lastError: string | null;
  unsentChanges: number;
}

export interface FakeNotice {
  id: string;
  kind: string;
  subject: string | null;
  createdUtc: string;
}

/** An occurrence of a series that was changed or deleted on its own. */
export interface FakeException {
  eventId: string;
  key: string;
  cancelled: boolean;
  values: Partial<FakeEvent>;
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
  exceptions: FakeException[] = [];
  google: FakeGoogle = {
    configured: false,
    state: 'none',
    accountLabel: null,
    lastSyncUtc: null,
    lastError: null,
    unsentChanges: 0,
  };
  notices: FakeNotice[] = [];
  /** The requests to the Google routes, as their method, path and body. */
  googleRequests: string[] = [];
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
          isSelected: true,
          canModify: kind === 'personal',
        }),
      );
    }
    return mine();
  }

  /** As if a Google account with these calendars had been connected. */
  connectGoogle(ownerId: string, ...names: string[]): FakeCalendarRecord[] {
    this.calendarsOf(ownerId);
    this.google = {
      configured: true,
      state: 'connected',
      accountLabel: 'owner@example.test',
      lastSyncUtc: new Date(Date.now() - 5 * 60_000).toISOString(),
      lastError: null,
      unsentChanges: 0,
    };
    return names.map((name, index) => {
      const calendar: FakeCalendarRecord = {
        id: this.nextId(),
        ownerId,
        kind: 'google',
        name,
        colourKey: 'rose',
        isVisible: true,
        sortOrder: 3 + index,
        version: this.nextVersion(),
        isSelected: false,
        canModify: false,
      };
      this.calendars.push(calendar);
      return calendar;
    });
  }

  private handleGoogle(
    owner: string,
    method: string,
    route: string,
    body: Record<string, unknown>,
  ): Response {
    this.googleRequests.push(
      `${method} ${route} ${Object.keys(body).length ? JSON.stringify(body) : ''}`.trim(),
    );
    const mirrored = this.calendarsOf(owner).filter(
      (calendar) => calendar.kind === 'google',
    );
    const listed = (calendar: FakeCalendarRecord) => ({
      calendarId: calendar.id,
      name: calendar.name,
      accessRole: 'owner',
      isSelected: calendar.isSelected,
      isAvailable: true,
      syncError: null,
      lastSyncUtc: null,
      version: calendar.version,
      canModify: calendar.canModify,
    });
    if (route === '') return jsonResponse(this.google);
    if (route === 'authorisations') {
      return jsonResponse({
        authorisationUrl:
          'https://accounts.google.com/o/oauth2/v2/auth?state=fake-state',
      });
    }
    if (route === 'authorisations/complete') {
      if (body.state !== 'fake-state') {
        return invalid(
          'authorisation',
          'Google could not be connected. Start again from Calendar settings.',
        );
      }
      this.connectGoogle(owner, 'owner@example.test');
      return jsonResponse(this.google);
    }
    if (route === 'calendars') {
      return jsonResponse({ calendars: mirrored.map(listed) });
    }
    if (route.startsWith('calendars/')) {
      const calendar = mirrored.find(
        (candidate) => route === `calendars/${candidate.id}`,
      );
      if (!calendar) return notFound();
      if (body.version !== calendar.version) return conflict();
      if (typeof body.isSelected === 'boolean') {
        calendar.isSelected = body.isSelected;
      }
      if (typeof body.canModify === 'boolean') {
        calendar.canModify = body.canModify;
      }
      calendar.version = this.nextVersion();
      return jsonResponse(listed(calendar));
    }
    if (route === 'sync') return jsonResponse(this.google, { status: 202 });
    if (route === 'disconnect') {
      this.calendars = this.calendars.filter(
        (calendar) => calendar.kind !== 'google',
      );
      this.events = this.events.filter((event) => event.origin !== 'google');
      this.google = {
        ...this.google,
        state: 'none',
        accountLabel: null,
        lastSyncUtc: null,
      };
      return jsonResponse(this.google);
    }
    return notFound();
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
      recurrence: null,
      version: this.nextVersion(),
      ...values,
    };
    this.events.push(event);
    return event;
  }

  /** As if the event had been saved somewhere else. */
  touch(event: FakeEvent) {
    this.settle(event);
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
    if (resource === 'notices') {
      if (!id) return jsonResponse({ notices: this.notices });
      this.notices = this.notices.filter((notice) => notice.id !== id);
      return new Response(null, { status: 204 });
    }
    if (resource === 'events' && (action === 'retry' || action === 'discard')) {
      this.googleRequests.push(`${method} events/${action}`);
      const found = this.events.find((candidate) => candidate.id === id);
      if (!found) return notFound();
      found.sync = action === 'retry' ? 'pending' : 'sent';
      found.syncError = null;
      return new Response(null, { status: 204 });
    }
    if (resource === 'google') {
      return this.handleGoogle(
        owner,
        method,
        url.pathname.split('/').slice(5).join('/'),
        body,
      );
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
        recurrence: this.rule(body.recurrence as RecurrenceInput | undefined),
      });
      this.settle(event);
      return jsonResponse(
        this.eventResponse(
          event,
          event,
          event.recurrence ? this.keyOf(event, this.first(event)) : null,
        ),
        { status: 201 },
      );
    }

    const event = this.events.find(
      (candidate) => candidate.id === id && candidate.ownerId === owner,
    );
    if (!event) return notFound();
    const scope = url.searchParams.get('scope');
    const key = url.searchParams.get('occurrenceStart');
    const exception = this.exceptions.find(
      (candidate) => candidate.eventId === id && candidate.key === key,
    );
    const shown =
      event.recurrence && key
        ? { ...this.on(event, key.slice(0, 10)), ...exception?.values }
        : event;
    if (exception?.cancelled) return notFound();
    if (method === 'GET') {
      return jsonResponse(this.eventResponse(shown, event, key));
    }
    if (method === 'DELETE') {
      if (url.searchParams.get('version') !== event.version) return conflict();
      this.remove(event, scope, key);
      return new Response(null, { status: 204 });
    }
    if (body.version !== event.version) return conflict();
    const move = action === 'reschedule';
    const changes = move
      ? this.schedule(body, shown.allDay)
      : {
          ...this.values(body),
          title: String(body.title).trim(),
        };
    const rule = move
      ? event.recurrence
      : this.rule(body.recurrence as RecurrenceInput | undefined);
    if (url.searchParams.get('preview') === 'true') {
      return jsonResponse({ reset: this.resets(event, shown, changes, scope) });
    }
    const answer = this.change(event, shown, changes, rule, scope, key);
    return jsonResponse(
      this.eventResponse(answer.shown, answer.event, answer.key),
    );
  }

  private change(
    event: FakeEvent,
    shown: FakeEvent,
    changes: Partial<FakeEvent>,
    rule: Recurrence | null,
    scope: string | null,
    key: string | null,
  ): { event: FakeEvent; shown: FakeEvent; key: string | null } {
    if (!event.recurrence || !key) {
      Object.assign(event, changes, { recurrence: rule });
      this.touch(event);
      return {
        event,
        shown: event,
        key: event.recurrence ? this.keyOf(event, this.first(event)) : null,
      };
    }
    if (scope === 'occurrence') {
      const found = this.exceptions.find(
        (candidate) => candidate.eventId === event.id && candidate.key === key,
      );
      const values = { ...found?.values, ...changes };
      if (found) found.values = values;
      else {
        this.exceptions.push({
          eventId: event.id,
          key,
          cancelled: false,
          values,
        });
      }
      this.touch(event);
      return { event, shown: { ...shown, ...values }, key };
    }

    const day = key.slice(0, 10);
    const whole = scope === 'series' || day === this.first(event);
    const moved = daysBetween(
      this.first(shown),
      this.first({ ...shown, ...changes }),
    );
    const startOn = whole ? addDays(this.first(event), moved) : null;
    const next = {
      ...changes,
      ...(changes.startLocal && startOn
        ? {
            startLocal: `${startOn}${changes.startLocal.slice(10)}`,
            endLocal: `${startOn}${changes.endLocal!.slice(10)}`,
          }
        : {}),
      ...(changes.startDate && startOn
        ? {
            startDate: startOn,
            endDate: addDays(
              startOn,
              daysBetween(changes.startDate, changes.endDate!),
            ),
          }
        : {}),
    };
    let holder = event;
    if (whole) {
      const lost = new Set(
        this.resets(event, shown, changes, scope).map(
          (occurrence) => occurrence.occurrenceStart,
        ),
      );
      Object.assign(event, next, { recurrence: rule });
      this.exceptions = this.exceptions.filter(
        (candidate) =>
          candidate.eventId !== event.id || !lost.has(candidate.key),
      );
    } else {
      holder = {
        ...event,
        ...next,
        id: this.nextId(),
        recurrence: rule,
      };
      this.events.push(holder);
      this.end(event, day);
    }
    this.touch(event);
    if (holder !== event) this.touch(holder);
    const newKey = holder.recurrence
      ? this.keyOf(holder, this.first({ ...shown, ...changes }))
      : null;
    return { event: holder, shown: { ...holder, ...changes }, key: newKey };
  }

  /** A simpler rule than the server's: a new time of day or a new date resets every changed occurrence. */
  private resets(
    event: FakeEvent,
    shown: FakeEvent,
    changes: Partial<FakeEvent>,
    scope: string | null,
  ) {
    const changed = { ...shown, ...changes };
    const moved =
      changed.startLocal !== shown.startLocal ||
      changed.startDate !== shown.startDate;
    if (scope !== 'series' || !moved) return [];
    return this.exceptions
      .filter((exception) => exception.eventId === event.id)
      .map((exception) => ({
        occurrenceStart: exception.key,
        title: exception.values.title ?? event.title,
        deleted: exception.cancelled,
      }));
  }

  private remove(event: FakeEvent, scope: string | null, key: string | null) {
    const day = key?.slice(0, 10);
    if (scope === 'occurrence' && key) {
      this.exceptions.push({
        eventId: event.id,
        key,
        cancelled: true,
        values: {},
      });
      this.touch(event);
    } else if (scope === 'following' && day && day !== this.first(event)) {
      this.end(event, day);
      this.touch(event);
    } else {
      this.events = this.events.filter((other) => other !== event);
    }
  }

  /** Ends a series the day before one of its occurrences. */
  private end(event: FakeEvent, day: string) {
    event.recurrence = { ...event.recurrence!, until: addDays(day, -1) };
    this.exceptions = this.exceptions.filter(
      (candidate) =>
        candidate.eventId !== event.id || candidate.key.slice(0, 10) < day,
    );
  }

  private first(event: FakeEvent): string {
    return (event.startDate ?? event.startLocal!).slice(0, 10);
  }

  private keyOf(event: FakeEvent, day: string): string {
    return `${day}T${event.startLocal?.slice(11) ?? '00:00'}`;
  }

  /** The occurrence of a series on a day. */
  private on(event: FakeEvent, day: string): FakeEvent {
    const shift = daysBetween(this.first(event), day);
    const move = (value: string | null) =>
      value === null
        ? null
        : `${addDays(value.slice(0, 10), shift)}${value.slice(10)}`;
    return {
      ...event,
      startDate: move(event.startDate),
      endDate: move(event.endDate),
      startLocal: move(event.startLocal),
      endLocal: move(event.endLocal),
    };
  }

  /** A rule as it is stored: a number of times becomes the date of the last. */
  private rule(input: RecurrenceInput | undefined): Recurrence | null {
    if (!input) return null;
    const { ends, count, ...rule } = input;
    return {
      ...rule,
      until: ends === 'onDate' ? rule.until : null,
      ...(ends === 'after' ? { count } : {}),
    } as Recurrence;
  }

  /** As the server does on saving: a count is replaced by the last date it gives. */
  private settle(event: FakeEvent) {
    const rule = event.recurrence as (Recurrence & { count?: number }) | null;
    if (!rule?.count) return;
    const { count, ...rest } = rule;
    const days = occurrenceDays(
      { ...rest, until: null },
      this.first(event),
      dateMaximum,
      count,
    );
    event.recurrence = { ...rest, until: days[days.length - 1]! };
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

  private eventResponse(
    shown: FakeEvent,
    series: FakeEvent = shown,
    key: string | null = null,
  ) {
    const { ownerId, ...rest } = shown;
    void ownerId;
    const own = this.exceptions.filter(
      (exception) => exception.eventId === series.id,
    );
    return {
      ...rest,
      id: series.id,
      version: series.version,
      startUtc: shown.allDay
        ? null
        : instant(shown.startLocal!, shown.timeZoneId!),
      endUtc: shown.allDay ? null : instant(shown.endLocal!, shown.timeZoneId!),
      origin: shown.origin ?? 'nexus',
      webLink: shown.webLink ?? null,
      guestCount: shown.guestCount ?? 0,
      sync: shown.sync ?? 'sent',
      syncError: shown.syncError ?? null,
      createdUtc: '2026-12-01T00:00:00Z',
      updatedUtc: '2026-12-01T00:00:00Z',
      warnings: [],
      recurrence: series.recurrence,
      isRecurring: series.recurrence !== null,
      occurrenceStart: series.recurrence ? key : null,
      isException: own.some((exception) => exception.key === key),
    };
  }

  /** Every event and occurrence of an account that could be in a range that ends on a day. */
  private occurrences(owner: string, lastDay: string) {
    return this.events
      .filter((event) => event.ownerId === owner)
      .flatMap((event) => {
        if (!event.recurrence) return [this.eventResponse(event)];
        return occurrenceDays(
          event.recurrence,
          this.first(event),
          lastDay,
        ).flatMap((day) => {
          const key = this.keyOf(event, day);
          const exception = this.exceptions.find(
            (candidate) =>
              candidate.eventId === event.id && candidate.key === key,
          );
          if (exception?.cancelled) return [];
          return [
            this.eventResponse(
              { ...this.on(event, day), ...exception?.values },
              event,
              key,
            ),
          ];
        });
      });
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
      isRecurring: false,
      isException: false,
      occurrenceStart: null as string | null,
      origin: 'nexus',
      editable: true,
      sync: 'sent',
    };

    const events = this.occurrences(owner, addDays(toDay, 1))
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
        isRecurring: event.isRecurring,
        isException: event.isException,
        occurrenceStart: event.occurrenceStart,
        origin: event.origin,
        editable:
          event.origin !== 'google' ||
          this.calendars.some(
            (calendar) =>
              calendar.id === event.calendarId && calendar.canModify,
          ),
        sync: event.sync,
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
