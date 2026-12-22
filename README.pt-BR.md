# EvalDiff (PT-BR)

> **Motor de QA e Regressão para LLMs** — Avalie prompts, modelos e agentes com checagens determinísticas, juiz binário (*LLM-as-a-Judge*), métricas de custo/latência e Release Gates no CI/CD.

*(English version: [README.md](README.md))*

## Objetivo
Colocar IA em produção é rápido; garantir que uma mudança de prompt ou troca de modelo não quebrou casos críticos, aumentou a latência (`p95`) ou explodiu o custo é o verdadeiro desafio. O **EvalDiff** aplica rigor de Engenharia de Software (testes de regressão, comparação A/B e CI/CD) a sistemas de IA aplicada.

## Arquitetura (.NET 10 — Clean Architecture Pragmática)
- `src/EvalDiff.Api` — Endpoints HTTP (Minimal APIs), contratos Request/Response, `ProblemDetails` (RFC 7807) e `/health`.
- `src/EvalDiff.Core` — Entidades encapsuladas, `Result<T>`, interfaces (`ILlmClient`, `IEvaluator`, `IUnitOfWork`, `IRunDispatcher`) e o Motor de Avaliação (`EvaluationEngineService`) sem dependências externas.
- `src/EvalDiff.Infra` — EF Core + PostgreSQL 17 (`IEntityTypeConfiguration<T>`), adapters de provedores de LLM e `FakeLlmClient`.
- `src/EvalDiff.Cli` — CLI para pipelines de CI/CD reutilizando o `Core` diretamente.
- `tests/EvalDiff.Tests` — Testes automatizados com xUnit rodando a **R$ 0** com `FakeLlmClient`.

Confira o plano em degraus (**V1 → V2 → V3**) em [docs/ROADMAP.md](docs/ROADMAP.md) e as decisões arquiteturais em [docs/adr/](docs/adr/).

## Como Rodar Localmente
```bash
dotnet restore EvalDiff.sln
dotnet build EvalDiff.sln
dotnet test EvalDiff.sln
dotnet run --project src/EvalDiff.Api
```
