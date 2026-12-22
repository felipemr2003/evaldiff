# EvalDiff — Phased Engineering Roadmap (V1 -> V2 -> V3)

This roadmap follows an incremental delivery strategy: each milestone is shippable, testable, and portfolio-ready without over-engineering prematurely.

---

## V1 — Lean Senior Foundation (MVP)
**Goal:** End-to-end working LLM Evaluation & Regression Engine with CI/CD Release Gate and A/B Comparison UI.

- [x] 4-Layer Clean Architecture + Package-by-Feature solution (`EvalDiff.Domain`, `EvalDiff.Application`, `EvalDiff.Infrastructure`, `EvalDiff.Api` with Modular Minimal APIs, `EvalDiff.Cli`, `EvalDiff.UnitTests` + `ArchitectureTests`)
- [x] Enterprise standards: Central Package Management (`Directory.Packages.props`), `.editorconfig`, `Result<T>`, `IUnitOfWork`, encapsulated Domain Entities, ProblemDetails (RFC 7807), CI workflow
- [ ] PostgreSQL 17 persistence with EF Core Fluent API (`IEntityTypeConfiguration<T>`) & Migrations
- [ ] Real LLM Providers behind `ILlmClient` (Gemini + OpenAI) with `IOptions<T>` and Polly resilience
- [ ] Hybrid Evaluators: deterministic (`ValidJsonEvaluator`, `ToolCallEvaluator`, latency/cost bounds) + calibrated binary `LlmJudgeEvaluator` (`PASS`/`FAIL` + rationale)
- [ ] Controlled concurrent execution via `SemaphoreSlim` (`InMemoryRunDispatcher`)
- [ ] `EvalDiff.Cli` (`evaldiff gate`) + GitHub Action blocking PRs on quality/cost/latency regression
- [ ] Frontend (A/B diff table highlighting regressions + Accuracy/Latency/Cost charts)
- [ ] `EvalDiff.DemoAgent` sample target for out-of-the-box demos and live regression PR proof

---

## V2 — Production Observability & AI Security
**Goal:** Deepen AI Engineering maturity with agent trajectory inspection and automated Red Teaming.

- [ ] **Automated Red Teaming module:** structured attack suites (Prompt Injection, System Prompt Leakage with canary tokens, Tool Argument Abuse) + Attack Success Rate (ASR) metric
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
