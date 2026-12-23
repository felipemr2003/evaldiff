# EvalDiff (PT-BR)

> **Motor de QA e Regressão para LLMs** — Avalie prompts, modelos e agentes com checagens determinísticas, juiz binário (*LLM-as-a-Judge*), métricas de custo/latência e Release Gates no CI/CD.

*(English version: [README.md](README.md))*

## Arquitetura (.NET 10 — Clean Architecture 4 Camadas + Package-by-Feature)
- `src/EvalDiff.Domain` — Zero dependências externas: entidades encapsuladas organizadas por contexto (`Datasets/`, `Evaluations/`), `Result<T>` e `Error`.
- `src/EvalDiff.Application` — Organizada por **Contexto / Feature** (`Datasets/`, `Evaluations/`, `Providers/`), reunindo serviço, interfaces e DTOs de cada contexto.
- `src/EvalDiff.Infrastructure` — EF Core + PostgreSQL 17 (`IEntityTypeConfiguration<T>`), adapters de provedores de LLM (`FakeLlmClient`, futuros Gemini/OpenAI/Bedrock) e `InMemoryRunDispatcher`.
- `src/EvalDiff.Api` — **Minimal APIs modulares** (`IEndpointModule`, `/api/v1/datasets`, `/api/v1/runs`), `ProblemDetails` (RFC 7807), `GlobalExceptionHandler` e `/health`.
- `src/EvalDiff.Cli` — CLI para pipelines de CI/CD reutilizando `Application` e `Infrastructure`.
- `tests/EvalDiff.UnitTests` — Testes unitários a **R$ 0** + **ArchitectureTests** garantindo as fronteiras entre camadas automaticamente.

## Documentação & Diagramas de Arquitetura
- [Diagramas de Arquitetura (V1 e V3 no Draw.io)](docs/architecture/README.md)
- [Roadmap em Degraus (V1 → V2 → V3)](docs/ROADMAP.md)
- [Base de Conhecimento do Projeto](docs/KNOWLEDGE_BASE.md)
- [Stack Tecnológica e Trade-offs](docs/TECH_STACK.md)
- [Guia Passo a Passo da V1](docs/STEP_BY_STEP_GUIDE.md)
- [Decisões Arquiteturais (ADRs)](docs/adr/)

## Como Rodar Localmente
```bash
dotnet restore EvalDiff.sln
dotnet build EvalDiff.sln
dotnet test EvalDiff.sln
dotnet run --project src/EvalDiff.Api
```
