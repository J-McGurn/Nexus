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

The environment variables `ConnectionStrings__Nexus` and `ConnectionStrings__NexusTest` work in place of user secrets. The API refuses to start without `ConnectionStrings:Nexus`.

## Run the API

```powershell
dotnet run --project src/backend/Nexus.Api
```

The API listens on `http://localhost:5012` (see `Properties/launchSettings.json`).

| Endpoint | Description |
|---|---|
| `GET /api/v1/health` | Opens a connection to PostgreSQL. Returns `200` with the status of each check, or `503` as Problem Details if the database is unreachable. Checks time out after five seconds |
| `GET /openapi/v1.json` | OpenAPI document. Served in the Development environment only |

## Test

```powershell
dotnet test --solution src/backend/Nexus.slnx
```

Tests that use the database need the container running and the `nexus_test` database present. They fail with an explanatory message if `ConnectionStrings:NexusTest` is not set.

### Test database isolation

Tests never use the development database:

- They read their own key, `ConnectionStrings:NexusTest`, not `ConnectionStrings:Nexus`.
- Any test connection string that does not name exactly the `nexus_test` database is refused before anything connects, so a mistyped or inherited value stops the run.
- The test host removes the API's own `NexusDbContext` registration and replaces it with one bound to the test connection string. No configuration source, including an inherited `ConnectionStrings__Nexus` environment variable or the API's user secrets, decides which database a test uses.
- Tests that change an environment variable run on their own, never in parallel with other tests.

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
