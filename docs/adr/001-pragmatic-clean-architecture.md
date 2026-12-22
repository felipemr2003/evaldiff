# ADR-001: 4-Layer Clean Architecture with Package-by-Feature & Modular Minimal APIs

- **Status:** Accepted
- **Date:** 2026-12-22

## Context
We evaluated modern .NET 10 enterprise architectural practices (Microsoft Learn, Jason Taylor Clean Architecture, Milan Jovanovic):
1. **Domain vs Application separation & Package-by-Feature:** Merging Domain and Application into one project with generic `Services/` and `Interfaces/` folders creates low cohesion as the codebase grows.
2. **Minimal APIs vs MVC Controllers:** Microsoft recommends **Minimal APIs** as the modern default for new HTTP APIs in .NET 8/9/10 (lower runtime overhead, no heavy MVC pipeline, Native AOT compatibility). The main risk of Minimal APIs at scale—unstructured route definitions—is solved by enforcing modular endpoint contracts (`IEndpointModule`) + automated `ArchitectureTests`.
3. **Test Suite placement:** Keeping `tests/` separated from `src/` at the repository root avoids coupling production builds to test SDKs and follows Microsoft's official repository layout.

## Decision
1. Adopt strict **4-layer Clean Architecture**:
   - `src/EvalDiff.Domain` — Pure encapsulated entities, enums, and `Result<T>` primitives (**zero external dependencies**).
   - `src/EvalDiff.Application` — Organized by **Bounded Context / Feature** (`Datasets/`, `Evaluations/`, `Providers/`), co-locating each context's service, interfaces, and DTOs. Depends *only* on `Domain`.
   - `src/EvalDiff.Infrastructure` — Implements Application interfaces (`EF Core + PostgreSQL`, LLM Provider adapters, `InMemoryRunDispatcher` -> future queue dispatcher in V3).
   - `src/EvalDiff.Api` — Modern .NET 10 **Minimal APIs** (`/api/v1/...`) governed by `IEndpointModule` + `ResultExtensions` (RFC 7807 `ProblemDetails`), delegating 100% of orchestration to Application services.
   - `src/EvalDiff.Cli` — CI/CD CLI reusing `Application` and `Infrastructure`.
2. Enforce layer boundaries, Domain encapsulation, and `IEndpointModule` governance automatically via **`tests/EvalDiff.UnitTests/Architecture/ArchitectureTests.cs`**.

## Consequences
- High cohesion across bounded contexts (`Datasets`, `Evaluations`, `Providers`).
- Lean, modern .NET 10 HTTP pipeline without MVC overhead, while preserving strict team governance through `IEndpointModule` and `ArchitectureTests`.
