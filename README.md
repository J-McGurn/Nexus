# NEXUS

NEXUS is a personal command centre: one connected place for tasks, notes, projects and calendar, presented through a configurable home dashboard.

It is a solo project. It is single-user today, with data private to each account.

## Current state

The repository contains the development foundation: the local database, the ASP.NET Core backend and the React frontend. Accounts work: a user can register, sign in and sign out with a secure cookie, and each account's appearance preferences (theme and accent colour) are saved to the account. Data is isolated per account on the server. The frontend has the application shell (sidebar navigation and header), the sign-in and registration pages, and a home page with a greeting, the API health status and placeholder cards for the modules that are not yet available. The task, note, project and calendar modules and the configurable dashboard are not yet implemented. There is no password recovery, no email verification and no sign-in with another provider yet.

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

The database schema is created by migrations, which you apply yourself. To run or test the backend, which also requires the .NET 10 SDK, and to apply the migrations, see [Backend development](docs/operations/backend-development.md). To create your first local account, see "Accounts and local sign-in" there.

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
