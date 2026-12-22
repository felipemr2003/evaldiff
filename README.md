# EvalDiff

> **AI QA & LLM Regression Engine** — Evaluate prompts, models, and agent outputs with deterministic checks, binary LLM-as-a-Judge rubrics, cost/latency tracking, and CI/CD Release Gates.

*(Leia em Português: [README.pt-BR.md](README.pt-BR.md))*

## Why EvalDiff?
Shipping LLM features into production is easy; knowing whether a prompt tweak or model switch silently degraded quality, increased latency, or spiked cost is hard. **EvalDiff** brings software engineering rigor (automated regression testing, diffing, and CI gates) to applied AI systems.

## Architecture (Pragmatic Clean Architecture — .NET 10)

```text
EvalDiff.Api   ──► Minimal APIs, Contracts (DTOs), ProblemDetails (RFC 7807), HealthChecks
     │
     ▼
EvalDiff.Core  ──► Encapsulated Entities, Result<T>, Interfaces (ILlmClient, IEvaluator,
     ▲             IUnitOfWork, IRunDispatcher), EvaluationEngineService (zero external deps)
     │
EvalDiff.Infra ──► EF Core + PostgreSQL 17 (Fluent API), LLM Provider Adapters, FakeLlmClient

EvalDiff.Cli   ──► CI/CD Release Gate CLI (reuses Core & Infra directly)
EvalDiff.Tests ──► xUnit test suite running deterministically at $0 API cost
```

See [docs/ROADMAP.md](docs/ROADMAP.md) for the phased **V1 -> V2 -> V3** delivery plan and [docs/adr/](docs/adr/) for Architecture Decision Records.

## Quick Start (Local)

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- PostgreSQL 17 (local service on port `5432` or via `docker compose up -d`)

### Build & Run Tests ($0 cost)
```bash
dotnet restore EvalDiff.sln
dotnet build EvalDiff.sln
dotnet test EvalDiff.sln
```

### Run the API
```bash
dotnet run --project src/EvalDiff.Api
```
Health check: `GET http://localhost:5000/health`

## Engineering Standards
- **Central Package Management** (`Directory.Packages.props`) & global build settings (`Directory.Build.props`)
- **Result Pattern (`Result<T>`)** + RFC 7807 `ProblemDetails`
- **Strategy & Factory Patterns** for pluggable evaluators and LLM providers
- **Encapsulated Domain Entities** (`decimal` for currency, UTC `DateTimeOffset`, Fluent API persistence configs)
- **Conventional Commits** & automated GitHub Actions CI
