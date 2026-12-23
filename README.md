# NEXUS

NEXUS is a personal command centre: one connected place for tasks, notes, projects and calendar, presented through a configurable home dashboard.

It is a solo project. It is single-user today, with data private to each account.

## Current state

The repository contains the development foundation (the local database, the ASP.NET Core backend and the React frontend), accounts, and four modules. A user can register, sign in and sign out with a secure cookie, and each account's appearance preferences (theme and accent colour) are saved to the account. **Projects** can be created, edited, archived, restored and deleted, and show key figures, an overview, a board, a task table, the project's notes and a timeline. **Tasks** move through a workflow (to do, in progress, done, blocked, cancelled), have a key such as `WEB-3`, a priority from 1 to 5, start and due dates, comments and a history of changes, and can be searched, filtered, sorted and paged. **Notes** are rich text kept in folders that nest to any depth, with tables, checklists, links, images and file attachments. They save automatically, can be searched by title and text, open in tabs, and can be associated with a project, directly or through a folder. The **calendar** has month, week and day views of the user's own events, all-day or timed in a time zone and repeating or not, together with task due dates and project target dates; entries can be moved by dragging or from the keyboard. Data is isolated per account on the server. The home page has a greeting, the API health status and links to tasks, notes, projects and the calendar. The calendar can also show the calendars of a Google account, read only, once that is set up ([Google Calendar setup](docs/operations/google-calendar-setup.md)). Changing Google Calendar from NEXUS, recurring tasks, milestones, links between notes and tasks, and the configurable dashboard are not yet implemented. There is no password recovery, no email verification and no sign-in with another provider yet.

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
- [Google Calendar setup](docs/operations/google-calendar-setup.md)
- [Technical architecture](docs/architecture/TECHNICAL-ARCHITECTURE.md)
- [Architecture decision records](docs/adr/README.md)
- [Agent and contributor instructions](AGENTS.md)

## Licence

No licence has been granted. All rights are reserved.
