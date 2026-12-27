# EvalDiff

> **AI QA, LLM Evaluation, OWASP Red Teaming, Trace Inspector, Data Flywheel & Multi-Provider Regression Engine** — Evaluate prompts, models, and agent outputs across Google Gemini, OpenAI, and Amazon Bedrock with deterministic checks, binary LLM-as-a-Judge rubrics, step-by-step Trace Inspection, automated OWASP Red Teaming, FinOps tracking, and CI/CD Release Gates.

[![CI](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml/badge.svg)](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml)

🇧🇷 **Leia em Português (Guia Completo):** [README.pt-BR.md](README.pt-BR.md)

## Why EvalDiff?
Shipping LLM features into production is easy; knowing whether a prompt tweak or model switch silently degraded quality, increased latency, or spiked cost is hard. **EvalDiff** brings enterprise software engineering rigor (automated regression testing, diffing, architecture tests, and CI gates) to applied AI systems.

## Architecture (4-Layer Clean Architecture + Package-by-Feature — .NET 10)

```text
src/
├── EvalDiff.Domain         # Zero external dependencies: encapsulated entities, Result<T>, Errors
├── EvalDiff.Application    # Package-by-Feature: Datasets/, Evaluations/, Providers/ (services, interfaces, DTOs)
├── EvalDiff.Infrastructure # EF Core + PostgreSQL 17 (Fluent API), Multi-Provider LLMs (Gemini, OpenAI, Bedrock SigV4), Dispatchers
├── EvalDiff.Api            # Modular Minimal APIs (IEndpointModule, /api/v1/...), ProblemDetails (RFC 7807), /health
└── EvalDiff.Cli            # CI/CD Release Gate CLI (reuses Application & Infrastructure directly)

tests/
└── EvalDiff.UnitTests      # xUnit tests ($0 FakeLlmClient) + automated ArchitectureTests enforcing boundaries
```

## Documentation & Architecture Diagrams
- [Architecture Diagrams (V1 & V3 in Draw.io)](docs/architecture/README.md)
- [Phased Roadmap (V1 -> V2 -> V3)](docs/ROADMAP.md)
- [Knowledge Base](docs/KNOWLEDGE_BASE.md)
- [Tech Stack & Trade-offs](docs/TECH_STACK.md)
- [V1 Step-by-Step Guide](docs/STEP_BY_STEP_GUIDE.md)
- [Architecture Decision Records (ADRs)](docs/adr/)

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

### Run the API, Angular Workbench & Release Gate CLI
```bash
# 1. Start the .NET 10 Minimal API (http://localhost:5026)
dotnet run --project src/EvalDiff.Api

# 2. Seed the 15-case support regression suite into PostgreSQL 17
dotnet run --project src/EvalDiff.Cli -- seed --api-url http://localhost:5026

# 3. Run the zero-cost 15-case Demo Agent Release Gate & OWASP Red Team Gate locally
dotnet run --project src/EvalDiff.Cli -- demo
dotnet run --project src/EvalDiff.Cli -- demo --simulate-regression   # exits with code 1
dotnet run --project src/EvalDiff.Cli -- redteam --demo              # ASR 0% -> exit 0
dotnet run --project src/EvalDiff.Cli -- redteam --demo-vulnerable   # ASR 40% -> exit 1

# 4. Start the Angular 22 Workbench (http://localhost:4200)
cd frontend && npm install && npx ng serve
```
Health check: `GET http://localhost:5026/health`

## Engineering Standards
- **4-Layer Clean Architecture** verified automatically by `ArchitectureTests`
- **Package-by-Feature** organization inside `Domain` and `Application`
- **Central Package Management** (`Directory.Packages.props`) & global build settings (`Directory.Build.props`)
- **Result Pattern (`Result<T>`)** + RFC 7807 `ProblemDetails` via `ResultExtensions`
- **Unit of Work (`IUnitOfWork`)**, **Strategy**, **Factory**, and **Options (`ValidateOnStart`)** patterns
- **Encapsulated Domain Entities** (`decimal` for currency, UTC `DateTimeOffset`, Fluent API persistence configs)
