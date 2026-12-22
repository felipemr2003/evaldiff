# EvalDiff (PT-BR)

> **Motor de QA e Regressão para LLMs** — Avalie prompts, modelos e agentes com checagens determinísticas, juiz binário (*LLM-as-a-Judge*), métricas de custo/latência e Release Gates no CI/CD.

*(English version: [README.md](README.md))*

## Arquitetura (.NET 10 — Clean Architecture 4 Camadas + Package-by-Feature)
- `src/EvalDiff.Domain` — Zero dependências externas: entidades encapsuladas organizadas por contexto (`Datasets/`, `Evaluations/`), `Result<T>` e `Error`.
- `src/EvalDiff.Application` — Organizada por **Contexto / Feature** (`Datasets/`, `Evaluations/`, `Providers/`), reunindo serviço, interfaces e DTOs de cada contexto.
- `src/EvalDiff.Infrastructure` — EF Core + PostgreSQL 17 (`IEntityTypeConfiguration<T>`), adapters de provedores de LLM (`FakeLlmClient`, futuros Gemini/OpenAI/Bedrock) e `InMemoryRunDispatcher`.
- `src/EvalDiff.Api` — **MVC Controllers** magros (`/api/v1/datasets`, `/api/v1/runs`), `ApiControllerBase` com `ProblemDetails` (RFC 7807), `GlobalExceptionHandler` e `/health`.
- `src/EvalDiff.Cli` — CLI para pipelines de CI/CD reutilizando `Application` e `Infrastructure`.
- `tests/EvalDiff.UnitTests` — Testes unitários a **R$ 0** + **ArchitectureTests** garantindo as fronteiras entre camadas automaticamente.

Confira o plano em degraus (**V1 → V2 → V3**) em [docs/ROADMAP.md](docs/ROADMAP.md) e os ADRs em [docs/adr/](docs/adr/).

## Como Rodar Localmente
```bash
dotnet restore EvalDiff.sln
dotnet build EvalDiff.sln
dotnet test EvalDiff.sln
dotnet run --project src/EvalDiff.Api
```
