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
| `Nexus.Api` | HTTP endpoints, authentication configuration, request and response mapping, OpenAPI |
| `Nexus.Application` | Use cases, validation, application interfaces and orchestration |
| `Nexus.Domain` | Entities, value objects and business rules |
| `Nexus.Infrastructure` | EF Core, database access and implementations of Application interfaces |

Dependencies point inward. `Nexus.Domain` does not depend on ASP.NET Core, EF Core or provider SDKs. `Nexus.Api` references `Nexus.Infrastructure` only to register its services at startup. `Nexus.Domain` and `Nexus.Application` contain no code yet.

## 4. Repository layout

```text
NEXUS/
├── docker-compose.yml     PostgreSQL service
├── docker/                container initialisation scripts
├── backups/               database backups (git-ignored)
├── Directory.Build.props      shared .NET build settings
├── Directory.Packages.props   central NuGet package versions
├── global.json                selects the test runner for dotnet test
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
| Identity and user preferences | Not yet implemented |
| Tasks | Not yet implemented |
| Notes | Not yet implemented |
| Projects | Not yet implemented |
| Calendar | Not yet implemented |
| Dashboard configuration | Not yet implemented |

Modules are added to the codebase as they are implemented.

## 6. Identity and data isolation

- Every user-owned query and mutation enforces ownership on the server.
- The current user is derived from the validated server-side authentication context. A client-supplied user ID is never trusted to establish ownership.
- Password hashing, token issuance and session security are not implemented from scratch.
- Tests must prove that one account cannot read, modify or delete another account's data.

Authentication: **Not yet implemented.** The approach is documented in an ADR once it has been accepted.

## 7. Persistence and data modelling

- Schema changes use EF Core migrations. Deployed databases are never created with `EnsureCreated`.
- The first migration is created together with the first database entity. `NexusDbContext` exists with no entities, and there are no migrations yet.
- Foreign keys, unique constraints, indexes and delete behaviour are defined deliberately for each entity.
- Instants are stored in UTC. Timezone identifiers are retained where recurring local-time behaviour requires them.
- Multi-entity operations that must succeed or fail together use database transactions.
- Financial values, when introduced, use decimal types with explicit currency codes.

## 8. API conventions

- Routes are versioned under `/api/v1/`.
- Endpoints accept and return DTOs. EF Core entities are never exposed.
- Input is validated at the API and application boundaries.
- Errors use Problem Details.
- Every user-specific endpoint applies authentication and ownership checks.
- The OpenAPI document describes the API. It is served at `/openapi/v1.json` in the Development environment only.
- Logs are written to the console as JSON, one object per line, with log scopes enabled. The `traceId` of a Problem Details response can be matched to the log lines of the same request through their `TraceId` scope. No logging package is used. See [Backend development](../operations/backend-development.md).
- `GET /api/v1/health` runs a query against the database and returns `200`, or `503` as Problem Details when the database is unreachable. It is the only endpoint implemented.

## 9. Frontend architecture

- The application is a single-page application built with React, TypeScript and Vite.
- It is organised by feature under `src/frontend/src/features/`. Shared UI primitives belong in the design system and shared components.
- API calls go through a consistent service layer, using relative `/api/...` paths.
- In development, Vite proxies `/api` to the ASP.NET Core backend. The frontend does not hard-code a backend origin.
- Loading, empty, error and success states are handled for every data-backed view.
- Global state libraries are not used until shared state justifies one.

Implemented so far:

- Routing with React Router: the home page (`/`) and a not-found page. Pages share an application shell with a skip link, a header, a primary navigation and a `main` landmark. The navigation lists Home, Tasks, Notes, Projects and Calendar. Only Home is a link; the other entries are shown as unavailable, are not focusable and are announced as not yet available. On narrow screens the navigation is a menu opened from the header.
- The service layer is `shared/api/http.ts`. It accepts only relative `/api/` paths, checks each response body with a parse function, and reports failures, including Problem Details responses, as `ApiError`.
- The `system-status` feature calls `GET /api/v1/health` and shows loading, success and error states.
- The `dashboard` feature provides the home page: a greeting for the time of day, today's date, and a fixed grid of cards holding the system status card and a placeholder card for each unimplemented module. See section 10 for what is not yet implemented.
- Styling is plain CSS with semantic design tokens (`src/styles/tokens.css`). Each colour is declared once for the light and dark schemes, which follow the operating system setting unless the user chooses one. The accent colour is a group of tokens with four presets. The colour pairs meet WCAG AA contrast in both schemes for every accent, and a test enforces it. The theme and accent are chosen in the Appearance dialog and saved in the browser on that device. They are not saved with an account, because accounts are not implemented.
- The design system is a set of shared components in `src/shared/ui/` with plain CSS beside each: `Button`, `Card`, `Icon`, the form controls `TextField`, `TextArea`, `SelectField`, `Checkbox` and `RadioGroup`, `Dialog` (the native `dialog` element), `EmptyState` and `LoadingState`.
- After a client-side navigation, focus moves to the `main` landmark. Automated accessibility checks (axe-core) run in the component tests.
- The browser tab title is set per page.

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

- Backend tests run against a separate local PostgreSQL test database. Testcontainers is not used. The test project is `tests/backend/Nexus.Api.Tests` (xUnit v3, run through Microsoft.Testing.Platform). It currently covers project dependency direction, startup configuration, the health endpoint, API conventions (including Problem Details for unhandled exceptions), logging (configuration, health check failure reasons, log filtering and trace ID correlation) and test database isolation. The test connection string is `ConnectionStrings:NexusTest`, and tests refuse to run against any database other than `nexus_test`. See [Backend development](../operations/backend-development.md).
- Frontend tests use Vitest and Testing Library, run with jsdom, and sit beside the source as `*.test.ts(x)`. They stub `fetch` and need neither the backend nor the database. They currently cover the HTTP client, the system-status feature, the dashboard home page, routing, the application shell and its navigation, and the shared UI components. See [Frontend development](../operations/frontend-development.md).
- Coverage areas: domain and application rules; API validation and authentication; cross-user data isolation; task and project relationships; dashboard layout validation; calendar date and time handling; frontend components and feature behaviour.
- End-to-end tests use Playwright, sit in `src/frontend/e2e/`, and run in Google Chrome against the production build of the frontend, with the health endpoint stubbed at the network level. They cover the application shell and the design system: the Appearance dialog and its focus handling, theme and accent switching, persistence after reload, keyboard navigation, the narrow-screen menu, and axe-core accessibility audits including colour contrast. End-to-end tests for backend-backed journeys are **Not yet implemented**, because no such journey exists yet. See [Frontend development](../operations/frontend-development.md).

## 15. Operations

- Local database backup and restore verification are performed with PowerShell scripts that run `pg_dump` and `pg_restore` inside the PostgreSQL container. Backups are written to the git-ignored `backups/` folder, and restores are verified in a separate scratch database. See [Database backup and restore](../operations/database-backup-restore.md).
- The local database setup is described in [Local database](../operations/local-database.md).
- Backups are manual. Scheduled or automated backups are **not yet implemented**.
- There is no hosted deployment. Deployment, HTTPS, secrets management and monitoring are **not yet implemented**.

## 16. Architecture decision records

ADRs are stored in [docs/adr](../adr/README.md). Each accepted decision records its context, the decision, its consequences and its date.
