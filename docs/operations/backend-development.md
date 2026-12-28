# Backend development

The backend is an ASP.NET Core Web API on .NET 10, in the solution `src/backend/Nexus.slnx`. Project responsibilities are described in the [technical architecture](../architecture/TECHNICAL-ARCHITECTURE.md).

## Prerequisites

- .NET 10 SDK.
- The local PostgreSQL container, running. See [Local database](local-database.md).

## Database connection strings

Connection strings contain the database password, so they are never stored in a committed file. Use `dotnet user-secrets` locally. Take the user, password and port from your `.env` (`POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_PORT`).

API, using the development database:

```powershell
dotnet user-secrets set "ConnectionStrings:Nexus" "Host=localhost;Port=5433;Database=nexus_dev;Username=nexus;Password=<POSTGRES_PASSWORD>" --project src/backend/Nexus.Api
```

Tests, using the separate `nexus_test` database:

```powershell
dotnet user-secrets set "ConnectionStrings:NexusTest" "Host=localhost;Port=5433;Database=nexus_test;Username=nexus;Password=<POSTGRES_PASSWORD>" --project tests/backend/Nexus.Api.Tests
```

The environment variables `ConnectionStrings__Nexus` and `ConnectionStrings__NexusTest` work in place of user secrets. They take precedence over user secrets. The API refuses to start without `ConnectionStrings:Nexus`.

## Apply the migrations

The API never changes the database schema when it starts. Apply the migrations yourself, with the EF Core command-line tool, which the repository pins in `dotnet-tools.json`. Run these from the repository root:

```powershell
dotnet tool restore
```

```powershell
dotnet ef database update --project src/backend/Nexus.Infrastructure --startup-project src/backend/Nexus.Api
```

The tool starts the API's host to find the database, so `ConnectionStrings:Nexus` (user secrets or the environment variable) decides which database it changes. **Check which database that is before running the command.** Migrations are additive and are applied in order. To see what a migration will run without running it:

```powershell
dotnet ef migrations script --idempotent --project src/backend/Nexus.Infrastructure --startup-project src/backend/Nexus.Api
```

To add a migration after changing the model:

```powershell
dotnet ef migrations add <Name> --project src/backend/Nexus.Infrastructure --startup-project src/backend/Nexus.Api --output-dir Persistence/Migrations
```

Review the generated migration before using it. A test fails if the model has changes that no migration contains. The API project carries `Microsoft.EntityFrameworkCore.Design` privately (`PrivateAssets="all"`), because the tool needs an executable startup project. The migrations are `InitialIdentityAndPreferences` (ASP.NET Core Identity's full store schema and `UserPreferences`), `AddProjects`, `AddTasks`, `AddTaskPriorityAndDueDate`, `AddWorkflowKeysAndHistory`, `AddTaskCommentsAndStartDate`, `AddProjectTargetDate`, `AddNotes`, `AddNoteAttachments`, `AddUserTimeZone`, `AddTaskAndProjectDateIndexes`, `AddCalendars`, `AddCalendarEvents`, `AddCalendarRecurrence`, `AddGoogleCalendarAccounts`, `AddCalendarSyncOperations` and `AddCalendarPushChannels`. `AddWorkflowKeysAndHistory` rewrites existing task statuses and priorities and assigns keys, and reverting it loses information, so take a backup first. The generated code of the project and task migrations lists an `xmin` column. That is expected: `xmin` is a system column that PostgreSQL gives every row, and the SQL that runs creates no column. After adding a migration, do not pass `--no-build` to `dotnet ef` until the project has been built again, because the tool would not see the new files. To try a migration without touching the development database, apply it to an empty database of your own, for example a second PostgreSQL container with its own volume and port.

## Accounts and local sign-in

Registration is enabled in the Development environment, which is what `dotnet run` uses, and disabled in every other environment. To create the first account locally, run the API and the frontend (see [Frontend development](frontend-development.md)), open `http://localhost:5173` and choose "Create an account". The address is stored unverified. There is no password recovery and no email verification, so keep the password. Passwords are 12 to 128 characters.

## Configuration

| Setting | Default | Meaning |
|---|---|---|
| `ConnectionStrings:Nexus` | none | Database connection string. Required |
| `Registration:Enabled` | `false`, and `true` in Development | Whether the registration endpoint exists |
| `RateLimiting:SignIn:PermitLimit`, `RateLimiting:SignIn:Window` | `10`, `00:01:00` | Sign-in requests allowed per client IP address in each window |
| `RateLimiting:Registration:PermitLimit`, `RateLimiting:Registration:Window` | `5`, `01:00:00` | Registration requests allowed per client IP address in each window |
| `RateLimiting:Upload:PermitLimit`, `RateLimiting:Upload:Window` | `60`, `00:01:00` | Attachment uploads allowed per signed-in user in each window |
| `Notes:Attachments:MaxImageBytes`, `Notes:Attachments:MaxFileBytes` | `10485760`, `26214400` | The largest image and the largest other file (at most 100 MB). The frontend states the default limits |
| `Notes:Attachments:AccountQuotaBytes` | `1073741824` | All the attachments of one account together |
| `Notes:Attachments:UnreferencedGraceHours` | `24` | How long a file that a note's text no longer refers to is kept (1 to 8760) |
| `RateLimiting:CalendarSync:PermitLimit`, `RateLimiting:CalendarSync:Window` | `1`, `00:01:00` | Requests to sync Google Calendar now, per signed-in user in each window |
| `Google:Calendar:ClientId`, `Google:Calendar:ClientSecret`, `Google:Calendar:RedirectUri` | none | The Google OAuth client. All three or none. See [Google Calendar setup](google-calendar-setup.md) |
| `Calendar:TokenKeys:Current`, `Calendar:TokenKeys:Keys:<name>` | none | The keys that encrypt Google tokens, each 32 bytes in base64, and the one in use. A secret |
| `Calendar:Push:Enabled`, `Calendar:Push:NotificationUrl` | `false`, none | Take Google's notifications of change, at a public `https` address |
| `RateLimiting:CalendarNotification:PermitLimit`, `RateLimiting:CalendarNotification:Window` | `600`, `00:01:00` | Notifications allowed per client IP address in each window |
| `Calendar:Sync:Enabled`, `Calendar:Sync:PollInterval` | `true`, `00:00:15` | Whether this instance runs the background sync, and how often it looks for accounts that are due. It does nothing where Google is not set up |
| `ForwardedHeaders:KnownProxies`, `ForwardedHeaders:KnownNetworks` | none | Addresses (and networks, as `10.0.0.0/8`) of reverse proxies whose `X-Forwarded-For` and `X-Forwarded-Proto` headers are trusted. With neither set, the headers are ignored |

A rate limit must be at least 1, its window between one second and one day, and each attachment setting within its range, or the API does not start. In an environment variable, nested names use a double underscore, for example `RateLimiting__SignIn__PermitLimit`.

Outside Development, the session and antiforgery cookies are `Secure`, and the API refuses to issue the antiforgery cookie on a request that is not HTTPS. A deployment behind a TLS-terminating proxy must list that proxy in `ForwardedHeaders`. Hosted deployment is **not yet implemented**.

## Run the API

```powershell
dotnet run --project src/backend/Nexus.Api
```

The API listens on `http://localhost:5012` (see `Properties/launchSettings.json`).

| Endpoint | Description |
|---|---|
| `GET /api/v1/health` | Opens a connection to PostgreSQL. Returns `200` with the status of each check, or `503` as Problem Details if the database is unreachable. Checks time out after five seconds |
| `GET /api/v1/auth/antiforgery` | An antiforgery token for the current identity. Send it in the `X-XSRF-TOKEN` header of every request that is not `GET`, `HEAD`, `OPTIONS` or `TRACE` |
| `POST /api/v1/auth/register` | `{ "email", "password" }`. Creates an account and signs in (`201`). `409` if the address is registered, `400` for an invalid value, `404` when registration is disabled. Rate limited |
| `POST /api/v1/auth/sign-in` | `{ "email", "password" }`. `200`, or `401` with the same answer for a wrong password, an unknown account and a locked account. Rate limited |
| `POST /api/v1/auth/sign-out` | `204`. Works without a session |
| `GET /api/v1/me` | The signed-in user: `{ "id", "email" }`. `401` when there is no session |
| `GET /api/v1/me/preferences` | `{ "theme", "accent", "isSaved", "timeZoneId" }`. The defaults, with `isSaved: false`, when nothing is saved |
| `PUT /api/v1/me/preferences` | `{ "theme": "system" \| "light" \| "dark", "accent": "blue" \| "teal" \| "violet" \| "rose", "timeZoneId" }`. The time zone may be left out, which keeps it. `400` for any other value |
| `GET /api/v1/projects` | `?status=active\|archived\|all&q=&sort=name\|created\|updated&direction=asc\|desc&page=&pageSize=`. A page of the signed-in user's projects, each with its `progress` |
| `POST /api/v1/projects` | `{ "name", "description", "keyPrefix", "targetDate" }`. `201`. Without a prefix one is chosen |
| `GET /api/v1/projects/key-suggestion?name=` | `{ "prefix" }` |
| `GET /api/v1/projects/{id}` | `?today=YYYY-MM-DD` adds the key figures. `200`, or `404` |
| `GET /api/v1/projects/{id}/activity` | `?page=&pageSize=`. The changes to the project's tasks |
| `PUT /api/v1/projects/{id}` | The fields of `POST` and `"version"`. `200`, `400`, `404` or `409` |
| `POST /api/v1/projects/{id}/archive`, `/unarchive` | `200`, or `404`. No body is needed |
| `DELETE /api/v1/projects/{id}` | `204`, `404`, or `409` if a task was linked while it was being deleted. Its tasks are kept |
| `GET /api/v1/tasks` | `?status=open\|all\|<names>&projectId=<id>\|none&priority=1..5&due=overdue\|today\|upcoming\|attention\|none&today=YYYY-MM-DD&q=&sort=key\|title\|status\|priority\|dueDate\|project\|created&direction=asc\|desc&page=&pageSize=` |
| `POST /api/v1/tasks` | `{ "title", "description", "projectId", "priority", "startDate", "dueDate" }`. `201` |
| `GET /api/v1/tasks/{id}` | `200`, or `404` |
| `PUT /api/v1/tasks/{id}` | The fields of `POST` and `"version"`. `200`, `400`, `404` or `409` |
| `POST /api/v1/tasks/{id}/moves` | `{ "move", "reason" }`. `200`, `400`, `404` or `409` `move_not_allowed` |
| `GET /api/v1/tasks/{id}/history`, `/feed` | `?page=&pageSize=`. Newest first |
| `GET /api/v1/tasks/{id}/comments` | `?page=&pageSize=`. Newest first |
| `POST /api/v1/tasks/{id}/comments` | `{ "text" }`. `201` |
| `PUT /api/v1/tasks/{id}/comments/{commentId}` | `{ "text", "version" }`. `200`, `400`, `404` or `409` |
| `DELETE /api/v1/tasks/{id}/comments/{commentId}` | `204`, or `404` |
| `DELETE /api/v1/tasks/{id}` | `204`, or `404` |
| `GET /api/v1/notes/tree` | `{ "folders", "notes" }`, without content |
| `POST /api/v1/note-folders` | `{ "name", "parentFolderId", "projectAssociation" }`. `201`. An association is `{ "mode": "inherit" \| "project" \| "none", "projectId" }`, and may be left out |
| `PUT /api/v1/note-folders/{id}` | `{ "name", "projectAssociation", "version" }`. `200`, `400`, `404` or `409` |
| `POST /api/v1/note-folders/{id}/move` | `{ "parentFolderId", "position" }`. `200`, `400`, `404` or `409`. No position means the end |
| `GET /api/v1/note-folders/{id}/deletion-summary`, `DELETE /api/v1/note-folders/{id}` | `{ "folderCount", "noteCount", "attachmentCount", "attachmentBytes" }`, or `404` |
| `POST /api/v1/notes` | `{ "title", "folderId", "projectAssociation" }`. `201` |
| `GET /api/v1/notes/{id}` | The note with `content` and `attachments`. `200`, or `404` |
| `PUT /api/v1/notes/{id}` | `{ "title", "content", "projectAssociation", "version" }`. `200`, `400`, `404`, `409` or `413` |
| `POST /api/v1/notes/{id}/move` | `{ "folderId", "position" }`. `200`, `400`, `404` or `409` |
| `DELETE /api/v1/notes/{id}` | `204`, or `404` |
| `GET /api/v1/notes/search` | `?q=&page=&pageSize=`. Matches with folder path and snippet |
| `POST /api/v1/notes/{id}/attachments` | `multipart/form-data` with one field `file`. `201`, `400`, `404`, `409`, `413` or `429` |
| `GET`, `DELETE /api/v1/notes/{id}/attachments/{attachmentId}` | The file (`?download=true` saves an image), and its deletion (`204`). `404` when it is not the caller's or not that note's |
| `GET /api/v1/calendars` | `{ "calendars": [...] }`. The three NEXUS calendars are created on first use |
| `PUT /api/v1/calendars/{id}` | `{ "isVisible", "colourKey", "sortOrder", "version" }`. `200`, `400`, `404` or `409` |
| `GET /api/v1/calendar/items?from=&to=` | Instants as `YYYY-MM-DDTHH:mm:ssZ`, at most 93 days apart. `{ "items", "truncated" }` |
| `POST /api/v1/calendar/events` | `{ "calendarId", "title", "description", "location", "allDay" }`, with `"startDate"` and `"endDate"` (the day after the last) when all-day, and `"startLocal"`, `"endLocal"` (`YYYY-MM-DDTHH:mm`) and `"timeZoneId"` when timed. A repeating event adds `"recurrence": { "frequency", "interval", "weekdays", "monthlyMode", "ends", "until", "count" }`. `201` |
| `GET /api/v1/calendar/events/{id}` | `?occurrenceStart=YYYY-MM-DDTHH:mm` reads one occurrence of a series. `200`, or `404` |
| `PUT /api/v1/calendar/events/{id}` | The fields of `POST` without `calendarId`, and `"version"`. For a series, `?scope=occurrence\|following\|series&occurrenceStart=`; with `&preview=true` nothing is saved and the answer lists what would be reset. `200`, `400`, `404` or `409` |
| `POST /api/v1/calendar/events/{id}/reschedule` | The dates or times of `POST`, and `"version"`, with the same query for a series. `200`, `400`, `404` or `409` |
| `DELETE /api/v1/calendar/events/{id}?version=` | For a series, also `scope` and `occurrenceStart`. `204`, `400`, `404` or `409` |
| `POST /api/v1/tasks/{id}/due-date` | `{ "dueDate", "version" }`. `200`, `400`, `404` or `409` |
| `POST /api/v1/projects/{id}/target-date` | `{ "targetDate", "version" }`. `200`, `400`, `404` or `409` |
| `GET /openapi/v1.json` | OpenAPI document. Served in the Development environment only |

Failures are Problem Details. Some carry a `code`: `antiforgery_token_invalid` (`400`), `invalid_credentials` (`401`), `email_already_registered` (`409`), `concurrency_conflict` (`409`), `move_not_allowed` (`409`), `invalid_time_zone` (`400`), `series_has_no_later_occurrences` (`400`), `attachment_missing` (`409`, a note refers to a file it does not hold), `attachment_quota_exceeded` (`409`), `file_too_large` (`413`) and `rate_limited` (`429`, with `Retry-After`). The rules for paging, validation, search, due windows and versions are in the [technical architecture](../architecture/TECHNICAL-ARCHITECTURE.md) (section 8).

## Logging

The API writes structured logs to the console, one JSON object per line, using the .NET console JSON formatter. No logging package is used. The configuration is the `Logging` section of `appsettings.json`.

Each line contains:

| Field | Content |
|---|---|
| `Timestamp` | UTC, in ISO 8601 format |
| `LogLevel`, `Category` | Severity and the logger that wrote the line |
| `Message` | The formatted message |
| `State` | The named values of the message template, such as `HealthCheckName` and `HealthStatus` |
| `Exception` | The exception, including its stack trace, when there is one |
| `Scopes` | Context for the request: `TraceId`, `SpanId`, `RequestId`, `RequestPath` and, for health checks, `HealthCheckName` |

### Matching an error response to its logs

The `traceId` in a Problem Details response is a W3C trace context value in the form `00-<trace id>-<span id>-<flags>`. Every log line written while handling that request has the same `TraceId` in its scopes. Copy the 32-character trace id, which is the second part, and search the log output for it, for example in a file the output was redirected to:

```powershell
Select-String -Path api.log -Pattern '896414b9c75383a0fecc3e818be32956'
```

If the client sends a `traceparent` header, its trace id is used, so a caller can choose the id to search for.

### Levels

| Category | Level | Reason |
|---|---|---|
| Default | `Information` | Application and host messages |
| `Microsoft.AspNetCore` | `Warning` | No line per request. Unhandled exceptions are still logged, as errors |
| `Microsoft.EntityFrameworkCore.Database.Command` | `Warning` | A successful health check does not log its SQL. Failed commands are still logged, as errors |

To see the SQL that Entity Framework runs while debugging, raise that category for one run:

```powershell
${env:Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command} = 'Information'
dotnet run --project src/backend/Nexus.Api
```

### Database health check failures

When `GET /api/v1/health` cannot reach the database, the response is a generic `503`, and the reason is in the logs only. Two entries are logged as errors, both with the request's `TraceId`: one from Entity Framework Core that names the database and server, and one from the health check service with the check name, how long it took, a description and the exception with its stack trace. If the health endpoint gives up on a check after its five-second limit, it also logs a warning saying so. The exception message can contain the server address and the database name, so treat log output as private and do not publish it.

## Test

```powershell
dotnet test --solution src/backend/Nexus.slnx
```

Tests that use the database need the container running and the `nexus_test` database present. They fail with an explanatory message if `ConnectionStrings:NexusTest` is not set. Before the first test that uses the database, the test project applies the application's migrations to `nexus_test` (never `EnsureCreated`), then creates the one table that belongs to the test-only entity. The tests make their own users with unique addresses and clean nothing up, so they can run repeatedly and in parallel. One migration test creates a database whose name starts with `nexus_test_migrations_`, on the same server, and drops it again, so the test user needs permission to create databases. The local container's user has it.

The test host (`NexusApiFactory`) gives each test class its own application with a clock the test can move forward, a client with its own cookie jar (`TestClient`), a way to choose the client IP address, and test-only endpoints under `/api/v1` for the test-only owned entity. These exist only in the test project: nothing in the application's model, migrations or routes is there for the tests.

### Test database isolation

Tests never use the development database:

- They read their own key, `ConnectionStrings:NexusTest`, not `ConnectionStrings:Nexus`.
- Any test connection string that does not name exactly the `nexus_test` database is refused before anything connects, so a mistyped or inherited value stops the run.
- The test host removes the API's own `NexusDbContext` registration and replaces it with one bound to the test connection string. No configuration source, including an inherited `ConnectionStrings__Nexus` environment variable or the API's user secrets, decides which database a test uses.
- Tests that change an environment variable run on their own, never in parallel with other tests.
- A test that does not need the database never connects to it: the test database is migrated only when a test asks for its connection string.

### global.json

The repository root `global.json` contains only:

```json
{
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

xUnit v3 test projects are built on Microsoft.Testing.Platform. From .NET 10 the SDK's `dotnet test` refuses that runner unless the repository opts in, and this setting is the opt-in. It changes only how `dotnet test` runs: it takes `--solution` and `--project` options, and the VSTest-only packages (`Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`) are not used. It does not select or pin an SDK version, so `build`, `run`, `format` and the other commands are unaffected. The projects target `net10.0`, so building them needs the .NET 10 SDK regardless.

## Format and build

```powershell
dotnet format src/backend/Nexus.slnx
```

```powershell
dotnet build src/backend/Nexus.slnx
```

Warnings are treated as errors.

## Packages

Package versions are pinned in `Directory.Packages.props`. Upgrading a pinned version needs a decision first. The Npgsql provider and Entity Framework Core versions must stay compatible.
