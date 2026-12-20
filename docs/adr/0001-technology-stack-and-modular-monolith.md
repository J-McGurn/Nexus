# ADR-0001: Technology stack and modular monolith

- **Status:** Accepted
- **Date:** 2026-12-20

## Context

NEXUS is a personal application developed by one person, with AI coding assistance. It needs relational integrity across connected modules, a responsive desktop-first user interface, and a cost-effective development setup. It is single-user first, with support for separate private accounts in the future. Operational complexity must stay proportionate to a solo project.

## Decision

- **Frontend:** React with TypeScript, built with Vite.
- **Backend:** ASP.NET Core Web API on .NET 10 (LTS).
- **Persistence:** Entity Framework Core 10 with the Npgsql PostgreSQL provider.
- **Database:** PostgreSQL, run in a Docker container for local development.
- **Architecture:** a modular monolith with one deployable backend and one database. Backend layers are `Nexus.Api`, `Nexus.Application`, `Nexus.Domain` and `Nexus.Infrastructure`, with dependencies pointing inward.
- **API:** REST with OpenAPI, routes versioned under `/api/v1/`.
- **Testing:** xUnit for backend, Vitest with Testing Library for frontend, and Playwright for critical end-to-end journeys.

## Alternatives considered

- **Microservices:** rejected. They add operational overhead, distributed failure modes and deployment complexity that a solo project does not need.
- **Non-relational databases:** rejected. The domain relies on relationships between tasks, projects, notes and events, which benefit from foreign keys and transactional integrity.

## Consequences

- One codebase and one database keep development, testing and operation simple.
- Module boundaries inside the monolith must be maintained by convention and by tests, not by network separation.
- A later move to separate services would require a new decision.
- Using current LTS versions gives a supported runtime. Versions are pinned in the project files and must be re-verified when they are upgraded.
