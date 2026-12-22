# ADR-0004: Task workflow, issue keys, history and project figures

- **Status:** Accepted
- **Date:** 2026-12-22

## Context

The first version of tasks had two states that could be set in any order, no short way to refer to a task, and no record of what had changed. Projects showed one progress figure. Work in progress, blocked work and dropped work could not be told apart, and the project page needed more than one view of the same tasks.

The choices below shape the schema and the API, and are costly to change once data exists.

## Decision

**Workflow**

- There is one workflow for every project, with five statuses: To do, In progress and Done on the main path, and Blocked and Cancelled beside it.
- A status changes only by a named move (`start`, `complete`, `block`, `cancel`, `return`, `reopen`, `unblock`). No request sets a status.
- The moves are defined once, in `Nexus.Domain` (`TaskWorkflow`). The server judges a move against the current status, and sends the allowed moves with every task, so the client keeps no list of its own.
- Every move has a reverse. Unblock returns a task to the status it had, which is stored while it is blocked. Done cannot be blocked or cancelled without reopening.
- Block and Cancel need a typed reason. It is kept on the task while it is blocked or cancelled, and in the history permanently.

**Priority**

- A number from 1 (highest) to 5, with 3 as the default. There is no "no priority".

**Keys**

- A task's key is a prefix and a number, such as `WEB-3`. It is assigned when the task is created and never changes, including when the task moves to another project or leaves one.
- The prefix is chosen on the project and is unique for its owner. It can change only while no number has been issued with it. A deleted project's prefix is not reused.
- A task created outside a project takes the reserved prefix `TASK`.
- The counters are a table of their own (`TaskKeySpaces`), which outlives projects. A number is taken by updating that row inside the creating transaction, so it cannot be issued twice, and it is never issued again after a deletion.

**History and comments**

- The history records creation, every change to an editable field with the previous and new values, including the full description, and every move. It is written in the same transaction as the change. The database context refuses to change or delete an entry; the database removes it only with its task.
- Comments are separate. They can be edited and deleted, carry their own edited time, and are not recorded in the history.
- History is kept for as long as its task exists.

**Project figures**

- Key figures are definitions in the Application layer (`ProjectKpis`), calculated on read and never stored. The API returns computed values in order, and the client renders whatever it is given.

**Views**

- Task tables are built from a list of column definitions.
- A single task opens on a page of its own, within the app's header and navigation. As first accepted, it opened outside them. This was changed on 2026-12-22.

## Alternatives considered

- **Setting the status directly, with validation of the change:** rejected. A named move says what happened, which the history records, and makes "which moves are allowed" one definition.
- **The workflow defined in the client as well:** rejected. The two lists would drift.
- **No key until a task is filed, or every task requiring a project:** rejected. Every task needs a stable reference, and loose tasks are useful.
- **A new key when a task moves project:** rejected. It breaks references.
- **A counter on the project row:** rejected. Deleting the project would lose it, and every new task would change the project's concurrency token.
- **A database sequence per prefix:** rejected. Prefixes are user data, and creating schema objects from them is not wanted.

## Consequences

- A repeated move is refused with `409`, unlike archive and unarchive, which stay idempotent.
- Changing the workflow means changing `TaskWorkflow`, its tests, the check constraints and the workflow diagram.
- Numbers can have gaps, and a key's prefix need not match the project the task is in now.
- The history grows with every edit, and stores descriptions in full. Its size should be watched.
- Existing data was mapped when this was introduced: `Open` became To do, `Completed` became Done, priority High became 2, Medium and none became 3, and Low became 4. Reverting the migration cannot restore the difference between the statuses other than Done, or between medium and no priority.
- There is no history from before the migration.
- Project-specific workflows, user-chosen figures and user-chosen columns are not implemented. Adding any of them needs its own decision.
