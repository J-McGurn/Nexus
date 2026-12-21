# Local database

NEXUS uses PostgreSQL 18.7, run in a Docker container through Docker Compose. The backend and frontend run natively on Windows.

## Prerequisites

- Docker Desktop, running.

## Configuration

Database credentials come from a local `.env` file in the repository root. The file is git-ignored and must never be committed. `.env.example` lists the settings:

| Setting | Purpose |
|---|---|
| `POSTGRES_USER` | Database user created on first start |
| `POSTGRES_PASSWORD` | Password for that user. Set your own value |
| `POSTGRES_DB` | Name of the development database |
| `POSTGRES_PORT` | Host port for PostgreSQL. Defaults to 5433 |

Docker Compose refuses to start if `POSTGRES_USER`, `POSTGRES_PASSWORD` or `POSTGRES_DB` is missing.

## Start the database

```powershell
Copy-Item .env.example .env
```

Edit `.env` and set `POSTGRES_PASSWORD`, then:

```powershell
docker compose up -d
```

```powershell
docker compose ps
```

The `postgres` service reports `healthy` when it accepts connections. The health check runs `pg_isready` every five seconds.

## Databases

| Database | Purpose |
|---|---|
| Value of `POSTGRES_DB` (`nexus_dev` in `.env.example`) | Development data |
| `nexus_test` | Automated backend tests. Kept separate from development data |
| `nexus_e2e` | The end-to-end journeys that use the real API (`npm run e2e:integration`). Optional, and kept separate from development data |
| `nexus_restore_*` | Temporary scratch databases created and removed by the restore verification script |

The test database is created by `docker/postgres/init/01-create-test-database.sql`. PostgreSQL runs initialisation scripts only when the data volume is first created. To add the test database to a volume that already exists, run:

```powershell
docker compose exec -T postgres sh -c 'createdb -U $POSTGRES_USER nexus_test'
```

`nexus_e2e` is not created by the initialisation script. Create it the same way when you want to run the integration end-to-end tests. Its tables are created by the migrations, which the test run applies. See [Frontend development](frontend-development.md).

```powershell
docker compose exec -T postgres sh -c 'createdb -U $POSTGRES_USER nexus_e2e'
```

## Storage and network

- Data is stored in the named Docker volume `nexus-pgdata`. It persists when containers are stopped or removed.
- The container publishes PostgreSQL on `127.0.0.1` only, so the database is not reachable from other machines.
- PostgreSQL listens on port 5432 inside the container. On the host it is published on port 5433 by default (`POSTGRES_PORT`). The default avoids a clash with a PostgreSQL server installed directly on Windows, which listens on 5432. Applications running on the host connect to `localhost` on the value of `POSTGRES_PORT`.
- `./backups` on the host is mounted at `/backups` in the container. See [Database backup and restore](database-backup-restore.md).

## Stop and reset

```powershell
docker compose stop
```

Stops the container and keeps all data.

```powershell
docker compose down
```

Removes the container and keeps the data volume.

```powershell
docker compose down -v
```

Removes the container and **deletes the data volume**, including all development and test data. Take a backup first if the data matters.
