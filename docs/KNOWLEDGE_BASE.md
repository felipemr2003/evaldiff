# EvalDiff — Base de Conhecimento do Projeto (Knowledge Base)

> Documento vivo de referência para consulta rápida, alinhamento entre os devs e preparação para entrevistas técnicas.

---

## 1. Qual problema o EvalDiff resolve?
Em software tradicional, testes unitários garantem que uma alteração não quebrou o sistema. Em aplicações com **LLMs, RAG e Agentes**, alterar uma linha de prompt, mudar o tamanho dos *chunks* do RAG ou trocar de modelo (ex: `GPT-4o` → `Gemini Flash`) pode silenciosamente:
- Aumentar alucinações ou quebrar o formato JSON esperado;
- Fazer um agente parar de chamar a *tool* correta;
- Aumentar a latência (`p95`) ou explodir o custo por 1.000 requisições;
- Abrir brechas de segurança (*Prompt Injection*, vazamento de *System Prompt*).

O **EvalDiff** é uma plataforma de **AI QA, Avaliação (Evals) e Regressão Automática**: ele roda baterias de cenários contra versões diferentes de prompts/modelos, compara resultados A/B e atua como **Release Gate no CI/CD** bloqueando Pull Requests quando há regressão.

---

## 2. O que JÁ temos construído hoje (Estado Atual)

### Repositório & Fluxo Git
- **GitHub (Privado):** `https://github.com/felipemr2003/evaldiff`
- **Local:** `D:\Projects\evaldiff`
- **Estratégia de Branches:**
  - `main` — travada apenas com a fundação limpa e validada (11/11 testes passando).
  - `develop` — branch ativa onde evoluímos o projeto em **commits pequenos e atômicos** (Conventional Commits).

### Arquitetura Implementada (4 Camadas Clean Architecture + Package-by-Feature)
```text
src/
├── EvalDiff.Domain/             # Zero dependências externas!
│   ├── Common/                  # BaseEntity, Result<T>, Error
│   ├── Datasets/                # Dataset, TestCase (encapsulados, private set + Create)
│   └── Evaluations/             # EvalRun (Complete/PassRate/p95), EvalRunStatus, EvalCaseResult
│
├── EvalDiff.Application/        # Depende APENAS de Domain (organizado por contexto)
│   ├── Common/Abstractions/     # IUnitOfWork
│   ├── Datasets/                # IDatasetRepository, IDatasetService, DatasetService, DatasetDtos
│   ├── Evaluations/             # IEvalRunRepository, IEvaluator, IRunDispatcher, IEvaluationService,
│   │   └── Evaluators/          # EvaluationService + ValidJsonEvaluator, ContainsExpectedEvaluator
│   └── Providers/               # ILlmClient, ILlmClientFactory, LlmModels
│
├── EvalDiff.Infrastructure/     # Implementa interfaces da Application
│   ├── Persistence/             # AppDbContext (IUnitOfWork), Fluent API (Configurations/), Repositories
│   ├── Providers/               # EvalEngineOptions (ValidateOnStart), FakeLlmClient, LlmClientFactory
│   └── Dispatch/                # InMemoryRunDispatcher (ponto de troca para Fila/Worker na V3)
│
├── EvalDiff.Api/                # Minimal APIs Modulares (.NET 10)
│   ├── Endpoints/               # IEndpointModule, EndpointExtensions, ResultExtensions,
│   │                            # DatasetEndpoints (/api/v1/datasets), EvalRunEndpoints (/api/v1/runs)
│   └── Middleware/              # GlobalExceptionHandler (RFC 7807 ProblemDetails) + /health
│
└── EvalDiff.Cli/                # Console App (Spectre.Console) reutilizando Application + Infrastructure

tests/
└── EvalDiff.UnitTests/          # 11 testes xUnit ($0 com FakeLlmClient)
    ├── Architecture/            # ArchitectureTests (garante regras entre camadas no CI)
    ├── Datasets/                # DatasetServiceTests
    └── Evaluations/             # DeterministicEvaluatorTests, EvaluationServiceTests
```

### Diagramas & Documentação já criados
- `docs/architecture/evaldiff-v1-architecture.drawio` — Arquitetura V1 (Enxuta / MVP Sênior)
- `docs/architecture/evaldiff-v3-architecture.drawio` — Arquitetura V3 (Completa / Distribuída)
- `docs/ROADMAP.md` — Evolução em degraus **V1 → V2 → V3**
- `docs/adr/001-pragmatic-clean-architecture.md` — Decisão das 4 camadas, Package-by-Feature e Minimal APIs
- `docs/adr/002-binary-llm-judge-and-fake-testing.md` — Decisão do Juiz Binário e testes a custo $0

---

## 3. Padrões Sênior Aplicados (e como defendê-los em entrevista)
1. **Clean Architecture estrita verificada por teste:** `ArchitectureTests` quebra o build se `Domain` ou `Application` referenciarem `Infrastructure` ou `Api`.
2. **Package-by-Feature:** Em vez de pastas gigantes `Services/` e `Interfaces/`, tudo de um contexto (`Datasets/`, `Evaluations/`, `Providers/`) fica junto — alta coesão.
3. **Minimal APIs Modulares (`IEndpointModule`):** Performance e compatibilidade moderna do .NET 10 sem perder governança de time (também validada por `ArchitectureTests`).
4. **Entidades Encapsuladas:** Sem `public set`, sem construtor público vazio e dinheiro sempre em `decimal` (`CostUsd`, `TotalCostUsd`).
5. **Result Pattern + RFC 7807 (`ProblemDetails`):** Erros esperados de negócio (`400`, `404`, `409`) não usam `throw new Exception()` para controle de fluxo.
6. **Unit of Work (`IUnitOfWork`):** Transações atômicas no PostgreSQL sem acoplar a `Application` ao EF Core.
7. **Strategy & Factory Patterns:** Novos provedores (`Gemini`, `OpenAI`, `Bedrock`) e novos avaliadores (`LlmJudge`, `RedTeam`) entram sem alterar o motor (`EvaluationService`).
8. **Testes Determinísticos a R$ 0:** `FakeLlmClient` permite testar 100% do motor no CI em 2 segundos sem gastar API e sem *flakiness*.
