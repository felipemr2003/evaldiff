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
- [x] **Step-by-step Trace Inspector (V2.2):** capture intermediate execution steps (`PromptPrepared` -> `LlmGeneration` -> per-evaluator `Stopwatch` & FinOps spans) stored in PostgreSQL 17 `jsonb` (`TraceJson`) and visualized as an interactive execution tree in Angular 22
- [x] **Data Flywheel (V2.2):** one-click promotion of failed evaluation results and compromised OWASP Red Teaming attempts into permanent regression test cases (`/api/v1/flywheel/*`) with deduplication guard and Angular modal workflow
- [x] **Enterprise Multi-Provider Engine (V2.3):** decoupled `OpenAiLlmClient` (Chat Completions, reasoning models `o1`/`o3`/`o4`, `json_object` guard, refusal/content-filter mapping) + `BedrockLlmClient` (Amazon Bedrock Converse REST API, zero-SDK pure .NET 10 AWS SigV4 signer + Bearer dual auth, Bedrock Guardrails) + centralized `ModelPricingCatalog` + `GET /api/v1/providers` dynamic catalog integrated in Angular 22 (closes V2 100%)

---

## V3 — Distributed Scale & Statistical Rigor
**Goal:** Staff-level systems engineering & evaluation rigor.

- [x] **Non-determinism handling (`pass@k`, `pass^k` & Flakiness Variance — V3.1):** multi-trial execution (`TrialsPerCase` 1..10, cross-provider `Temperature` 0.0..1.0), exact Chen et al. unbiased `pass@m` + reliability consistency `pass^k`, per-trial FinOps normalization in A/B `RunComparisonService`, flaky release gate thresholds (`MaxFlakyCases`, `MinPassAllKRate`), and PostgreSQL 17 `TrialsJson` (`jsonb`) persistence
- [x] **Judge Calibration Suite (Cohen's Kappa — V3.1):** validate `LlmJudgeEvaluator` inter-rater agreement against a balanced 12-sample human-labeled Golden Dataset (confusion matrix TP/FP/TN/FN, $p_o$, $p_e$, Cohen's $\kappa$, Landis & Koch bands, Precision/Recall/F1, degenerate distribution fail-closed guard), persisted in PostgreSQL 17 (`judge_calibration_runs`), CLI `evaldiff calibrate --demo` in CI, and dedicated Angular 22 Calibration view
- [x] **Async Background Workers & Token-Bucket Rate Limiter (V3.2):** pluggable `IEvalJobQueue` (`ChannelEvalJobQueue` bounded backpressure + `QueuedRunDispatcher` + `EvalRunBackgroundWorker` with startup orphan recovery and atomic cancellation via `POST /api/v1/runs/async` → `202 Accepted` & `/cancel`) + per-provider Dual Token-Bucket Rate Limiter (RPM + TPM with post-response token reconciliation)
- [x] **OpenTelemetry GenAI Semantic Conventions (V3.2):** `.NET 10` `ActivitySource` + `Meter` (`gen_ai.operation.name`, `gen_ai.system`, `gen_ai.request.model`, `gen_ai.usage.*`, `evaldiff.cost_usd`, `evaldiff.rate_limit.wait_ms`), privacy-safe 50-span circular ring buffer (`GET /api/v1/telemetry/summary`), and dedicated Angular 22 Telemetry view
- [x] **Embeddings, Semantic Assertions, Hybrid RAG Diagnostics & Failure Clustering (V3.3):** pluggable `IEmbeddingClient` (`HashEmbeddingClient` FNV-1a 64-bit `$0` default + `GeminiEmbeddingClient` `:batchEmbedContents` with `ILlmRateLimiter`), opt-in `SemanticSimilarityEvaluator`, Hybrid Retrieval (`Dense Cosine` + `Sparse Okapi BM25` fused via RRF $k=60$) with 2×2 **Retrieval vs. Generation** root-cause diagnosis (`POST /api/v1/rag/diagnose`, `/suite`, CLI `evaldiff rag --demo` in CI), and on-demand Cosine Centroid **Failure Clustering** (`GET /api/v1/runs/{runId}/clusters`) integrated in Angular 22
- [x] **Production Docker Multi-Stage Stack & `pgvector` PostgreSQL 17 (V3.3):** hardened non-root multi-stage Dockerfiles (`EvalDiff.Api` with zero-curl `--healthcheck` & `pg_advisory_lock` auto-migration, Angular 22 + unprivileged Nginx with CSP/security headers), `pgvector/pgvector:pg17` Compose stack (`docker-compose.yml` + `.env.example`), completing **100% of V1 + V2 + V3**
