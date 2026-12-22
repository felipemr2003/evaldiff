# ADR-001: Pragmatic Clean Architecture (3 Core Layers + CLI)

- **Status:** Accepted
- **Date:** 2026-12-22

## Context
EvalDiff requires:
1. Shared evaluation logic usable by both an HTTP API (`EvalDiff.Api`) and a CI/CD CLI (`EvalDiff.Cli`).
2. Zero-cost deterministic CI testing (`FakeLlmClient` swapped in place of real LLM providers).
3. A clean upgrade path from in-memory concurrent execution (V1) to distributed queue workers (V3).

Classic enterprise Clean Architecture often splits solutions into 8+ projects and wraps EF Core behind `GenericRepository<T>`, adding ceremony without real decoupling value. Conversely, pure Vertical Slices make sharing a core evaluation engine across API + CLI + future Workers harder.

## Decision
Adopt a **Pragmatic Clean Architecture** with 4 focused runtime projects:
- `EvalDiff.Core` — Domain Entities (encapsulated, zero external dependencies), Value/Result primitives, Interfaces (`ILlmClient`, `IEvaluator`, `IRunDispatcher`, `IUnitOfWork`), and core Evaluation Services.
- `EvalDiff.Infra` — Implements Core interfaces: EF Core (`AppDbContext` + `IEntityTypeConfiguration<T>`), LLM Provider adapters (`FakeLlmClient`, `GeminiLlmClient`, `OpenAiLlmClient`), and `IRunDispatcher` implementations.
- `EvalDiff.Api` — Thin HTTP boundary (Minimal APIs, Request/Response contracts, ProblemDetails RFC 7807, Health Checks, DI wiring).
- `EvalDiff.Cli` — Console runner for local workflows and GitHub Actions Release Gates, reusing `EvalDiff.Core` and `EvalDiff.Infra` directly.

## Consequences
- `EvalDiff.Core` remains 100% independent of EF Core, HTTP libraries, and LLM SDKs.
- We intentionally omit `GenericRepository<T>` wrappers; EF Core `AppDbContext` is exposed via focused persistence abstractions and atomic `IUnitOfWork`.
- Upgrading from V1 (`InMemoryRunDispatcher`) to V3 (`RabbitMqRunDispatcher`) requires changing a single DI registration in `EvalDiff.Infra`.
