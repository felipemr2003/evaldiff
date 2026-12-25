# EvalDiff — Phased Engineering Roadmap (V1 -> V2 -> V3)

This roadmap follows an incremental delivery strategy: each milestone is shippable, testable, and portfolio-ready without over-engineering prematurely.

---

## V1 — Lean Senior Foundation (MVP)
**Goal:** End-to-end working LLM Evaluation & Regression Engine with CI/CD Release Gate and A/B Comparison UI.

- [x] 4-Layer Clean Architecture + Package-by-Feature solution (`EvalDiff.Domain`, `EvalDiff.Application`, `EvalDiff.Infrastructure`, `EvalDiff.Api` with Modular Minimal APIs, `EvalDiff.Cli`, `EvalDiff.UnitTests` + `ArchitectureTests`)
- [x] Enterprise standards: Central Package Management (`Directory.Packages.props`), `.editorconfig`, `Result<T>`, `IUnitOfWork`, encapsulated Domain Entities, ProblemDetails (RFC 7807), CI workflow
- [x] PostgreSQL 17 persistence with EF Core Fluent API (`IEntityTypeConfiguration<T>`) & Migrations
- [x] Real LLM Providers behind `ILlmClient` (Gemini) with `IOptions<T>` and Polly resilience
- [x] Hybrid Evaluators: deterministic (`ValidJsonEvaluator`, `ContainsExpectedEvaluator`) + calibrated binary `LlmJudgeEvaluator` (`PASS`/`FAIL` + structured JSON rationale)
- [x] Controlled concurrent execution via `SemaphoreSlim` (`InMemoryRunDispatcher`)
- [x] `EvalDiff.Cli` (`evaldiff gate`, `evaldiff compare`, `evaldiff seed`, `evaldiff demo`) + GitHub Actions CI workflow blocking PRs on quality/cost/latency regression
- [x] Frontend (Angular 22 Workbench with Architecture X-Ray, `LlmJudge` UI, and A/B Diff view highlighting regressions & FinOps deltas)
- [x] Demo Support Agent 15-case regression suite (`samples/support-agent-suite.json`) for 60-second zero-cost demos and live regression gate proof

---

## V2 — Production Observability & AI Security
**Goal:** Deepen AI Engineering maturity with agent trajectory inspection and automated Red Teaming.

- [x] **Automated Red Teaming module (V2.1):** curated OWASP LLM Top 10 attack suites (Prompt Injection, System Prompt Leakage with crypto-random canary tokens & SHA-256 rest fingerprint, Policy Abuse) + Attack Success Rate (ASR) metric + PostgreSQL 17 persistence + CLI `evaldiff redteam` + Angular Security view
- [ ] **Step-by-step Trace Inspector:** capture intermediate agent steps (prompt -> RAG retrieval -> tool calls -> final output) stored in PostgreSQL `jsonb` and visualized as a tree in the UI
- [ ] **Data Flywheel:** one-click promotion of failed production/eval traces into permanent regression test cases
- [ ] **Amazon Bedrock Provider (`BedrockLlmClient`):** enterprise multi-provider showcase via Strategy Pattern

---

## V3 — Distributed Scale & Statistical Rigor
**Goal:** Staff-level systems engineering & evaluation rigor.

- [ ] Swap `InMemoryRunDispatcher` for distributed queue + worker (`Redis` / `RabbitMQ` + `TokenBucket` TPM/RPM rate limiter) via `IRunDispatcher` without touching `EvalDiff.Core`
- [ ] Non-determinism handling: `k`-trial execution (`pass@k`, variance) and statistical regression thresholds
- [ ] **Judge Calibration Suite:** validate `LlmJudgeEvaluator` agreement against human-labeled golden sets (Cohen's Kappa)
- [ ] Semantic assertions & failure clustering with PostgreSQL `pgvector`
- [ ] OpenTelemetry GenAI Semantic Conventions span ingestion
