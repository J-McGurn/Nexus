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
| API | REST with OpenAPI | Routes versioned under `/api/v1/` |
| Backend tests | xUnit | Domain, application and API tests |
| Frontend tests | Vitest with Testing Library | Component and feature tests |
| End-to-end tests | Playwright | Critical user journeys (see section 14) |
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

Dependencies point inward. `Nexus.Domain` does not depend on ASP.NET Core, EF Core or provider SDKs. `Nexus.Api` references `Nexus.Infrastructure` only to register its services at startup. `Nexus.Domain` holds the ownership marker (`IOwnedByUser`) and the preferences entity. `Nexus.Application` holds the current-user abstraction (`ICurrentUser`), the password and email rules, and the interfaces for registration and preferences. `Nexus.Infrastructure` holds the ASP.NET Core Identity user, the database context and its migrations, and the implementations of those interfaces. `Nexus.Api` holds the endpoints, the session cookie, antiforgery and rate limiting, and the implementation of `ICurrentUser` from the validated claims of the request.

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

Backend modules own their application use cases and persistence rules. Cross-module workflows are explicit and do not bypass another module's rules by writing to its data directly.

Module status:

| Module | Status |
|---|---|
| Identity and user preferences | Implemented: registration, sign-in, sign-out, the current user, ownership conventions and account-backed appearance preferences (section 6) |
| Tasks | Not yet implemented |
| Notes | Not yet implemented |
| Projects | Not yet implemented |
| Calendar | Not yet implemented |
| Dashboard configuration | Not yet implemented |

Modules are added to the codebase as they are implemented.

## 6. Identity and data isolation

### Accounts and sessions

- ASP.NET Core Identity provides accounts, password hashing and the stores, with cookie authentication. Identifiers are `Guid`. The Identity types (`NexusUser`, the stores and their configuration) live in `Nexus.Infrastructure`. `Nexus.Domain` has no user entity and no reference to Identity.
- The user name of an account is its email address. It is unique: the case the user typed is kept, while uniqueness ignores case, because Identity's normalised user name has a unique index in the database. Surrounding spaces are removed and nothing else in the address is altered. The address is checked only for a plausible shape (one `@`, a dotted domain, no white space, at most 254 characters). It is stored unverified (`EmailConfirmed` is false), and nothing treats it as proof that the person owns it.
- The browser sees the frontend and `/api` on one origin (through the Vite proxy in development). No CORS policy is configured.
- The session cookie is `Nexus.Auth`: `HttpOnly`, `SameSite=Strict`, persistent, and `Secure` in every environment except Development, where the API is served over plain HTTP. Outside Development, a request that is not HTTPS is refused when the antiforgery cookie would be issued, so a deployment behind a TLS-terminating proxy must trust that proxy (see Rate limiting below).
- A session slides: it ends after 14 days without activity. It also has an absolute maximum of 30 days from sign-in. Sliding renewal rewrites the ticket's issue and expiry times, so the start time is stored separately, in the encrypted ticket, when the session starts (`SessionLifetime`, set only by `SessionSignIn`, which every way of signing in must use). The cookie's `OnValidatePrincipal` event rejects a session older than 30 days, and a ticket with no start time, and clears the cookie. It then runs Identity's security-stamp validation, so both checks apply. The cookie handler uses the registered `TimeProvider`, so tests can move the clock. Identity checks the security stamp at most every 30 minutes (its default), so a changed stamp ends other sessions at the next check.
- Signing out clears the cookie. There is no server-side session list, so a copy of the cookie that was taken before sign-out stays valid until it expires or the security stamp changes. This is a known limitation.
- Unauthenticated and forbidden requests are answered `401` and `403` as Problem Details, never as redirects. The framework detects API endpoints automatically but misses minimal endpoints that return `Results.Ok(...)`, so `DisableCookieRedirect()` is applied to the `/api/v1` group. The framework's own `401` answer carries a `Location` header that points at its default login path. It is a `401`, so a browser does not follow it.
- Data Protection keys, which protect the cookie and the antiforgery tokens, use the framework's default storage. Persistent key storage is **not yet implemented**: sessions and tokens do not survive a change of key ring.

### Passwords

- 12 to 128 characters, counted as `string.Length`, and no composition rules. Identity's other defaults are kept, including lockout after repeated failed sign-ins. A password made only of white space is rejected as blank.
- The limits are the constants in `PasswordPolicy`. The maximum is checked when a password is set, and again on the sign-in request before the user store or the password hasher is used, so oversized input is never hashed.
- A password is never trimmed, truncated or normalised, and the frontend password fields carry no `maxlength` attribute, because a browser silently cuts text at that length. An over-long password is reported as an error.

### Antiforgery

- Synchroniser tokens from the built-in antiforgery service. `GET /api/v1/auth/antiforgery` returns a token and sets the `Nexus.Antiforgery` cookie (`HttpOnly`, `SameSite=Strict`). The client sends the token in the `X-XSRF-TOKEN` header on every request whose method is not `GET`, `HEAD`, `OPTIONS` or `TRACE`, including registration, sign-in and sign-out.
- An endpoint filter on the `/api/v1` group validates the pair. The framework's antiforgery middleware only validates form posts, and these endpoints exchange JSON. A failure is `400` Problem Details with the `code` `antiforgery_token_invalid`. Authorization runs before the filter, so an unauthenticated unsafe request to a protected endpoint is answered `401` first.
- A token is bound to the identity it was issued for. The frontend keeps the token in memory only, fetches it when needed, forgets it after signing in and out, and repeats a rejected request once with a new token.

### Rate limiting

- The built-in rate limiter applies to sign-in (10 requests a minute) and registration (5 requests an hour), per client IP address, as fixed windows. A request counts whether or not it succeeds. Over the limit, the answer is `429` with `Retry-After` and Problem Details. The `RateLimiting` configuration section overrides the limits, and an invalid value stops the API from starting.
- The client address is the connection's remote address. Forwarded headers are trusted only from the proxies listed in `ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks`, and not at all when neither is set. A deployment behind a reverse proxy must configure them, both for the limiter and so that the API sees HTTPS. In development the Vite proxy makes every request come from one address, so all clients share one limit, which is acceptable locally.
- Sign-in answers a wrong password, an unknown account and a locked account identically, and logs the reason without the email address.

### Registration

- `Registration:Enabled` controls registration. It is `true` in Development and `false` in every other environment unless configured. When it is `false`, the endpoint is not mapped, so it does not exist.
- Registering reveals whether an address is already registered, because the answer to an existing address is `409`. This is a known limitation. A response that does not reveal it needs email, which is **not yet implemented**.
- Email verification, password recovery, external sign-in providers (including Google) and two-factor authentication are **not yet implemented**. The Identity schema is the full one (external logins, tokens, claims, roles), so these can be added without changing the user model, sessions or ownership. External logins attach to a user by their `Guid`, never by matching an unverified email address. A deployment that holds real data needs a decision on recovery and verification, and a way to create the first user while registration is off.

### Ownership and isolation

- Every user-owned entity implements `IOwnedByUser` (`OwnerId`, a `Guid`). The conventions are applied in `NexusDbContext` to every entity in the model that implements it: a global query filter that limits queries to the current user, a required foreign key to the user with cascading delete, and an owner that EF refuses to change after the record is saved.
- **The query filter is one layer, and not a security boundary on its own.** It does not apply to inserts, `IgnoreQueryFilters()` removes it, and raw SQL and bulk commands bypass it. So `NexusDbContext` also checks every save: an added record has its owner set to the current user when it has none and is refused when it names another user; a changed or deleted record must belong to the current user and must not have a changed owner; and a context with no authenticated user cannot write owned data at all. A violation throws, and nothing is saved. The check is in the context, and not in a save interceptor, so that it cannot be left out of a registration.
- The filter reads `ICurrentUser`, which has no value for an anonymous or background context, so such a context reads no owned rows.
- The server generates the identifier of every owned record. A create request has no identifier, owner or user property, and one that a client sends anyway is not read. An update names its record through the route only. `OwnerId` is taken only from the authenticated user, through `ICurrentUser`. The one-row-per-user preferences record is keyed by its owner.
- A record that belongs to another user is indistinguishable from one that does not exist: the answer is `404`, never `403`. `403` is for a policy failure.
- Guards: a test fails if an `IOwnedByUser` entity has no query filter, no foreign key to the user or a changeable owner; if `IgnoreQueryFilters` appears anywhere in the source (the allow-list is empty); if raw SQL is used outside the migrations and the health check; if a request type has an identifier, owner or user property; or if any code but `HttpContextCurrentUser` reads claims to find the user.
- Cross-user behaviour is tested through the API and at the data layer with a test-only owned entity that exists only in the test project. No product entity was added for it.

### Current user

`ICurrentUser` is defined in `Nexus.Application` and exposes only the identifier of the authenticated user (`null` when there is none). `Nexus.Api` implements it from the claims that the cookie handler validated for the request. A use case that needs a user fails when there is none.

### Preferences

`GET` and `PUT /api/v1/me/preferences` read and write the theme (`system`, `light`, `dark`) and accent (`blue`, `teal`, `violet`, `rose`) of the signed-in user. They need authentication and name no user. `GET` returns the defaults with `isSaved: false` when nothing is saved. `PUT` is an atomic update followed by an insert when there is no row, and a first save that loses a race repeats the update, so concurrent and repeated requests have the same result, and the last write wins.

## 7. Persistence and data modelling

- Schema changes use EF Core migrations. Deployed databases are never created with `EnsureCreated`.
- The first migration, `InitialIdentityAndPreferences`, creates the Identity store schema and the `UserPreferences` table. Migrations are applied by the operator with `dotnet ef database update` (see [Backend development](../operations/backend-development.md)), never when the application starts.
- Foreign keys, unique constraints, indexes and delete behaviour are defined deliberately for each entity.
- Instants are stored in UTC. Timezone identifiers are retained where recurring local-time behaviour requires them.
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
| `GET /api/v1/me/preferences`, `PUT /api/v1/me/preferences` | The signed-in user's appearance preferences |

- Every request whose method is not `GET`, `HEAD`, `OPTIONS` or `TRACE` needs an antiforgery token (section 6).

## 9. Frontend architecture

- The application is a single-page application built with React, TypeScript and Vite.
- It is organised by feature under `src/frontend/src/features/`. Shared UI primitives belong in the design system and shared components.
- API calls go through a consistent service layer, using relative `/api/...` paths.
- In development, Vite proxies `/api` to the ASP.NET Core backend. The frontend does not hard-code a backend origin.
- Loading, empty, error and success states are handled for every data-backed view.
- Global state libraries are not used until shared state justifies one.

Implemented so far:

- Routing with React Router: the home page (`/`), the sign-in page (`/sign-in`), the registration page (`/register`) and a not-found page. The home and not-found pages are inside the protected routes, and need a signed-in user. Pages share an application shell with a skip link, a header, a primary navigation and a `main` landmark. The navigation lists Home, Tasks, Notes, Projects and Calendar. Only Home is a link; the other entries are shown as unavailable, are not focusable and are announced as not yet available. On narrow screens the navigation is a menu opened from the header.
- The service layer is `shared/api/http.ts`. It accepts only relative `/api/` paths, checks each response body with a parse function, and reports failures, including Problem Details responses (with their `code` and field errors), as `ApiError`. It supports `GET`, `POST`, `PUT` and `DELETE`; attaches the antiforgery token (`shared/api/antiforgery.ts`) to unsafe requests; repeats a rejected request once with a new token; and tells one registered handler when a request that needed a session gets `401`.
- The `system-status` feature calls `GET /api/v1/health` and shows loading, success and error states.
- The `dashboard` feature provides the home page: a greeting for the time of day, today's date, and a fixed grid of cards holding the system status card and a placeholder card for each unimplemented module. See section 10 for what is not yet implemented.
- Styling is plain CSS with semantic design tokens (`src/styles/tokens.css`). Each colour is declared once for the light and dark schemes, which follow the operating system setting unless the user chooses one. The accent colour is a group of tokens with four presets. The colour pairs meet WCAG AA contrast in both schemes for every accent, and a test enforces it. The theme and accent are chosen in the Appearance dialog. An anonymous visitor's choice is saved in the browser on that device. A signed-in user's choice is saved with their account.
- The design system is a set of shared components in `src/shared/ui/` with plain CSS beside each: `Button`, `Card`, `Icon`, the form controls `TextField`, `TextArea`, `SelectField`, `Checkbox` and `RadioGroup`, `Dialog` (the native `dialog` element), `EmptyState` and `LoadingState`.
- After a client-side navigation, focus moves to the `main` landmark. Automated accessibility checks (axe-core) run in the component tests.
- The browser tab title is set per page.

- The `auth` feature holds the authentication state (`AuthProvider`, `useAuth`): loading, signed in, anonymous (and why: first visit, ended session, or signed out) or error. The session itself is the HTTP-only cookie, so nothing about it is kept in browser storage. `RequireAuth` guards the protected routes and sends an anonymous visitor to `/sign-in`, with the page they asked for in `returnTo`. `returnTo` accepts only a path within the application: a single leading `/`, no `//`, no backslash, no control characters, and not an authentication page. `AuthLayout` frames the sign-in and registration pages, keeps the Appearance control available to anonymous visitors, and sends a signed-in user onwards. The forms link each error to its field, move focus to the first field with a problem, disable the button while the request runs, and show one message for a wrong password or an unknown account. `AccountMenu` in the header shows who is signed in and signs out.
- Appearance has three places it can come from. Browser storage `nexus.appearance` holds the **device appearance**, which an anonymous visitor chooses and which an account never changes. For a signed-in user, the **account's preferences on the server are the authority**: they are loaded once after sign-in and applied. If the account has none, the device appearance is adopted and saved to it. A change is applied at once and saved to the account (a quick series is coalesced, and the newest wins). A change made while the preferences are still loading wins, but only for the parts that changed. The user's choice is also cached in `nexus.appearance.account` together with the account's identifier, only so that the next page load paints without a flash. Signing out, or finding that the session has ended, removes that cache and returns to the device appearance, so the next person never starts from the previous user's choice. If the account cannot be reached, the appearance still works on this device, and the Appearance dialog says that the change could not be saved to the account.

See [Frontend development](../operations/frontend-development.md).

## 10. Dashboard architecture

The home page shows a fixed grid of cards (see section 9). The widget registry, saved layouts and rearranging are **Not yet implemented**. The agreed design is:

- A widget registry. Each widget registers a stable key, metadata, supported size variants, configuration defaults and a render component. The dashboard resolves saved widget instances against the registry.
- Per-user layout configuration, validated on the server and stored with a schema version. Unknown widget types are tolerated.
- Constrained grid placement with supported size variants. Keyboard and non-drag alternatives are provided for rearranging widgets.
- Semantic design tokens for surfaces, text, borders, spacing, typography and accent colours, with light and dark themes. Users choose theme and accent preferences, not CSS.

## 11. Calendar and time model

**Not yet implemented.** Calendar handling must account for:

- UTC instants versus local dates and all-day events.
- The user's timezone.
- Stable event identifiers.
- Distinguishing native events from task deadlines and other derived items, without duplicating records.

## 12. Integrations and AI

No external integrations and no AI features are implemented.

Constraints that apply when they are introduced:

- Each integration defines its source of truth and whether it is read-only or read-write.
- Provider-specific code lives in infrastructure behind application-layer interfaces.
- Credentials are stored securely, and only the minimum scopes are requested.
- AI components are confined to data the current user is authorised to access. A model never receives unrestricted database or SQL access.
- Model output is treated as untrusted input, validated on the server, and consequential changes require user confirmation.

## 13. Development environment

- **Database:** PostgreSQL runs in a Docker container through Docker Compose. Docker Desktop is required.
- **Backend and frontend:** run natively on Windows. The frontend needs Node.js 22.18 or later.
- **Configuration:** environment-based. Secrets are never committed. Local backend secrets use `dotnet user-secrets`. The database connection string is `ConnectionStrings:Nexus`, and the API fails to start without it.
- **Frontend routing:** Vite's development proxy forwards `/api` to the backend, at `http://localhost:5012` unless `NEXUS_API_URL` is set.

Setup steps are in the [README](../../README.md). Backend and frontend setup, run and test commands are in [Backend development](../operations/backend-development.md) and [Frontend development](../operations/frontend-development.md).

## 14. Testing

- Backend tests run against a separate local PostgreSQL test database. Testcontainers is not used. The test project is `tests/backend/Nexus.Api.Tests` (xUnit v3, run through Microsoft.Testing.Platform). It covers project dependency direction, startup configuration, the health endpoint, API conventions (including Problem Details for unhandled exceptions), logging and test database isolation, and the identity work: registration, sign-in, sign-out and the current user; the password limits; session lifetime, sliding renewal, the absolute limit and the security stamp, with a clock that the tests move; cookie attributes; antiforgery, including a test that every unsafe endpoint rejects a request without a token; `401`, `403` and the absence of redirects; rate limiting, including the shipped defaults and configuration overrides; cross-user isolation through the API and at the data layer, with a test-only owned entity; the ownership architecture guards; preferences; and what the migration created. The test database is built from the real migrations (`EnsureCreated` is never used), and the test-only entity's table is the only thing added by hand. The test connection string is `ConnectionStrings:NexusTest`, and tests refuse to run against any database other than `nexus_test`. See [Backend development](../operations/backend-development.md).
- Frontend tests use Vitest and Testing Library, run with jsdom, and sit beside the source as `*.test.ts(x)`. They replace `fetch` with a fake API that keeps state like the real one (`src/test/fakeApi.ts`: accounts, the session, preferences and antiforgery tokens that are bound to an identity), and need neither the backend nor the database. They cover the HTTP client and antiforgery handling, the authentication state, protected routes, sign-in, registration, sign-out and ended sessions, the safe return path, the password limits, account-backed appearance (loading, adopting, saving, account switching and failures), the system-status feature, the dashboard home page, routing, the application shell and its navigation, the shared UI components, and accessibility audits. See [Frontend development](../operations/frontend-development.md).
- Coverage areas: domain and application rules; API validation and authentication; cross-user data isolation; task and project relationships; dashboard layout validation; calendar date and time handling; frontend components and feature behaviour.
- End-to-end tests use Playwright, sit in `src/frontend/e2e/`, and run in Google Chrome against the production build of the frontend, with the health endpoint stubbed at the network level. They cover the application shell and the design system: the Appearance dialog and its focus handling, theme and accent switching, persistence after reload, keyboard navigation, the narrow-screen menu, the anonymous sign-in and registration pages, and axe-core accessibility audits including colour contrast. A second configuration, `playwright.integration.config.ts`, runs the journeys in which nothing is stubbed: the real API, the production build of the frontend and a real PostgreSQL database named `nexus_e2e`. They cover registration, sign-in, sign-out, account preferences that persist across reloads and devices, two users on one browser, antiforgery, cookie attributes, `SameSite=Strict` between two sites, an ended session and an altered cookie. See [Frontend development](../operations/frontend-development.md).

## 15. Operations

- Local database backup and restore verification are performed with PowerShell scripts that run `pg_dump` and `pg_restore` inside the PostgreSQL container. Backups are written to the git-ignored `backups/` folder, and restores are verified in a separate scratch database. See [Database backup and restore](../operations/database-backup-restore.md).
- The local database setup is described in [Local database](../operations/local-database.md).
- Backups are manual. Scheduled or automated backups are **not yet implemented**.
- There is no hosted deployment. Deployment, HTTPS, secrets management and monitoring are **not yet implemented**.

## 16. Architecture decision records

ADRs are stored in [docs/adr](../adr/README.md). Each accepted decision records its context, the decision, its consequences and its date.
