# ADR-001: 4-Layer Clean Architecture with Package-by-Feature & MVC Controllers

- **Status:** Accepted (Supersedes initial 3-layer `Core` draft)
- **Date:** 2026-12-22

## Context
During architectural review, we evaluated three critical design decisions against modern .NET enterprise standards (Microsoft Learn, Jason Taylor Clean Architecture, Milan Jovanovic):
1. **Domain vs Application separation & Package-by-Feature:** Merging Domain and Application into a single `Core` project with generic `Services/` and `Interfaces/` folders leads to low cohesion as the codebase grows.
2. **Controllers vs Minimal APIs:** Microsoft recommends Minimal APIs for greenfield Native AOT microservices, whereas MVC `Controllers/` remain the predominant enterprise governance standard across large .NET teams.
3. **Test Suite placement:** Keeping `tests/` separated from `src/` at the repository root prevents production builds from taking test SDK dependencies and mirrors Microsoft's official repository layout.

## Decision
1. Adopt strict **4-layer Clean Architecture**:
   - `src/EvalDiff.Domain` — Pure encapsulated entities, enums, and `Result<T>` primitives (**zero external dependencies**).
   - `src/EvalDiff.Application` — Organized by **Bounded Context / Feature** (`Datasets/`, `Evaluations/`, `Providers/`), co-locating each feature's service, interfaces, and DTOs. Depends *only* on `Domain`.
   - `src/EvalDiff.Infrastructure` — Implements Application interfaces (`EF Core + PostgreSQL`, LLM Provider adapters, `InMemoryRunDispatcher` -> future queue dispatcher in V3).
   - `src/EvalDiff.Api` — Thin ASP.NET Core **MVC Controllers** (`/api/v1/...`) inheriting from `ApiControllerBase`, delegating 100% of orchestration to Application services and returning RFC 7807 `ProblemDetails`.
   - `src/EvalDiff.Cli` — CI/CD CLI reusing `Application` and `Infrastructure`.
2. Keep automated tests in top-level **`tests/EvalDiff.UnitTests`** (including automated **ArchitectureTests** enforcing dependency direction in CI), ready to add `tests/EvalDiff.IntegrationTests` for real PostgreSQL container tests.

## Consequences
- High cohesion: everything related to a context (`Datasets`, `Evaluations`, `Providers`) lives together.
- Automated `ArchitectureTests` break the build immediately if any developer violates Clean Architecture layer rules.
- Controllers provide clear enterprise discoverability, explicit `[ProducesResponseType]` OpenAPI metadata, and zero business logic in the HTTP layer.
