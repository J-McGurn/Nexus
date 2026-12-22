# ADR-0003: Module conventions for services, ownership, relationships and concurrency

- **Status:** Accepted
- **Date:** 2026-12-21

## Context

Projects and tasks are the first product modules. Notes, calendar and dashboard modules follow the same shape, so the choices made here are copied. They have to fit the decisions already made: a modular monolith with inward-pointing layers ([ADR-0001](0001-technology-stack-and-modular-monolith.md)), an Application layer with no reference to Entity Framework Core, no mediator and no generic repository, records that are private to their owner, and modules that do not bypass each other's rules.

Three questions had no obvious answer: where use cases are implemented when they need queries, how one module changes another module's data, and how to stop two edits of the same record from silently overwriting each other.

## Decision

**Layers**

- Entities and their invariants are in `Nexus.Domain`. State changes are methods that take the current time and report whether anything changed.
- Service interfaces, models, commands, queries and validation rules are in `Nexus.Application`. Service implementations are in `Nexus.Infrastructure` and use `NexusDbContext` directly.
- A use case returns `ServiceResult<T>` (`Ok`, `NotFound`, `Invalid`, `Conflict`) or `ServiceResult` for no value. One place in the API maps it to HTTP. Exceptions are for bugs and infrastructure failures only.
- Lists take a `PageRequest` and return a `PagedResult<T>`: page 1 and size 50 by default, at most 200. A value out of range is a validation error and is never clamped.
- Each module maps its entities with `IEntityTypeConfiguration<T>` classes, applied before the ownership convention so that the convention sees every entity.

**Ownership and relationships**

- Every owned query names the owner explicitly, in addition to the global query filter.
- A reference from one owned record to another is protected twice. The database has a composite foreign key that includes the owner (`Tasks (OwnerId, ProjectId)` to `Projects (OwnerId, Id)`, `ON DELETE RESTRICT`), and the service checks that the referenced record is the caller's. A record that does not exist and one that belongs to another user are refused with the same message.
- A request type may name another record only through a property on an explicit allow-list, which a test enforces.

**Module boundaries**

- A module changes another module's data only through that module's service. Deleting a project calls `ITaskService.UnlinkFromProjectAsync` on the same scoped `DbContext`, inside the project service's transaction. The method refuses to run without a transaction.
- A module may read another module's tables, without tracking and without writing. A test enforces this.

**Concurrency**

- The concurrency token is PostgreSQL's `xmin` system column, mapped as a shadow property and exposed as the string `version`. There is no version column that the application maintains. The migration code lists `xmin`, and no physical column is created for it.
- An update (`PUT`) replaces every editable field and must carry the `version`. A stale one is `409` with the code `concurrency_conflict`.
- Archive and unarchive, and deletion, take no version. Archive and unarchive are idempotent, and one that races with another save is applied again to the new state. A task move takes no version either: it is judged against the status the task has, and refused with `409` when it is not allowed from there ([ADR-0004](0004-task-workflow-keys-and-history.md)).

**Data conventions**

- An enum that must sort by meaning is stored as a small integer with a check constraint (task status). Other enums are stored as their names. The API uses camel-case names for both.
- A due date is a calendar date with no time or time zone. Queries that are relative to today take the caller's local date, which the server rejects when it is more than two days from its own UTC date.

## Alternatives considered

- **A store interface per module in Application, implemented in Infrastructure:** rejected. It adds a second abstraction over `DbContext` with one implementation each.
- **One combined Projects and Tasks module:** rejected. It removes the cross-module call and also the boundary that later modules need.
- **An explicit version column:** rejected. It needs a migration and discipline on every write, for something PostgreSQL already tracks.
- **A foreign key on `ProjectId` alone, with only an application check:** rejected. One missed check would link records of different users.

## Consequences

- Use-case code that queries is in Infrastructure, and most of its tests need a real database. Invariants and validation must stay in Domain and Application, or they drift into the services.
- The database refuses a cross-owner link whatever the application does, and refuses to delete a project that still has tasks, so unlinking cannot be forgotten.
- `xmin` ties concurrency to PostgreSQL. It changes with every update, including one that returns a record to an earlier state. Restoring a database from a backup gives every record a new version, so a form that was already open gets one conflict. It is a 32-bit transaction identifier, which is enough at this scale.
- A client must send the whole resource on update. A client that does not know a newer optional field would clear it.
- Results that depend on today depend on the caller's clock being roughly right.
- A new reference between owned records needs a composite foreign key, an application check, an allow-list entry and cross-user tests.
