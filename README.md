# NEXUS

NEXUS is a personal command centre: one connected place for tasks, notes, projects and calendar, presented through a configurable home dashboard.

It is a solo project. It is single-user today, with data private to each account.

## Current state

The repository contains the development foundation: the local database, the ASP.NET Core backend skeleton, whose only endpoint is a database health check, and the React frontend. The frontend has the application shell (sidebar navigation and header) and a home page with a greeting, the API health status and placeholder cards for the modules that are not yet available. The task, note, project and calendar modules, accounts and the configurable dashboard are not yet implemented.

## Getting started

Requires Docker Desktop. Create your local configuration and set a password in `.env`:

```powershell
Copy-Item .env.example .env
```

Start PostgreSQL:

```powershell
docker compose up -d
```

PostgreSQL is then available on `localhost`, port 5433 by default (set by `POSTGRES_PORT` in `.env`).

To run or test the backend, which also requires the .NET 10 SDK, see [Backend development](docs/operations/backend-development.md).

To run or test the frontend, which requires Node.js 22.18 or later, see [Frontend development](docs/operations/frontend-development.md).

## Documentation

- [Local database](docs/operations/local-database.md)
- [Database backup and restore](docs/operations/database-backup-restore.md)
- [Backend development](docs/operations/backend-development.md)
- [Frontend development](docs/operations/frontend-development.md)
- [Technical architecture](docs/architecture/TECHNICAL-ARCHITECTURE.md)
- [Architecture decision records](docs/adr/README.md)
- [Agent and contributor instructions](AGENTS.md)

## Licence

No licence has been granted. All rights are reserved.
