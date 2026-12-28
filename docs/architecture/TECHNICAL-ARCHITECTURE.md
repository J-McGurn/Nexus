# NEXUS Technical Architecture

This document describes the agreed technical architecture of NEXUS. Where a capability is not yet implemented, it is labelled **Not yet implemented**. Decisions are recorded in [ADRs](../adr/README.md).

## 1. Goals

- Desktop-focused responsive web application first; other clients may be added later.
- Understandable by a solo developer working with AI coding assistants.
- Private, isolated accounts for individual users.
- Connected modules (tasks, projects, notes, calendar) without a tightly coupled codebase.
- A configurable dashboard.
- Low-cost, local-first development. No paid hosting is required.

## 2. Technology stack

| Layer | Technology | Notes |
|---|---|---|
| Frontend | React, TypeScript, Vite | Feature-oriented single-page application |
| Backend | ASP.NET Core Web API on .NET 10 (LTS) | Modular monolith |
| Persistence | Entity Framework Core 10 with Npgsql.EntityFrameworkCore.PostgreSQL 10.x | Migrations and explicit relationships |
| Database | PostgreSQL 18, run in a Docker container for development | Relational integrity |
| Calendar recurrence | Ical.Net (MIT), which brings NodaTime (Apache-2.0) | RFC 5545 expansion, used only in `Nexus.Infrastructure` (section 12) |
| API | REST with OpenAPI | Routes versioned under `/api/v1/` |
| Backend tests | xUnit | Domain, application and API tests |
| Frontend tests | Vitest with Testing Library | Component and feature tests |
| End-to-end tests | Playwright | Critical user journeys (see section 15) |
| Source control | Git and GitHub | Pull-request workflow |

Backend package versions are pinned centrally in `Directory.Packages.props`. Frontend package versions are pinned exactly in `src/frontend/package.json`, with `package-lock.json` committed.

## 3. Architecture style

NEXUS is a **modular monolith**: one deployable backend and one relational database, with clear internal module boundaries.

Microservices, message brokers and container orchestration are not used.

### Backend projects

| Project | Responsibility |
|---|---|
| `Nexus.Api` | HTTP endpoints, authentication, antiforgery and rate-limit configuration, request and response mapping, OpenAPI |
| `Nexus.Application` | Use cases, validation, application interfaces and orchestration |
| `Nexus.Domain` | Entities, value objects and business rules |
| `Nexus.Infrastructure` | EF Core, ASP.NET Core Identity stores, database access and implementations of Application interfaces |

Dependencies point inward. `Nexus.Domain` does not depend on ASP.NET Core, EF Core or provider SDKs. `Nexus.Api` references `Nexus.Infrastructure` only to register its services at startup. `Nexus.Domain` holds the ownership marker (`IOwnedByUser`), the preferences, project, task, note and calendar entities with their rules, and the handling of time zones. `Nexus.Application` holds the current-user abstraction (`ICurrentUser`), the password and email rules, the shared result, paging and validation types, and the interfaces, models and rules for registration, preferences, projects, tasks, notes and the calendar. `Nexus.Infrastructure` holds the ASP.NET Core Identity user, the database context, entity mappings and migrations, and the implementations of those interfaces. `Nexus.Api` holds the endpoints, the session cookie, antiforgery and rate limiting, and the implementation of `ICurrentUser` from the validated claims of the request.

## 4. Repository layout

```text
NEXUS/
├── docker-compose.yml     PostgreSQL service
├── docker/                container initialisation scripts
├── backups/               database backups (git-ignored)
├── Directory.Build.props      shared .NET build settings
├── Directory.Packages.props   central NuGet package versions
├── global.json                selects the test runner for dotnet test
├── dotnet-tools.json          local tool manifest (the EF Core command-line tool)
├── docs/
│   ├── architecture/      this document
│   ├── adr/               architecture decision records
│   └── operations/        operational procedures
├── scripts/
│   └── db/                database backup and restore scripts
├── src/
│   ├── backend/           .NET solution (Nexus.slnx) and the four backend projects
│   └── frontend/          React + TypeScript + Vite application, with its unit tests beside the source and its end-to-end tests in e2e/
└── tests/
    └── backend/           backend test project (Nexus.Api.Tests)
```

## 5. Module boundaries

Backend modules own their application use cases and persistence rules. Cross-module workflows are explicit and do not bypass another module's rules by writing to its data directly: a module changes another module's data only through that module's service, and only reads its tables. The conventions every module follows are recorded in [ADR-0003](../adr/0003-module-conventions.md) and described in section 8.

Module status:

| Module | Status |
|---|---|
| Identity and user preferences | Implemented: registration, sign-in, sign-out, the current user, ownership conventions and account-backed appearance preferences (section 6) |
| Tasks | Implemented: create, view, edit and delete, a five-status workflow, priority 1 to 5, start and due dates, optional project, issue keys, comments, change history, search, sorting and paging. Recurring tasks, subtasks, tags and assignees are **not yet implemented** |
| Notes | Implemented: nested folders and notes in one order, moving and deleting, rich text with images and file attachments, automatic saving, search, tabs and project association (section 10). Links between notes and tasks, export and sharing are **not yet implemented** |
| Projects | Implemented: create, view, edit, archive, unarchive and delete, key prefix, target date, name search, sorting, paging, key figures, and overview, board, task and timeline views. Milestones are **not yet implemented** |
| Calendar | Implemented: month, week and day views, events (all-day and timed, in their own time zones), repeating events with changes to one, the following or all occurrences, task due dates and project target dates as entries, drag, resize and keyboard moves, calendar visibility and colour, and one Google account's calendars, shown and, where the user allows, changed (section 12). Google's notifications of change are implemented and off by default, because they need a public HTTPS address. Other providers are **not yet implemented** |
| Dashboard configuration | Not yet implemented |

Modules are added to the codebase as they are implemented.

## 6. Identity and data isolation

### Accounts and sessions

- ASP.NET Core Identity provides accounts, password hashing and the stores, with cookie authentication. Identifiers are `Guid`. The Identity types (`NexusUser`, the stores and their configuration) live in `Nexus.Infrastructure`. `Nexus.Domain` has no user entity and no reference to Identity.
- The user name of an account is its email address. It is unique: the case the user typed is kept, while uniqueness ignores case, because Identity's normalised user name has a unique index in the database. Surrounding spaces are removed and nothing else in the address is altered. The address is checked only for a plausible shape (one `@`, a dotted domain, no white space, at most 254 characters). It is stored unverified (`EmailConfirmed` is false), and nothing treats it as proof that the person owns it.
- The browser sees the frontend and `/api` on one origin (through the Vite proxy in development). No CORS policy is configured.
- The session cookie is `Nexus.Auth`: `HttpOnly`, `SameSite=Strict`, persistent, and `Secure` in every environment except Development, where the API is served over plain HTTP. Outside Development, a request that is not HTTPS is refused when the antiforgery cookie would be issued, so a deployment behind a TLS-terminating proxy must trust that proxy (see Rate limiting below).
- A session slides: it ends after 14 days without activity. It also has an absolute maximum of 30 days from sign-in. Sliding renewal rewrites the ticket's issue and expiry times, so the start time is stored separately, in the encrypted ticket, when the session starts (`SessionLifetime`, set only by `SessionSignIn`, which every way of signing in must use). The cookie's `OnValidatePrincipal` event rejects a session older than 30 days, and a ticket with no start time, and clears the cookie. It then runs Identity's security-stamp validation, so both checks apply. The cookie handler uses the registered `TimeProvider`, so tests can move the clock. Identity checks the security stamp at most every 30 minutes (its default), so a changed stamp ends other sessions at the next check.
- Connecting Google uses one further cookie, `Nexus.CalendarAuth`: `HttpOnly`, `SameSite=Lax`, limited to `/api/v1/calendar/google`, ten minutes, and `Secure` as the session cookie is. It holds the state value of one connection and identifies nobody (section 12).
- Signing out clears the cookie. There is no server-side session list, so a copy of the cookie that was taken before sign-out stays valid until it expires or the security stamp changes. This is a known limitation.
- Unauthenticated and forbidden requests are answered `401` and `403` as Problem Details, never as redirects. The framework detects API endpoints automatically but misses minimal endpoints that return `Results.Ok(...)`, so `DisableCookieRedirect()` is applied to the `/api/v1` group. The framework's own `401` answer carries a `Location` header that points at its default login path. It is a `401`, so a browser does not follow it.
- Data Protection keys, which protect the cookie and the antiforgery tokens, use the framework's default storage. Persistent key storage is **not yet implemented**: sessions and tokens do not survive a change of key ring.

### Passwords

- 12 to 128 characters, counted as `string.Length`, and no composition rules. Identity's other defaults are kept, including lockout after repeated failed sign-ins. A password made only of white space is rejected as blank.
- The limits are the constants in `PasswordPolicy`. The maximum is checked when a password is set, and again on the sign-in request before the user store or the password hasher is used, so oversized input is never hashed.
- A password is never trimmed, truncated or normalised, and the frontend password fields carry no `maxlength` attribute, because a browser silently cuts text at that length. An over-long password is reported as an error.

### Antiforgery

- Synchroniser tokens from the built-in antiforgery service. `GET /api/v1/auth/antiforgery` returns a token and sets the `Nexus.Antiforgery` cookie (`HttpOnly`, `SameSite=Strict`). The client sends the token in the `X-XSRF-TOKEN` header on every request whose method is not `GET`, `HEAD`, `OPTIONS` or `TRACE`, including registration, sign-in and sign-out.
- An endpoint filter on the `/api/v1` group validates the pair. One endpoint is exempt, and marked as such: Google's notifications (section 12), which no browser sends and no cookie authorises. The framework's antiforgery middleware only validates form posts, and these endpoints exchange JSON. A failure is `400` Problem Details with the `code` `antiforgery_token_invalid`. Authorization runs before the filter, so an unauthenticated unsafe request to a protected endpoint is answered `401` first.
- A token is bound to the identity it was issued for. The frontend keeps the token in memory only, fetches it when needed, forgets it after signing in and out, and repeats a rejected request once with a new token.

### Rate limiting

- The built-in rate limiter applies to sign-in (10 requests a minute) and registration (5 requests an hour), per client IP address, as fixed windows. Google's notifications are limited to 600 a minute per client address. Starting a connection to Google is limited as sign-in is, per client address, and asking to sync Google now is limited to once a minute for each signed-in user. A request counts whether or not it succeeds. Over the limit, the answer is `429` with `Retry-After` and Problem Details. The `RateLimiting` configuration section overrides the limits, and an invalid value stops the API from starting.
- The client address is the connection's remote address. Forwarded headers are trusted only from the proxies listed in `ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks`, and not at all when neither is set. A deployment behind a reverse proxy must configure them, both for the limiter and so that the API sees HTTPS. In development the Vite proxy makes every request come from one address, so all clients share one limit, which is acceptable locally.
- Sign-in answers a wrong password, an unknown account and a locked account identically, and logs the reason without the email address.

### Registration

- `Registration:Enabled` controls registration. It is `true` in Development and `false` in every other environment unless configured. When it is `false`, the endpoint is not mapped, so it does not exist.
- Registering reveals whether an address is already registered, because the answer to an existing address is `409`. This is a known limitation. A response that does not reveal it needs email, which is **not yet implemented**.
- Email verification, password recovery, external sign-in providers (including Google) and two-factor authentication are **not yet implemented**. The Identity schema is the full one (external logins, tokens, claims, roles), so these can be added without changing the user model, sessions or ownership. External logins attach to a user by their `Guid`, never by matching an unverified email address. A deployment that holds real data needs a decision on recovery and verification, and a way to create the first user while registration is off.

### Ownership and isolation

- Every user-owned entity implements `IOwnedByUser` (`OwnerId`, a `Guid`). The conventions are applied in `NexusDbContext` to every entity in the model that implements it: a global query filter that limits queries to the current user, a required foreign key to the user with cascading delete, and an owner that EF refuses to change after the record is saved.
- **The query filter is one layer, and not a security boundary on its own.** It does not apply to inserts, `IgnoreQueryFilters()` removes it, and raw SQL and bulk commands bypass it. So `NexusDbContext` also checks every save: an added record has its owner set to the current user when it has none and is refused when it names another user; a changed or deleted record must belong to the current user and must not have a changed owner; and a context with no authenticated user cannot write owned data at all. A violation throws, and nothing is saved. The check is in the context, and not in a save interceptor, so that it cannot be left out of a registration.
- The filter reads `ICurrentUser`, which has no value for an anonymous context, so such a context reads no owned rows.
- **Background work.** The calendar sync runs without a request, and a notification from Google arrives without a user. Two queries ignore the query filter, one for each: which accounts are due (`DueCalendarAccounts`), and whose a notification is (`CalendarChannelLookup`, which answers only for a channel identifier and secret that both match). Both return account and owner identifiers only, and neither writes. Each account is then synced in a scope of its own that acts for its owner (`ActingOwner`), so every query and save passes the same filter and checks as a request by that owner. The acting owner is set once for a scope, only by the sync runner, and is never used when there is a request.
- The server generates the identifier of every owned record. A create request has no identifier, owner or user property, and one that a client sends anyway is not read. An update names its record through the route only. `OwnerId` is taken only from the authenticated user, through `ICurrentUser`. The one-row-per-user preferences record is keyed by its owner.
- A record that belongs to another user is indistinguishable from one that does not exist: the answer is `404`, never `403`. `403` is for a policy failure.
- Guards: a test fails if an `IOwnedByUser` entity has no query filter, no single-column foreign key to the user or a changeable owner; if `IgnoreQueryFilters` appears anywhere in the source but those two queries; if anything but the sync runner says whom a scope acts for; if raw SQL is used outside the migrations and the health check; if a request type has an identifier, owner or user property other than the listed references (`ProjectId` on the two task requests and on a project association, `ParentFolderId` on the two folder requests, `FolderId` on the two note requests, and `CalendarId` on the request that creates an event; `TimeZoneId` names a time zone, not a record, and is not counted); or if any code but `HttpContextCurrentUser` reads claims to find the user.
- Cross-user behaviour is tested through the API and at the data layer, with projects, tasks, notes, attachments, calendars and events, and with a test-only owned entity that exists only in the test project.

### Relationships between owned records

A query filter does not stop one record from referring to another user's record, so a reference is protected twice:

- **In the database.** `Tasks (OwnerId, ProjectId)` is a foreign key to `Projects (OwnerId, Id)`, which has a unique constraint for that purpose. A task can only name a project with the same owner. A task without a project is not checked. The key is `ON DELETE RESTRICT`, so a project that still has tasks cannot be deleted.
- **In the application.** The task service checks that a named project is the caller's. A project that does not exist and another user's project give the same `400` on `projectId`, so nothing is revealed. Filtering the task list by such a project returns an empty page.

Notes use the same protection: a folder's parent, a note's folder, an attachment's note and the project of a folder or note are all foreign keys that include the owner, and the Notes service checks that each reference in a request is the caller's.

The calendar does too: `CalendarEvents (OwnerId, CalendarId)` is a foreign key to `Calendars (OwnerId, Id)`, an occurrence's row is tied to its series by `(OwnerId, CalendarId, RecurringEventId)`, and an event that names a calendar which is not the caller's is refused with the same `400` on `calendarId` as one that does not exist. Task and project entries are read from the caller's own records, and no calendar table refers to them.

**Deleting a project keeps its tasks, notes and folders.** The project service opens a transaction, asks the Tasks module to unlink the tasks (`ITaskService.UnlinkFromProjectAsync`) and the Notes module to clear the associations (`INoteService.ClearProjectAssociationsAsync`), both on the same context, and deletes the project. If any step fails, nothing changes. If something is linked to the project meanwhile, the database refuses the delete and the answer is `409`.

### Current user

`ICurrentUser` is defined in `Nexus.Application` and exposes only the identifier of the authenticated user (`null` when there is none). `Nexus.Api` implements it from the claims that the cookie handler validated for the request, and outside a request from the acting owner of background work. A use case that needs a user fails when there is none.

### Preferences

`GET` and `PUT /api/v1/me/preferences` read and write the theme (`system`, `light`, `dark`), the accent (`blue`, `teal`, `violet`, `rose`) and the time zone (`timeZoneId`, an IANA name or null) of the signed-in user. They need authentication and name no user. `GET` returns the defaults with `isSaved: false` when nothing is saved. A `PUT` without a time zone keeps the saved one, so that a change of appearance never clears it, and a name the runtime does not know is `400` with the code `invalid_time_zone`. `PUT` is an atomic update followed by an insert when there is no row, and a first save that loses a race repeats the update, so concurrent and repeated requests have the same result, and the last write wins.

## 7. Persistence and data modelling

- Schema changes use EF Core migrations. Deployed databases are never created with `EnsureCreated`.
- Migrations are applied by the operator with `dotnet ef database update` (see [Backend development](../operations/backend-development.md)), never when the application starts. They are additive and reversible:

| Migration | Creates |
|---|---|
| `InitialIdentityAndPreferences` | The Identity store schema and `UserPreferences` |
| `AddProjects` | `Projects`: name, description, status (`Active`, `Archived`), created, updated and archived instants. Unique `(OwnerId, Id)`, an index on `(OwnerId, Status, Name)`, and checks on the name, the status and that the archive instant matches the status |
| `AddTasks` | `Tasks`: title, description, optional project, status, created, updated and completed instants, the composite foreign key to `Projects`, and indexes on `(OwnerId, ProjectId, Status)` and `(OwnerId, Status, CreatedUtc)` |
| `AddTaskPriorityAndDueDate` | `Tasks.Priority` and `Tasks.DueDate` (`date`), and an index on `(OwnerId, Status, DueDate)` |
| `AddWorkflowKeysAndHistory` | The five statuses (`smallint`, 0 to 4) with `StatusBeforeBlock` and `StatusReason`, priority 1 to 5 with default 3, `Projects.KeyPrefix`, `Tasks.KeyPrefix` and `KeyNumber`, the `TaskKeySpaces` counters and the `TaskHistory` table. It maps existing statuses and priorities, gives existing projects a prefix and numbers existing tasks in the order they were created |
| `AddTaskCommentsAndStartDate` | `TaskComments` and `Tasks.StartDate` (`date`, never after the due date) |
| `AddProjectTargetDate` | `Projects.TargetDate` (`date`, optional) |
| `AddNotes` | `NoteFolders` (parent, name, position, project state) and `Notes` (folder, title, `jsonb` content, plain text, position, project state), with composite foreign keys that cascade from a folder to its contents and restrict the deletion of a referenced project |
| `AddNoteAttachments` | `NoteAttachments` (note, file name, kind, content type, size, unreferenced instant) and `NoteAttachmentContents` (`bytea`), both removed with their note |
| `AddUserTimeZone` | `UserPreferences.TimeZoneId` |
| `AddTaskAndProjectDateIndexes` | Partial indexes on `Tasks (OwnerId, DueDate)` and `Projects (OwnerId, TargetDate)`, for reading a range of dates |
| `AddCalendars` | `Calendars` (kind, name, colour, visibility, position). One calendar of each kind for each owner, and a unique `(OwnerId, Id)` |
| `AddCalendarEvents` | `CalendarEvents`, with the composite foreign key to `Calendars`, a check that a row holds either all-day dates or a timed range, and indexes for range reads |
| `AddCalendarRecurrence` | The repeat rule, the series and original start of an occurrence's row, and its status, with a composite foreign key to the series, one row for each occurrence, and checks that a row is a single event, a series or an occurrence |
| `AddGoogleCalendarAccounts` | `CalendarAccounts`, `CalendarAuthorisations` and `ExternalCalendarSyncStates`; on `Calendars` the account, the provider's identifier and role, and whether it is chosen and could be changed; on `CalendarEvents` the provider's identifier, version and link. One Google account for each owner. Reverting it deletes the mirrored Google calendars and events |
| `AddCalendarSyncOperations` | `CalendarSyncOperations` (the outbox) and `CalendarSyncNotices`, each with the owner in its foreign keys, and `CalendarEvents.GuestCount` |
| `AddCalendarPushChannels` | On `ExternalCalendarSyncStates`, the notification channel: identifier, resource, hash of its secret and expiry, with a unique identifier |

- The concurrency token of projects, tasks, comments, folders, notes, calendars and events is PostgreSQL's `xmin` system column. The migration code lists it, and no physical column is created.
- `TaskHistory` and `TaskComments` refer to their task with a composite foreign key `(OwnerId, TaskId)`, so neither can belong to another owner's task, and both are removed with it.
- Project progress, status counts and key figures are calculated from the tasks when a project is read, and are never stored. A page of projects takes one grouped query for all their counts.
- Foreign keys, unique constraints, indexes and delete behaviour are defined deliberately for each entity.
- Instants are stored in UTC. Timezone identifiers are retained where recurring local-time behaviour requires them. A due date is a calendar date (`date`), with no time and no time zone.
- Multi-entity operations that must succeed or fail together use database transactions.
- Financial values, when introduced, use decimal types with explicit currency codes.

## 8. API conventions

- Routes are versioned under `/api/v1/`.
- Endpoints accept and return DTOs. EF Core entities are never exposed.
- Input is validated at the API and application boundaries.
- Errors use Problem Details.
- Every user-specific endpoint applies authentication and ownership checks. Authentication failures are `401`, policy failures `403`, and another user's record `404`.
- The OpenAPI document describes the API. It is served at `/openapi/v1.json` in the Development environment only.
- Logs are written to the console as JSON, one object per line, with log scopes enabled. The `traceId` of a Problem Details response can be matched to the log lines of the same request through their `TraceId` scope. No logging package is used. See [Backend development](../operations/backend-development.md).
- Endpoints:

| Endpoint | Description |
|---|---|
| `GET /api/v1/health` | Runs a query against the database and returns `200`, or `503` as Problem Details when the database is unreachable |
| `GET /api/v1/auth/antiforgery` | Issues an antiforgery token for the current identity. Anonymous, not cached |
| `POST /api/v1/auth/register` | Creates an account and signs in. Only mapped when `Registration:Enabled` is true. Rate limited |
| `POST /api/v1/auth/sign-in` | Signs in. Rate limited |
| `POST /api/v1/auth/sign-out` | Ends the session. Works without one |
| `GET /api/v1/me` | The signed-in user's identifier and email address |
| `GET /api/v1/me/preferences`, `PUT /api/v1/me/preferences` | The signed-in user's appearance preferences and time zone |
| `GET /api/v1/projects`, `POST /api/v1/projects` | List and create projects |
| `GET /api/v1/projects/key-suggestion` | A free key prefix for a name |
| `GET`, `PUT`, `DELETE /api/v1/projects/{id}` | Read, replace and delete a project |
| `POST /api/v1/projects/{id}/archive`, `.../unarchive` | Archive and restore a project |
| `GET /api/v1/tasks`, `POST /api/v1/tasks` | List and create tasks |
| `GET`, `PUT`, `DELETE /api/v1/tasks/{id}` | Read, replace and delete a task |
| `POST /api/v1/tasks/{id}/moves` | Move a task through the workflow |
| `GET /api/v1/tasks/{id}/history`, `.../feed` | A task's changes, and its changes and comments together |
| `GET`, `POST /api/v1/tasks/{id}/comments`, `PUT`, `DELETE .../comments/{commentId}` | A task's comments |
| `GET /api/v1/projects/{id}/activity` | The changes to a project's tasks |
| `GET /api/v1/notes/tree` | Every folder and note, with positions, versions and project association, and no content |
| `POST /api/v1/note-folders`, `PUT /api/v1/note-folders/{id}` | Create a folder, and replace its name and project state |
| `POST /api/v1/note-folders/{id}/move`, `POST /api/v1/notes/{id}/move` | Move an item to a parent and position |
| `GET /api/v1/note-folders/{id}/deletion-summary`, `DELETE /api/v1/note-folders/{id}` | Count and delete a folder with everything inside it |
| `POST /api/v1/notes`, `GET`, `PUT`, `DELETE /api/v1/notes/{id}` | Create, read, save and delete a note |
| `GET /api/v1/notes/search` | Notes whose title or text holds the search text |
| `POST /api/v1/notes/{id}/attachments`, `GET`, `DELETE .../attachments/{attachmentId}` | Upload, read and delete a file |
| `GET /api/v1/calendars`, `PUT /api/v1/calendars/{id}` | List the calendars, and change a calendar's visibility, colour and position |
| `GET /api/v1/calendar/items?from=&to=` | Events, task due dates and project target dates between two instants |
| `POST /api/v1/calendar/events`, `GET`, `PUT`, `DELETE .../events/{id}` | Create, read, replace and delete an event, or with `scope` and `occurrenceStart` part of a series |
| `POST /api/v1/calendar/events/{id}/reschedule` | Move or resize an event or occurrences |
| `GET /api/v1/calendar/google` | Whether Google is set up and connected, and how its sync is doing |
| `POST /api/v1/calendar/google/authorisations`, `.../complete`; `GET /api/v1/calendar/google/callback` | Start and finish a connection. The callback is the only anonymous one |
| `GET /api/v1/calendar/google/calendars`, `PUT .../calendars/{calendarId}` | The account's calendars, and choose one |
| `POST /api/v1/calendar/google/sync`, `POST .../disconnect` | Sync now (`202`), and disconnect (`confirm: true`) |
| `GET /api/v1/calendar/notices`, `POST .../notices/{id}/dismiss` | What the sync did that the user should know, and dismissing it |
| `POST /api/v1/calendar/events/{id}/retry`, `.../discard` | Send a refused change again, or give it up |
| `POST /api/v1/calendar/google/notifications` | Google says a watched calendar changed. Anonymous, and only there when push is enabled |
| `POST /api/v1/tasks/{id}/due-date`, `POST /api/v1/projects/{id}/target-date` | Change only a task's due date, or a project's target date |

- Every request whose method is not `GET`, `HEAD`, `OPTIONS` or `TRACE` needs an antiforgery token (section 6).

### Module conventions

The project, task, note and calendar endpoints follow these, and later modules use the same shared types.

- **Results.** A service returns `ServiceResult<T>` or `ServiceResult`, mapped to HTTP in `ServiceResultHttp`: `200` or `201` with a `Location`, `204`, `404`, `400` validation Problem Details, `409` with the code `concurrency_conflict` or a more exact one, or `403` with a code where the record is the caller's own and may not be changed in that way.
- **Ownership.** Every endpoint needs authentication, and no request names a user. Identifiers are generated by the server, and properties of a request body that are not editable are not read.
- **Validation.** Surrounding white space is trimmed and nothing else is altered. A project name (1 to 120), a task title (1 to 200), a comment (1 to 4000) and the reason for blocking or cancelling (1 to 500) are required. Descriptions (up to 2000 and 4000), comments and reasons may contain line breaks and tabs, and an empty description is stored as none. Other control characters are rejected. Lengths are counted as `string.Length`. All problems are reported together, keyed by field, and no message repeats the input. Query values are read by the endpoint, so a bad one is reported on its own field.
- **Updates and concurrency.** `PUT` is a full replacement: an omitted optional field is cleared, an omitted priority becomes 3, and an omitted key prefix is kept. It requires the `version` from a response, and a stale one is `409`, also when the request would change nothing. Archive, unarchive and delete need no version, except that deleting a calendar event, or part of a series, does ([ADR-0007](../adr/0007-calendar-recurrence.md)); archive and unarchive are idempotent and leave `updatedUtc` and the version alone when nothing changes.
- **Moves.** `POST .../moves` takes a `move` and, for `block` and `cancel`, a `reason`. A move that the current status does not allow is `409` with the code `move_not_allowed` and changes nothing. Each task response lists its allowed `moves`, with the target status, where the control belongs (`next`, `previous`, `more`) and whether a reason is needed.
- **Keys.** See [ADR-0004](../adr/0004-task-workflow-keys-and-history.md).
- **Lists.** `page` (from 1) and `pageSize` (1 to 200, default 50) return `items`, `page`, `pageSize` and `totalCount`. Every order ends with the identifier, so pages neither repeat nor skip rows.
- **Search.** `q` matches part of a project's name, or of a task's title or key, ignoring case, with `%`, `_` and `\` taken literally. It is trimmed and at most 100 characters. It is not accent-insensitive, and it does not search descriptions or comments.
- **Project lists** take `status` (`active` by default, `archived`, `all`), `q`, `sort` (`name`, `created`, `updated`) and `direction` (`asc` by default, `desc`).
- **Task lists** take `status` (`all` by default, `open` for to do, in progress and blocked, or status names separated by commas), `projectId` (an identifier or `none`), `priority` (1 to 5), `due`, `today`, `q`, `sort` (`key`, `title`, `status`, `priority`, `dueDate`, `project`, `created`) and `direction`. Without `sort` the order is priority, then due date with undated tasks last, then key. Every order ends with the key, in natural order, so `WEB-3` comes before `WEB-11`. Status sorts in workflow order. Tasks without a due date or project come last in both directions.
- **Due windows.** `due` is `overdue` (open and due before today), `today`, `upcoming` (after today), `attention` (open, and overdue or due within seven days) or `none`. All but `none` need `today` (`YYYY-MM-DD`), the caller's local date. A date more than two days from the server's UTC date is rejected.
- **Progress and figures.** A project response has `progress` (tasks done over all tasks except cancelled ones, rounded down, 0 when there are none), `statusCounts`, and, when one project is read with `today`, `kpis`: each with a key, title, format (`percent` or `count`), value and detail. The figures are progress, overdue and due in seven days, today included.
- **Logging.** Identifiers and outcomes only, never names, titles, descriptions, comments, reasons or search text.

## 9. Frontend architecture

- The application is a single-page application built with React, TypeScript and Vite.
- It is organised by feature under `src/frontend/src/features/`. Shared UI primitives belong in the design system and shared components.
- API calls go through a consistent service layer, using relative `/api/...` paths.
- In development, Vite proxies `/api` to the ASP.NET Core backend. The frontend does not hard-code a backend origin.
- Loading, empty, error and success states are handled for every data-backed view.
- Global state libraries are not used until shared state justifies one.

Implemented so far:

- Routing with React Router: the home page (`/`), tasks (`/tasks`, `/tasks/:taskId`), notes (`/notes`, `/notes/:noteId`), projects (`/projects`, `/projects/:projectId`), the calendar (`/calendar`, `/calendar/settings`), the sign-in page (`/sign-in`), the registration page (`/register`) and a not-found page. All but sign-in and registration are protected routes and need a signed-in user. A single task (`/tasks/:taskId`) shows breadcrumbs above its title. All protected pages share an application shell with a skip link, a header, a primary navigation and a `main` landmark. The navigation links to Home, Tasks, Notes, Projects and Calendar. On narrow screens the navigation is a menu opened from the header.
- The `tasks` and `projects` features hold their API clients, pages and dialogs. The project page shows its key figures above Overview, Board, Tasks, Notes and Timeline tabs, with the tab in the address. Task lists are tables built from column definitions (`DataTable`), sorted by their headings. List filters, search, sort and page are kept in the address, so that reload, links and the back button work. Dialogs link server and client validation to fields, and on a `409` offer to load the latest version without discarding what was typed until the user chooses. Destructive actions are confirmed.
- Data is loaded with `shared/api/useApiResource.ts`, a hook keyed by what it loads. Loading is derived from whether the stored answer belongs to the current key, `useEffectEvent` reads the load function, a superseded request is aborted, and `refresh` reloads while keeping the content on screen. There is no cache and no data-fetching or state library.
- The service layer is `shared/api/http.ts`. It accepts only relative `/api/` paths, checks each response body with a parse function, and reports failures, including Problem Details responses (with their `code` and field errors), as `ApiError`. It supports `GET`, `POST`, `PUT` and `DELETE`, with a JSON or multipart body; attaches the antiforgery token (`shared/api/antiforgery.ts`) to unsafe requests; repeats a rejected request once with a new token; and tells one registered handler when a request that needed a session gets `401`.
- The `notes` feature is one screen with two panels: the tree of folders and notes with its search, and the open notes with their tabs. On narrow screens the tree is a drawer. It follows the ARIA tree pattern, with keyboard equivalents for every drag, which uses `@dnd-kit/core`. Up to 12 notes are open at once, each with its own editor and undo history while the page is shown. The open tabs and open folders are kept per account in browser storage, as identifiers only, and are removed on sign-out. The page, with the editor, is loaded when Notes is first opened.
- The `calendar` feature is one screen with a sidebar of calendars and a main area with month, week and day grids, which are NEXUS's own components; drag and resize use `@dnd-kit/core`. The view and date are kept in the address, and remembered per account in browser storage, which sign-out clears. What a move or resize means for each kind of entry is a set of pure functions, shared by dragging and the keyboard. A move is shown at once and undone if the server refuses it. The calendar pages are loaded when first opened.
- The `system-status` feature calls `GET /api/v1/health` and shows loading, success and error states.
- The `dashboard` feature provides the home page: a greeting for the time of day, today's date, and a fixed grid of cards holding the system status card and a link card for Tasks, Notes, Projects and Calendar. See section 11 for what is not yet implemented.
- Due dates are handled as `YYYY-MM-DD` text (`shared/dates.ts`). Today is taken from the device's local date for every request that needs it, and a date is never converted through a local instant, so it cannot shift by a day.
- Styling is plain CSS with semantic design tokens (`src/styles/tokens.css`). Each colour is declared once for the light and dark schemes, which follow the operating system setting unless the user chooses one. The accent colour is a group of tokens with four presets. The colour pairs meet WCAG AA contrast in both schemes for every accent, and a test enforces it. The theme and accent are chosen in the Appearance dialog. An anonymous visitor's choice is saved in the browser on that device. A signed-in user's choice is saved with their account.
- The design system is a set of shared components in `src/shared/ui/` with plain CSS beside each: `Button`, `Card`, `Icon`, the form controls `TextField`, `TextArea`, `SelectField`, `Checkbox` and `RadioGroup`, `Dialog` (the native `dialog` element), `ConfirmDialog`, `FormAlert`, `SearchForm`, `Pagination`, `StatusBadge`, `ProgressBar`, `EmptyState` and `LoadingState`.
- After a client-side navigation, focus moves to the `main` landmark. Automated accessibility checks (axe-core) run in the component tests.
- The browser tab title is set per page.

- The `auth` feature holds the authentication state (`AuthProvider`, `useAuth`): loading, signed in, anonymous (and why: first visit, ended session, or signed out) or error. The session itself is the HTTP-only cookie, so nothing about it is kept in browser storage. `RequireAuth` guards the protected routes and sends an anonymous visitor to `/sign-in`, with the page they asked for in `returnTo`. `returnTo` accepts only a path within the application: a single leading `/`, no `//`, no backslash, no control characters, and not an authentication page. `AuthLayout` frames the sign-in and registration pages, keeps the Appearance control available to anonymous visitors, and sends a signed-in user onwards. The forms link each error to its field, move focus to the first field with a problem, disable the button while the request runs, and show one message for a wrong password or an unknown account. `AccountMenu` in the header shows who is signed in and signs out.
- Appearance has three places it can come from. Browser storage `nexus.appearance` holds the **device appearance**, which an anonymous visitor chooses and which an account never changes. For a signed-in user, the **account's preferences on the server are the authority**: they are loaded once after sign-in and applied. If the account has none, the device appearance is adopted and saved to it. A change is applied at once and saved to the account (a quick series is coalesced, and the newest wins). A change made while the preferences are still loading wins, but only for the parts that changed. The user's choice is also cached in `nexus.appearance.account` together with the account's identifier, only so that the next page load paints without a flash. Signing out, or finding that the session has ended, removes that cache and returns to the device appearance, so the next person never starts from the previous user's choice. If the account cannot be reached, the appearance still works on this device, and the Appearance dialog says that the change could not be saved to the account.

See [Frontend development](../operations/frontend-development.md).

## 10. Notes

The decisions are recorded in [ADR-0005](../adr/0005-notes-content-tree-and-project-association.md) and [ADR-0006](../adr/0006-note-attachment-storage.md).

### Tree

- A folder or note has a parent folder or is at the root, and a position among the folders and notes that share that parent. New items go to the end. Nothing is sorted by name or kind, names and titles need not be unique, and depth is unlimited.
- A move names a parent and, optionally, a position among the parent's other items. A folder cannot go into itself or a folder inside it. Only the moved item's last-modified instant changes; renumbering its new neighbours is not a change to them.
- Creating inside a folder, moving and deleting a folder run in serializable transactions and are retried when they lose a race.

### Content

- The stored document may hold paragraphs, headings of levels 1 to 3, bulleted, numbered and task lists, tables of at most 10 columns and 50 rows without merged cells, images, attachment blocks and line breaks, with bold, italic, underline, strikethrough, a text size from a fixed list (12 to 48 pixels) and links (`http`, `https` and `mailto` only). Paragraphs and headings are aligned left, centre or right. An image has a width of 10 to 100 percent.
- A document is at most 1 MB of JSON, 30 levels deep and 20,000 nodes. An image or attachment block names an attachment of the same note. Anything else is refused. In the editor, a paste or drop that would take a table past its limits is left out, and the user is told.
- Titles are 1 to 200 characters and folder names 1 to 120, after trimming.

### Project association

- The API gives each folder and note its state (`inherit`, `project`, `none`) and the effective project, its source (`explicit`, `inherited`, `none`) and the folder it is inherited from. The client shows these and computes none of them.
- A move never changes a state. Its answer says how many of the moved items now have a different effective project. Archived projects can be chosen.

### Search

- `q` matches part of a title or of the text, ignoring case, with `%`, `_` and `\` taken literally, across every folder. Folder names, file names and file contents are not searched. It is not accent-insensitive.
- Each result has its folder path and a plain-text snippet around the first match. Results are ordered by title and paged; the page shows the first 200.

### Saving

- There is no Save button. A change is saved 1.5 seconds after the last one, and no later than 10 seconds after the first unsaved one, and at once on switching notes or tabs, leaving the title, leaving Notes, or the window losing focus.
- One save for a note is in flight at a time. A failure is retried after 2, 5, 15 and then every 30 seconds. While a change is unsaved, a copy is kept in the browser, and a copy that differs from the server is offered for restore when the note is opened. Restoring a copy follows the same rule: it asks only if the title or content changed on the server after the copy was written, or the project was changed differently on both sides. A move or renumbering alone does not ask.
- A save that meets a newer version reads the note again. If the title and content there are unchanged, the save is sent over the new version, and a project changed on only one side is kept. If the title or content changed, or the project was changed differently on both sides, nothing is written until the user chooses to reload, keeping their text to copy from, or to replace the other version.
- Closing a tab saves first, and a tab that cannot be saved stays open. Signing out saves first, and asks before leaving anything unsaved.
- Only the signed-in account saves. When a session ends, the open notes are held until that account signs in again.
- Deleting a note or folder also removes the copies of its notes that the same browser holds.

### Attachments

- Images are placed in the text. Other files appear in the text as blocks with their name, type and size. A collapsible list at the foot of the note shows every file, including any that the text no longer refers to.
- Removing a file asks first, and deletes its bytes. A file that an edit drops from the text is deleted after 24 hours, when its owner next saves or uploads.
- Upload bodies and the save request are limited to the sizes above before they are read.
- The quota is checked and the file stored in one serializable transaction, so that uploads sent together cannot exceed it between them.

## 11. Dashboard architecture

The home page shows a fixed grid of cards (see section 9). Task and project widgets, the widget registry, saved layouts and rearranging are **Not yet implemented**. The agreed design is:

- A widget registry. Each widget registers a stable key, metadata, supported size variants, configuration defaults and a render component. The dashboard resolves saved widget instances against the registry.
- Per-user layout configuration, validated on the server and stored with a schema version. Unknown widget types are tolerated.
- Constrained grid placement with supported size variants. Keyboard and non-drag alternatives are provided for rearranging widgets.
- Semantic design tokens for surfaces, text, borders, spacing, typography and accent colours, with light and dark themes. Users choose theme and accent preferences, not CSS.

## 12. Calendar and time model

### Calendars and entries

- Every account has three calendars, created the first time they are read: **NEXUS Personal** holds events; **NEXUS Tasks** and **NEXUS Projects** hold no rows. Each has a visibility and one of eight colour presets, saved with the account. Hiding a calendar deletes nothing, and needs no new read of the entries.
- A task's due date and a project's target date appear as entries computed when a range is read. Nothing is copied, so there is nothing to synchronise: removing the date, or the record, removes the entry. Done tasks are struck through, cancelled tasks are left out, and archived projects are shown only when the user asks. The calendar reads the Tasks and Projects tables and never writes them; a drag calls the narrow endpoint of the owning module, which needs the current `version` and, for a task, records the change in its history.
- Events have a title (1 to 200 characters), an optional description (up to 4000, plain text) and location (up to 300), and dates from 2000 to 2100. The calendar of an event cannot be changed. Deleting an event needs its current `version`, so that an event changed elsewhere is not deleted unseen.

### Time

- An **all-day** event has a start date and an exclusive end date, and no time zone. It does not move when the viewer's zone changes, and neither do due dates and target dates.
- A **timed** event has wall-clock start and end times in its own IANA zone, and the same two moments in UTC, which range reads use. It must end after it starts, judged by the instants.
- Daylight saving time follows RFC 5545: a wall-clock time that the clocks skip is moved on by the length of the gap, and the answer carries the warning `nonexistent_local_time`; a time that happens twice takes the earlier instant. The editor says which applies before saving. The server (`ZonedTime`) and the client apply the same rule.
- The user's zone is stored with their preferences. It is taken from the device on the first visit to the calendar, can be changed in calendar settings, and decides how times are shown and which days a range covers. Changing it never moves an event.
- Time zone data comes from the runtime and the browser. A name the server's runtime does not know is refused.

### Range reads

`GET /api/v1/calendar/items` takes `from` and `to` as instants (`YYYY-MM-DDTHH:mm:ssZ`), at most 93 days apart, and returns events that overlap the range, and task and project entries whose day in the user's zone is in it, at most 2,000 in all, with `truncated: true` when there are more. Hidden calendars are included, and the client applies visibility.

### Views and interaction

- Month (six weeks from a Monday, with "+ N more" opening the day), week and day. There is no agenda view. The calendar uses the whole window, and the view is chosen from a list.
- Events can be created from a day or a time slot, edited, deleted, moved and resized in quarter hours. A task or project entry moves to another date only. A repeating event first asks which occurrences a change, move or deletion is for.
- The grid has one tab stop, moved with the arrow keys, Home, End, Page Up and Page Down. On an entry, Alt with Left or Right moves it a day; in week and day, Alt with Up or Down moves a timed event a quarter of an hour, and Alt with Shift and Up or Down changes its length (an all-day event by a day). The page cancels these keys while an entry has focus, because Alt with Left is also the browser's Back shortcut.

### Repeating events

The decisions are recorded in [ADR-0007](../adr/0007-calendar-recurrence.md).

- A series is one row that holds its first occurrence and an RFC 5545 `RRULE`. An occurrence changed or deleted on its own is a further row (`confirmed` or `cancelled`) that names the series and the occurrence's **original start**: its date and time in the series' zone, as the rule gives it, so that a change of clocks does not change which occurrence is meant. The other occurrences are never stored; they are worked out when a range is read.
- NEXUS writes a subset of RFC 5545: daily, weekly on chosen days, monthly on a day of the month, on the first to fourth or the last weekday, and yearly, each every 1 to 99 units, ending never or with `UNTIL`. A number of occurrences (1 to 999) is turned into the `UNTIL` of the last of them when the series is saved, so that splitting a series needs no counting. A month without the day, and a year without 29 February, are skipped. The start date is always the first occurrence, and must be a day the rule includes.
- Expansion is Ical.Net's, behind `IRecurrenceExpander`, and is calendar arithmetic only: dates without a time or zone. The time of day and zone are applied by the domain, so a series reads the clocks as a single event does. An occurrence starts at the series' wall-clock time and lasts as long as the first. A series stores its times as typed, also a time that does not exist on the day it starts.
- A change, move or deletion names a **scope**: `occurrence`, `following` or `series`, with the occurrence's original start.
  - `occurrence` writes that occurrence's own row. It cannot change the rule.
  - `following` ends the series the day before and starts a new one from the occurrence, which takes the later occurrence rows with it. On the first occurrence it is the whole series. An edit of the last occurrence is refused (`series_has_no_later_occurrences`), since nothing follows it.
  - `series` changes the series. What the request changed about the occurrence is applied to the series: its text, and the difference in start and length.
- An occurrence row survives a change to the series while the series still has an occurrence at its original start. A new time of day or zone therefore resets all of them, and a new rule or date those it no longer matches. A field an occurrence had not changed follows the series.
- With `preview=true`, a `PUT` or a reschedule saves nothing and answers `{ "reset": [{ "occurrenceStart", "title", "deleted" }] }`: the changed occurrences that would lose their changes, and the deleted ones that would be back. The client asks for this before changing more than one occurrence, lists them, and saves only if the user confirms.
- Every change to a series also changes the series' own row, so the series' `version` covers all its occurrences.
- The browser expands the same subset for the editor's preview. The server's and the browser's tests read the same cases (`tests/fixtures/recurrence-cases.json`).

#### The recurrence object

A request that creates or changes an event may carry `recurrence`:

| Property | Values | Meaning |
|---|---|---|
| `frequency` | `daily`, `weekly`, `monthly`, `yearly` | Required |
| `interval` | 1 to 99 | Every how many days, weeks, months or years. 1 when left out |
| `weekdays` | `mo`, `tu`, `we`, `th`, `fr`, `sa`, `su` | The days of a weekly rule, at least one. Ignored for the others |
| `monthlyMode` | `dayOfMonth`, `nthWeekday`, `lastWeekday` | The days of a monthly rule, read from the start date. `dayOfMonth` when left out. `nthWeekday` needs a start on the 28th or earlier, and `lastWeekday` a start on the last such weekday of its month |
| `ends` | `never`, `onDate`, `after` | `never` when left out |
| `until` | `YYYY-MM-DD` | With `onDate`: the last day an occurrence may start on, in the series' zone. Not before the start |
| `count` | 1 to 999 | With `after`: how many occurrences |

A response's `recurrence` is `{ "frequency", "interval", "weekdays", "monthlyMode", "until" }`, or null when the event does not repeat. `weekdays` is empty and `monthlyMode` null where they do not apply, and a count has become `until`. An event response also has `isRecurring`, `isException` and `occurrenceStart`.

- Problems are reported on `recurrence.interval`, `recurrence.weekdays`, `recurrence.monthlyMode`, `recurrence.until` and `recurrence.count`.
- In a change with `scope=series` or `following`, leaving `recurrence` out means that the event no longer repeats. With `scope=occurrence` it is left out, and a different rule is refused. A move (`reschedule`) takes no rule: the days of a weekly rule and the end date move with the series.

### Google Calendar

The decisions are recorded in [ADR-0008](../adr/0008-google-calendar-integration.md).

One Google account for each user can be connected, and its chosen calendars are mirrored into the same tables as NEXUS events. Google is the source of truth for them. NEXUS changes an event there only when the user changes it, in a calendar the user lets NEXUS change. Setup is in [Google Calendar setup](../operations/google-calendar-setup.md). Provider code is in `Nexus.Infrastructure` behind interfaces of `Nexus.Application`, and no Google type leaves it.

**Connecting.** The authorisation code flow with PKCE (S256), asking for `calendar.calendarlist.readonly` and `calendar.events`, and for both or nothing.

1. A signed-in request creates a state value and a code verifier. The database keeps the state's hash and the encrypted verifier for ten minutes, and the browser keeps the state in the `Nexus.CalendarAuth` cookie.
2. Google sends the browser to the callback. The session cookie is `SameSite=Strict` and is not sent on that navigation, so the callback needs no session, **reads and writes nothing**, and redirects to calendar settings with what Google sent after the `#` of the address, which is not sent to any server.
3. The page takes it out of the address and sends it in an ordinary signed-in request with an antiforgery token. The connection is made only if the state matches the cookie, belongs to this user, has not expired and has not been used.

**Tokens.** Only the refresh token is kept, encrypted with AES-256-GCM under a key from configuration, never one from the database. The row names the key, and the ciphertext is bound to its owner and purpose, so it cannot be moved to another account. Access tokens are used and discarded.

**Sync.** A worker inside the API process polls: each connected account is due every five minutes, at once after a change of choice or a request to sync now, and after fifteen minutes when Google limits the rate. A lease on the account keeps two runs apart, and one left by a crashed run expires.

- Each run refreshes the list of calendars, then reads each chosen one: what changed since its sync token, or everything when it has none, when Google refuses the token (`410`), and once every 24 hours. A full read removes what Google no longer returns. The token moves on only after every page has been applied, so an interrupted run is repeated and not lost.
- A calendar Google no longer lists is marked unavailable and its mirrored events are removed. Unchoosing a calendar removes its mirrored events and changes nothing at Google.
- A revoked or expired grant marks the account as needing reconnection. Sync stops and what was read stays on screen. Connecting the same account again keeps the choice of calendars; connecting a different one removes the old one's data.
- Text from Google is untrusted. It is stored as plain text with HTML removed, cut to the lengths of NEXUS events, and only `https` links are kept.
- Only the number of guests of an event is kept (other than the user, rooms not counted), never who they are.
- A Google series keeps Google's rule, which can use more of RFC 5545 than NEXUS writes. The expander applies it with `UNTIL`, `EXDATE`, `RDATE` and the changed occurrences. A rule that repeats within a day, or that cannot be read, is shown once, with the status `series_not_expandable`.
- Calendar identifiers, account names and event text are personal data and are not logged. The HTTP client's request logging is removed, because a calendar identifier is usually an email address.

**Notifications of change.** Off unless `Calendar:Push` is enabled with an `https` address that Google can reach; without it calendars are read every five minutes, and that goes on beside it, since Google does not promise to deliver every notification.

- Each chosen calendar has one channel, opened for seven days, or less if Google says so. Its secret is random, sent to Google, and stored only as a hash. In its last day the worker opens a new channel and then stops the old one. One that has already ended is replaced and the calendar read whole again. A calendar Google will not watch is asked about once a day.
- Channels are stopped when a calendar is unchosen or disappears, and on disconnect, before the grant is withdrawn. A stop that fails is ignored: the channel ends by itself.
- The endpoint needs no session and no antiforgery token. It reads two headers, finds the channel whose identifier and secret hash both match, and answers `200` or `404` with no body, the same for an unknown channel and a wrong secret. The first notification of a channel (`sync`) does nothing else. Any other marks the account as due, and the background sync reads it as its owner. The request reads no event data and writes nothing itself.

**Writing.** Each chosen calendar whose role is owner or writer can be changed unless the user says otherwise; one the user can only read never can (`403`, `calendar_read_only`). A change while the account needs reconnecting is `409` (`google_reauthorisation_required`), and a scoped change to a series whose rule NEXUS cannot describe is `409` (`recurrence_not_editable`); such a series can still be deleted whole.

- A change is saved in NEXUS at once and queued in an outbox in the same transaction (`GoogleOutbox` reads what the save is about to change, so every edit path records the same way). The entry says that it is being sent, and the worker is woken. Each run sends the outbox before it reads.
- A new event gets an identifier chosen by NEXUS, so a create that is repeated after a lost answer is recognised and not made twice. An edit sends only the changed fields, so reminders, guests and everything else at Google stay as they are. Every write uses `sendUpdates=none`.
- An event is read before it is changed or deleted, and written with its `ETag`. When it changed at Google too, the later change wins, by Google's `updated` time against the time of the save here, and a notice says which was replaced. An event Google deleted stays deleted, unless the change here is the later one, when it is created again.
- One occurrence is found at Google by its original start. "This and following" ends the old series and then creates a new one, and removes by name any changed occurrence past the new end.
- While a change is unsent or refused, a read leaves that event as the user made it. Failures to reach Google are retried with growing waits, up to ten times. A refusal keeps the change, marked as not sent with its reason, until the user sends it again or gives it up; a refused deletion is dropped, and the event returns with the next read. A refusal for permission also makes the calendar read only.

**Notices** record what was replaced or refused, a calendar Google no longer lists, and a connection that needs renewing. At most 100 are kept for each account.

**Disconnecting** revokes the grant as far as Google can be reached, and deletes the account, its calendars, their events and sync state, and anything not yet sent, which the confirmation says. NEXUS events are not touched.

Reminders, invitations and editing guests are **not yet implemented**.

## 13. Integrations and AI

One integration is implemented: Google Calendar, read and write, with Google as the source of truth (section 12). No AI features are implemented.

Constraints on every integration, and on AI features when they are introduced:

- Each integration defines its source of truth and whether it is read-only or read-write.
- Provider-specific code lives in infrastructure behind application-layer interfaces.
- Credentials are stored securely, and only the minimum scopes are requested.
- AI components are confined to data the current user is authorised to access. A model never receives unrestricted database or SQL access.
- Model output is treated as untrusted input, validated on the server, and consequential changes require user confirmation.

## 14. Development environment

- **Database:** PostgreSQL runs in a Docker container through Docker Compose. Docker Desktop is required.
- **Backend and frontend:** run natively on Windows. The frontend needs Node.js 22.18 or later.
- **Configuration:** environment-based. Secrets are never committed. Local backend secrets use `dotnet user-secrets`. The database connection string is `ConnectionStrings:Nexus`, and the API fails to start without it. Google Calendar is optional and has its own settings ([setup](../operations/google-calendar-setup.md)).
- **Frontend routing:** Vite's development proxy forwards `/api` to the backend, at `http://localhost:5012` unless `NEXUS_API_URL` is set.

Setup steps are in the [README](../../README.md). Backend and frontend setup, run and test commands are in [Backend development](../operations/backend-development.md) and [Frontend development](../operations/frontend-development.md).

## 15. Testing

- Backend tests run against a separate local PostgreSQL test database. Testcontainers is not used. The test project is `tests/backend/Nexus.Api.Tests` (xUnit v3, run through Microsoft.Testing.Platform). It covers project dependency direction, startup configuration, the health endpoint, API conventions (including Problem Details for unhandled exceptions), logging and test database isolation, and the identity work: registration, sign-in, sign-out and the current user; the password limits; session lifetime, sliding renewal, the absolute limit and the security stamp, with a clock that the tests move; cookie attributes; antiforgery, including a test that every unsafe endpoint rejects a request without a token; `401`, `403` and the absence of redirects; rate limiting, including the shipped defaults and configuration overrides; the ownership architecture guards; and preferences. For projects and tasks it covers the entity, workflow, figure and validation rules; every endpoint, filter, sort and page boundary; history and comments; issue keys, including concurrent creation; cross-user isolation and the database's own refusal of a cross-owner link; project deletion, including rollback and a race, with command interceptors; concurrency; the module boundary; the number of queries a list takes; notes, folders and attachments (the content allow-list, tree rules and races, inheritance, search, saving and version conflicts, upload checks and limits, cascades and isolation); for the calendar, the daylight saving cases in several zones, repeat rules and their expansion, changes and deletions of one, the following and all occurrences, events and their validation, the range read and its limits, date moves, concurrency, cross-user isolation and the database's refusal of a cross-owner event; for Google, against a fake of its APIs with no network calls, every refusal of a connection, token encryption, full and incremental reads, paging, expired sync tokens, series, failures, leases, the background worker and disconnection, writes of every scope, lost and refused answers, each way two changes can cross, notification channels and their renewal, the notification endpoint and its refusals, and that no log holds a code or token; and the migrations, including the mapping of existing data and each one reversing, in a scratch database that the test creates and drops on the same server. The test database is built from the real migrations (`EnsureCreated` is never used), and the test-only entity's table is the only thing added by hand. The test connection string is `ConnectionStrings:NexusTest`, and tests refuse to run against any database other than `nexus_test`. See [Backend development](../operations/backend-development.md).
- Frontend tests use Vitest and Testing Library, run with jsdom, and sit beside the source as `*.test.ts(x)`. They replace `fetch` with a fake API that keeps state like the real one (`src/test/fakeApi.ts`: accounts, the session, preferences and antiforgery tokens that are bound to an identity), and need neither the backend nor the database. They cover the HTTP client and antiforgery handling, the authentication state, protected routes, sign-in, registration, sign-out and ended sessions, the safe return path, the password limits, account-backed appearance (loading, adopting, saving, account switching and failures), the system-status feature, the dashboard home page, routing, the application shell and its navigation, the shared UI components and hooks, the project and task pages and dialogs (every state, the sortable table, the board, the workflow moves, comments and activity, filters in the address, conflicts and failures), the notes screen (the tree, tabs, the editor, attachments, search, and automatic saving with its failures, conflicts and browser copies), the calendar (its date and time-zone arithmetic, repeat rules, what each drag means, the grid layouts, the views, the editor, the choice of occurrences and the keyboard), dates in several time zones, and accessibility audits. The fake API also serves projects, tasks, folders and notes. See [Frontend development](../operations/frontend-development.md).
- Coverage areas: domain and application rules; API validation and authentication; cross-user data isolation; task and project relationships; dashboard layout validation; calendar date and time handling; frontend components and feature behaviour.
- End-to-end tests use Playwright, sit in `src/frontend/e2e/`, and run in Google Chrome against the production build of the frontend, with the API stubbed at the network level. They cover the project and task journeys, the board including dragging, sorting and paging, the notes screen (saving and tabs across a reload, dragging, formatting, search, and keyboard and menu use), the calendar (creating, dragging, resizing and keyboard moves, repeating events, a task moved from its own page, and a narrow screen), local dates either side of midnight in two time zones, 375px layouts, and the application shell and the design system: the Appearance dialog and its focus handling, theme and accent switching, persistence after reload, keyboard navigation, the narrow-screen menu, the anonymous sign-in and registration pages, and axe-core accessibility audits including colour contrast. A second configuration, `playwright.integration.config.ts`, runs the journeys in which nothing is stubbed: the real API, the production build of the frontend and a real PostgreSQL database named `nexus_e2e`. They cover registration, sign-in, sign-out, account preferences that persist across reloads and devices, two users on one browser, antiforgery, cookie attributes, `SameSite=Strict` between two sites, an ended session and an altered cookie, and projects and tasks: persistence, the workflow, comments and history, the default order, conflicts between tabs, deletion keeping tasks, paging, and two users who cannot see or link each other's records; and for notes, folders, formatting, search, images, downloads, project inheritance and deletion, conflicts between windows, size limits and isolation; and for the calendar, events and task dates saved and moved by the real API and hidden from other users, and a repeating event changed one occurrence at a time, from one on, and deleted. See [Frontend development](../operations/frontend-development.md).

## 16. Operations

- Local database backup and restore verification are performed with PowerShell scripts that run `pg_dump` and `pg_restore` inside the PostgreSQL container. Backups are written to the git-ignored `backups/` folder, and restores are verified in a separate scratch database. See [Database backup and restore](../operations/database-backup-restore.md).
- The local database setup is described in [Local database](../operations/local-database.md).
- Attachments are in the database, so backups include them and grow with them.
- Mirrored Google events and the encrypted Google token are in the database. The token's key is not, and is kept apart from backups.
- Backups are manual. Scheduled or automated backups are **not yet implemented**.
- There is no hosted deployment. Deployment, HTTPS, secrets management and monitoring are **not yet implemented**.

## 17. Architecture decision records

ADRs are stored in [docs/adr](../adr/README.md). Each accepted decision records its context, the decision, its consequences and its date.
