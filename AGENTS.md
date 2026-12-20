# NEXUS — Agent and Contributor Instructions

This file is the single source of truth for AI coding agents and contributors. `CLAUDE.md` imports it.

## 1. Project context

NEXUS is a personal command centre: tasks, notes, projects, a calendar and a configurable dashboard.

- It is developed as a solo project. The product owner sets direction; agents assist with implementation.
- It is single-user today. Data is private to each account, and the design must allow separate accounts without redesign.
- Read the relevant documents before substantial work:
  - [Technical architecture](docs/architecture/TECHNICAL-ARCHITECTURE.md)
  - [Architecture decision records](docs/adr/README.md)
  - Setup and operational procedures in `docs/operations/` and the [README](README.md)

## 2. Documentation authority

This repository is the authoritative technical source of truth for NEXUS.

- Documentation describes the **current agreed state**: implemented code, established architecture, setup and conventions.
- Accepted ADRs record decisions that have actually been made. Nothing else is recorded as a decision.
- Where a capability is not yet implemented, say so plainly ("Not yet implemented"). Do not describe future work as if it exists, and do not turn documentation into a plan.
- Do not write provisional language into public documentation. Avoid phrases such as "Proposed", "Draft", "Awaiting approval", "Needs review", "To be decided", "TBD", "Planned" and "Future milestone".
- Do not publish drafts, unapproved ADRs, comparisons or options papers in this repository. Keep them out of the repository until the decision is accepted.
- Do not add product requirements, roadmaps, personal notes, research or internal planning here.
- Do not reference the existence or location of any other repository from this repository's content, including its code, docs, commit messages, issues and PR descriptions.
- Keep technical documentation alongside the code it describes. Update it in the same change when behaviour, setup, architecture or conventions change.

## 3. Architecture principles

- **Modular monolith:** one ASP.NET Core backend, one React + TypeScript frontend, one PostgreSQL database. No microservices, message brokers or additional infrastructure without approval.
- **Backend layers:** `Nexus.Api` → `Nexus.Application` → `Nexus.Domain`. `Nexus.Infrastructure` implements Application interfaces. Domain code must not depend on ASP.NET Core, EF Core or provider SDKs.
- **Frontend:** organised by feature under `src/frontend/src/features/`. Shared UI lives in the design system and shared components.
- **API:** versioned under `/api/v1/`. Return DTOs, never EF Core entities. Validate input at API and application boundaries.
- **Frontend-to-API:** call relative `/api/...` paths. Do not hard-code backend origins. Vite's development proxy forwards `/api` to the backend.
- **Ownership and isolation:** every user-owned query and mutation enforces ownership on the server. Never take a user ID from the client.
- **Dashboard:** widgets come from a registry. No arbitrary user CSS and no unrestricted page builder.
- **Restraint:** do not add speculative abstractions, generic repositories, empty projects, placeholder classes or interfaces, or integrations that are not implemented and approved.

## 4. Decisions that need the owner's approval

Stop and ask before:
- Changing the architecture or technology stack.
- Expanding the scope of the current milestone.
- Adding paid services, subscriptions or significant dependencies or infrastructure.
- Changing authentication, data ownership, privacy or security assumptions.
- Making irreversible or destructive data changes or migrations.
- Adding collaboration features or major modules early.
- Adding or changing the repository licence.

When uncertain, present options with a recommendation. Do not make high-impact decisions silently.

## 5. Coding standards

- Keep code small, explicit and readable. Explain non-obvious choices in the pull request description.
- Never commit secrets, passwords, connection strings containing credentials, tokens or personal data, including in tests, fixtures and documentation. Use `.env.example` for templates and `dotnet user-secrets` for local backend secrets.
- Use EF Core migrations for every schema change. Never use `EnsureCreated` for a deployed database.
- Store instants in UTC. Keep timezone identifiers where local-time behaviour requires them.
- User interfaces must be keyboard operable, show visible focus, meet contrast requirements and handle loading, empty and error states.
- Run the formatters and linters before committing.

## 6. Git workflow

- Branches:
  - `main`: stable, released versions.
  - `develop`: integration branch and default pull request target.
  - `feat/*`, `fix/*`, `docs/*`: created from `develop`.
  - `hotfix/*`: urgent production fixes, created from `main`.
- All changes go through pull requests, including solo work.
- Milestone releases: pull request from `develop` into `main`, then tag `main`.
- Hotfixes: pull request from `hotfix/*` into `main`, tag the release, then back-merge `main` into `develop` through a pull request.
- Git tags mark milestone releases and hotfix versions.
- Commit messages follow [Conventional Commits](https://www.conventionalcommits.org/): `feat:`, `fix:`, `docs:`, `test:`, `chore:`, `refactor:`.
- Direct commits to `main` and `develop` are prohibited. The only exception was the initial repository bootstrap that created them. Never force-push shared branches.
- Keep pull requests small and reviewable. Do not merge with failing tests or unexplained changes.

## 7. Testing requirements

- Test business rules, API behaviour, validation, authorisation and cross-user isolation.
- Backend tests: xUnit, run against a separate local PostgreSQL test database.
- Frontend tests: Vitest with Testing Library.
- End-to-end tests: Playwright, for critical user journeys only.
- Run the relevant tests, builds and linters before opening a pull request.
- Do not claim tests passed unless they ran. Report the commands and their results, and state clearly anything that could not run.

## 8. Documentation expectations

- Update documentation in the same change when behaviour, setup, architecture or conventions change.
- Record a significant architectural decision as an ADR in `docs/adr/` once it has been accepted. Context, decision, consequences and date are required. Do not write ADRs for trivial choices.
- Operational procedures (for example backup and restore) live in `docs/operations/`.
- Keep the README accurate for setup and day-to-day commands.

## 9. Working style

- Before a substantial change, state the files and changes you intend to make.
- Do not rewrite unrelated code.
- Explain important decisions in plain language and flag risks.
