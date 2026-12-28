# Architecture Decision Records

Architecture decision records (ADRs) record technical decisions that have been accepted for NEXUS. Only accepted decisions are stored here.

## Index

| ADR | Title | Status | Date |
|---|---|---|---|
| [0001](0001-technology-stack-and-modular-monolith.md) | Technology stack and modular monolith | Accepted | 2026-12-20 |
| [0003](0003-module-conventions.md) | Module conventions for services, ownership, relationships and concurrency | Accepted | 2026-12-21 |
| [0004](0004-task-workflow-keys-and-history.md) | Task workflow, issue keys, history and project figures | Accepted | 2026-12-22 |
| [0005](0005-notes-content-tree-and-project-association.md) | Note content, the folder tree and project association | Accepted | 2026-12-22 |
| [0006](0006-note-attachment-storage.md) | Storage and handling of note attachments | Accepted | 2026-12-22 |
| [0007](0007-calendar-recurrence.md) | Repeating events | Accepted | 2026-12-23 |
| [0008](0008-google-calendar-integration.md) | Google Calendar integration | Accepted | 2026-12-28 |

## Format

Each ADR contains:

- **Title** and number, in the form `NNNN-short-title.md`.
- **Status:** Accepted, or Superseded by a later ADR.
- **Date** of acceptance.
- **Context:** the forces and constraints behind the decision.
- **Decision:** what was decided.
- **Consequences:** the results, benefits and trade-offs.

Record decisions that materially affect future work. Do not write ADRs for trivial implementation choices.
