# EvalDiff

> **AI QA, LLM Evaluation, Hybrid RAG Diagnostics, OWASP Red Teaming, OpenTelemetry GenAI & Multi-Provider Regression Engine** — Evaluate prompts, models, RAG pipelines, and agents across Google Gemini, OpenAI, and Amazon Bedrock with deterministic checks, calibrated binary LLM-as-a-Judge rubrics (Cohen's Kappa), `pass@k`/`pass^k` statistical rigor, Hybrid Retrieval (RRF) root-cause diagnostics, Failure Clustering, step-by-step Trace Inspection, automated OWASP Red Teaming, FinOps tracking, and CI/CD Release Gates.

[![CI](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml/badge.svg)](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![Angular 22](https://img.shields.io/badge/Angular-22-DD0031?logo=angular)
![PostgreSQL 17 + pgvector](https://img.shields.io/badge/PostgreSQL%2017-pgvector-4169E1?logo=postgresql&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-Multi--Stage%20Non--Root-2496ED?logo=docker&logoColor=white)

🇧🇷 **Leia em Português (Guia Completo):** [README.pt-BR.md](README.pt-BR.md)

## Why EvalDiff?
Shipping LLM features into production is easy; knowing whether a prompt tweak, RAG index change, or model switch silently introduced hallucinations, retrieval drops, prompt-injection leaks, latency regressions, or FinOps cost spikes is hard. **EvalDiff** brings production software engineering rigor (automated regression suites, statistical `pass@k`, A/B diffing, architecture tests, and CI/CD release gates) to applied AI systems — with **100% of V1 + V2 + V3 delivered**.

## Architecture (4-Layer Clean Architecture + Package-by-Feature — .NET 10)

```text
src/
├── EvalDiff.Domain         # Zero external dependencies: sealed aggregates, Result<T>, Errors, Security, Calibration
├── EvalDiff.Application    # Package-by-Feature: Datasets/, Evaluations/, Embeddings/, Rag/, Security/, Calibration/, Telemetry/
├── EvalDiff.Infrastructure # EF Core + PostgreSQL 17, Multi-Provider LLMs (Gemini, OpenAI, Bedrock SigV4), Async Worker, Dual Token-Bucket, OTel GenAI
├── EvalDiff.Api            # Modular Minimal APIs (IEndpointModule, /api/v1/...), ProblemDetails (RFC 7807), /health + Docker --healthcheck
└── EvalDiff.Cli            # CI/CD Release Gate CLI (demo, gate, compare, redteam, calibrate, rag, seed)

frontend/                   # Angular 22 Standalone + Signals + OnPush (8 focused views + Live Architecture X-Ray)
docker/                     # PostgreSQL 17 pgvector init + hardened non-root multi-stage Dockerfiles & Compose stack
tests/
└── EvalDiff.UnitTests      # 160 zero-cost xUnit tests ($0 CI) + ArchitectureTests enforcing strict layer boundaries
```

## Documentation & Architecture Diagrams
- [Phased Roadmap (V1 ✅ + V2 ✅ + V3 ✅ — 100% Complete)](docs/ROADMAP.md)
- [Architecture Diagrams (V1 & V3 in Draw.io)](docs/architecture/README.md)
- [Knowledge Base](docs/KNOWLEDGE_BASE.md)
- [Tech Stack & Trade-offs](docs/TECH_STACK.md)
- [Architecture Decision Records (ADRs)](docs/adr/)

## Quick Start (One-Command Docker Stack)

```bash
cp .env.example .env
docker compose up --build
```
- **Angular 22 Workbench:** http://localhost:4200
- **.NET 10 API Health:** http://localhost:5026/health
- **PostgreSQL 17 + pgvector:** `127.0.0.1:5433` (migrations + `CREATE EXTENSION vector` run automatically on boot)

## Quick Start (Local SDK — $0 Cost)

### Build & Run Tests ($0 cost)
```bash
dotnet restore EvalDiff.sln
dotnet build EvalDiff.sln --configuration Release
dotnet test EvalDiff.sln --configuration Release --no-build
```

### Run All 4 CI/CD Release Gates via CLI ($0 cost)
```bash
# 1. A/B Regression Gate (15-case support suite)
dotnet run --project src/EvalDiff.Cli -- demo --file samples/support-agent-suite.json
dotnet run --project src/EvalDiff.Cli -- demo --file samples/support-agent-suite.json --simulate-regression  # exit 1

# 2. OWASP LLM Top 10 Red Teaming Gate (Canary Leakage + ASR)
dotnet run --project src/EvalDiff.Cli -- redteam --demo              # ASR 0% -> exit 0
dotnet run --project src/EvalDiff.Cli -- redteam --demo-vulnerable   # ASR 40% -> exit 1

# 3. LLM-as-a-Judge Calibration Gate (Cohen's Kappa)
dotnet run --project src/EvalDiff.Cli -- calibrate --demo              # calibrated -> exit 0
dotnet run --project src/EvalDiff.Cli -- calibrate --demo-uncalibrated # biased -> exit 1

# 4. Hybrid RAG Diagnostics Gate (Dense + BM25 RRF · Retrieval vs. Generation)
dotnet run --project src/EvalDiff.Cli -- rag --demo           # 4/4 Healthy -> exit 0
dotnet run --project src/EvalDiff.Cli -- rag --demo-degraded  # detects RetrievalFailure & Hallucination -> exit 1
```

## Engineering Standards
- **4-Layer Clean Architecture** verified automatically by `ArchitectureTests`
- **Central Package Management** (`Directory.Packages.props`), `Directory.Build.props`, `.editorconfig`
- **Result Pattern (`Result<T>`)** + RFC 7807 `ProblemDetails` + `GlobalExceptionHandler`
- **Multi-Provider Resilience:** Polly v8 Retry/Timeout/Circuit Breaker, `AllowAutoRedirect = false`, Dual Token-Bucket (RPM + TPM), OpenTelemetry GenAI (`gen_ai.*`), and non-root read-only Docker containers
