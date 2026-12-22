# ADR-002: Binary Rubric LLM-as-a-Judge & Zero-Cost CI Testing

- **Status:** Accepted
- **Date:** 2026-12-22

## Context
Naive LLM evaluation setups suffer from two major production flaws:
1. Asking an LLM judge for an arbitrary `1–10` score causes scale drift, verbosity bias, and inconsistent CI gates.
2. Calling real LLM APIs inside unit/integration test suites makes CI slow, expensive, and flaky.

## Decision
1. **Layered Evaluation:** Run fast, free deterministic evaluators first (JSON validity, expected tool call, latency/cost bounds), followed by structured binary (`PASS`/`FAIL` + brief rationale) LLM-as-a-Judge rubrics.
2. **Three-Tier Testing Strategy:**
   - **Unit tests (80%):** Pure C# testing of entities, evaluators, cost/p95 calculations, and gate policies (`$0`, milliseconds).
   - **Integration tests (15%):** Full engine execution against `FakeLlmClient` implementing `ILlmClient` (`$0`, deterministic).
   - **Real smoke tests (5%):** Opt-in/manual execution against low-cost models to verify real provider contracts.

## Consequences
- Every Pull Request runs full `dotnet build` and `dotnet test` in seconds with `$0` API spend and zero flakiness.
- Regression gates produce clear, actionable `PASS`/`FAIL` explanations rather than noisy floating-point averages.
