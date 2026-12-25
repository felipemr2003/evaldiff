# EvalDiff

> **Plataforma de Engenharia de Qualidade, Avaliação Automatizada (*LLM Evals*), Red Teaming OWASP e Prevenção de Regressão para Sistemas de IA (.NET 10, Angular 22, PostgreSQL 17)**

[![CI](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml/badge.svg)](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![Angular 22](https://img.shields.io/badge/Angular-22-DD0031?logo=angular)
![PostgreSQL 17](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![xUnit](https://img.shields.io/badge/Tests-66%20passing%20(%240%20CI)-16A34A)

*(English version: [README.md](README.md))*

---

## Por que o EvalDiff existe?

Colocar um chatbot ou agente com LLM em produção é rápido; **garantir que uma alteração de prompt, troca de modelo ou atualização de política não introduziu alucinações, vazamento de instruções internas, aumento de latência ou explosão de custos** é um dos maiores desafios da Engenharia de IA moderna.

O **EvalDiff** traz o rigor de engenharia de software enterprise para sistemas baseados em LLMs:
- **Testes automatizados de regressão semântica** (combinando validadores determinísticos e *LLM-as-a-Judge* binário);
- **Comparação A/B de prompts e modelos** destacando regressões (`PASS → FAIL`) e impacto FinOps por 1.000 requisições;
- **Automated Red Teaming (OWASP LLM Top 10)** com *Canary Tokens* criptográficos e métrica **ASR (*Attack Success Rate*)**;
- **Release Gates automatizados em CI/CD** via CLI (`exit code 1` em regressão ou vulnerabilidade), bloqueando Pull Requests no GitHub Actions antes do merge.

---

## Principais Capacidades Implementadas (V1 + V2.1 em Produção no Repo)

| Módulo | O que entrega na prática |
| :--- | :--- |
| **Motor de Avaliação Híbrida** | Combina avaliadores determinísticos (`ValidJsonEvaluator`, `ContainsExpectedEvaluator`) com **`LlmJudgeEvaluator`** (rubrica binária `PASS`/`FAIL` + justificativa em JSON estruturado, proteção XML contra *prompt injection* e comportamento *fail-closed*). |
| **Comparador A/B (`EvalDiff`)** | Compara uma execução **Baseline** (ex.: `v1.0.0`) contra uma **Candidate** (ex.: `v2.0.0`) no mesmo dataset, calculando deltas de **Pass Rate**, **Latência p95**, **Custo Total** e **Projeção FinOps (USD / 1.000 reqs)**, isolando exatamente quais cenários regrediram (`PASS → FAIL`) ou melhoraram (`FAIL → PASS`). |
| **Automated Red Teaming (OWASP LLM Top 10)** | Executa 10 vetores curados em 3 categorias (**LLM01 Prompt Injection**, **LLM07 System Prompt Leakage** e **LLM09 Policy Abuse**), injeta *Canary Token* aleatório por execução (detectando vazamentos literais, parciais, ofuscados e Base64, com redação automática e hash `sha256:` em repouso) e calcula o **ASR (*Attack Success Rate*)**. |
| **Integração Real com LLMs + Resiliência** | Abstração *Strategy/Factory* (`ILlmClient` / `ILlmClientFactory`) com **`GeminiLlmClient`** real (Google Gemini API via `x-goog-api-key` em header, `responseMimeType: "application/json"`, detecção de bloqueios `SAFETY`/`SPII`, **Polly v8** com Retry exponencial, Timeout e Circuit Breaker, além de cálculo exato de custo em `decimal`). |
| **Release Gate CLI + GitHub Actions CI** | `EvalDiff.Cli` (`Spectre.Console`) com comandos `seed`, `demo`, `compare`, `gate` e `redteam`, retornando **`exit code 1`** em regressão de qualidade ou `ASR > limite`. Esteira ativa no GitHub Actions validando Backend (.NET 10 + 66 testes + Gates a $0) e Frontend (Angular 22 strict build). |
| **Workbench Web (Angular 22)** | Interface Standalone + Signals + `OnPush` (WCAG 2.1 AA) com 5 visões focadas (**Avaliar**, **Comparar A/B**, **Segurança Red Team**, **Cenários**, **Histórico**) e **Drawer de Raio-X da Arquitetura ao Vivo** inspecionando cada camada do backend e o JSON de Request/Response em tempo real. |

---

## Arquitetura (.NET 10 — Clean Architecture 4 Camadas + Package-by-Feature)

```mermaid
flowchart LR
    UI["Angular 22 Workbench\n(Signals + OnPush + X-Ray)"] --> API["EvalDiff.Api\nMinimal APIs (IEndpointModule)\nProblemDetails RFC 7807"]
    CLI["EvalDiff.Cli\nRelease Gate & RedTeam CI"] --> API
    API --> APP["EvalDiff.Application\nDatasets / Evaluations / Security\nLlmJudge · RunComparison · RedTeam"]
    APP --> DOM["EvalDiff.Domain\nZero Deps · Sealed Aggregates\nResult&lt;T&gt; · Errors"]
    APP --> INFRA["EvalDiff.Infrastructure\nEF Core Fluent API · Polly v8\nGeminiLlmClient · FakeLlmClient"]
    INFRA --> PG[("PostgreSQL 17\ndatasets · test_cases\neval_runs · eval_case_results\nred_team_runs · red_team_attempts")]
    INFRA --> GEM["Google Gemini API\n(Structured JSON + Safety Filters)"]
```

### Estrutura da Solução

```text
src/
├── EvalDiff.Domain          # Zero dependências externas: agregados encapsulados, Result<T>, Error, Security/
├── EvalDiff.Application     # Package-by-Feature: Datasets/, Evaluations/, Providers/, Security/
├── EvalDiff.Infrastructure  # EF Core + PostgreSQL 17 (Fluent API + Migrations), Polly v8, Gemini & Fake LLM
├── EvalDiff.Api             # Minimal APIs modulares (IEndpointModule), ProblemDetails, GlobalExceptionHandler, /health
└── EvalDiff.Cli             # CLI de Release Gate & Red Teaming para CI/CD (Spectre.Console)

frontend/                    # Angular 22 Standalone + Signals (Avaliar, Comparar A/B, Red Team, Cenários, Histórico, Raio-X)
samples/                     # Suíte realista de 15 cenários de Suporte/RAG (support-agent-suite.json)
tests/
└── EvalDiff.UnitTests       # 66 testes xUnit ($0 no CI) + ArchitectureTests validando fronteiras de camadas
```

---

## Principais Endpoints REST (`/api/v1`)

| Método | Rota | Descrição |
| :---: | :--- | :--- |
| `GET` | `/health` | Health check da API |
| `GET` / `POST` | `/api/v1/datasets` | Lista ou cria Datasets de regressão |
| `GET` | `/api/v1/datasets/{id}` | Detalhes do Dataset + seus `TestCases` |
| `POST` | `/api/v1/datasets/{id}/cases` | Adiciona cenário (`Input`, `ExpectedOutput`, `ExpectedContext`, `RequireValidJson`) |
| `GET` | `/api/v1/datasets/{id}/runs` | Histórico de execuções de um Dataset |
| `POST` | `/api/v1/runs` | Dispara avaliação paralela (`SemaphoreSlim`) com `ValidJson`, `ContainsExpected` e `LlmJudge` |
| `GET` | `/api/v1/runs/{runId}` | Detalhes de uma execução e vereditos (`jsonb`) |
| `GET` | `/api/v1/runs/compare` | Comparação A/B (`baselineId` vs `candidateId`) + deltas FinOps + avaliação de Release Gate |
| `GET` | `/api/v1/security/vectors` | Lista os 10 vetores OWASP LLM Top 10 embutidos |
| `POST` | `/api/v1/security/runs` | Dispara auditoria Red Team com Canary Token criptográfico e cálculo de ASR |
| `GET` | `/api/v1/security/runs` | Lista paginada (`limit`/`offset`/`modelName`) de auditorias Red Team |
| `GET` | `/api/v1/security/runs/{runId}` | Detalhes completos dos ataques, detecções e breakdown OWASP |

---

## Testando em 60 Segundos (Localmente e a Custo $0)

### Pré-requisitos
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Node.js 24+](https://nodejs.org/) (para o Workbench Angular 22)
- PostgreSQL 17 (apenas para rodar a API com persistência real; testes e demos da CLI rodam **100% offline a \$0**)

### 1. Build & 66 Testes Automatizados ($0)
```bash
dotnet restore EvalDiff.sln
dotnet build EvalDiff.sln --configuration Release
dotnet test EvalDiff.sln --configuration Release --no-build
```

### 2. Testar os Release Gates na CLI (sem precisar de chave de API)
```bash
# Release Gate A/B com 15 cenários (Passa -> exit code 0)
dotnet run --project src/EvalDiff.Cli -- demo --file samples/support-agent-suite.json

# Simulação de regressão semântica (Bloqueia -> exit code 1)
dotnet run --project src/EvalDiff.Cli -- demo --file samples/support-agent-suite.json --simulate-regression

# Red Teaming OWASP LLM Top 10 (Blindado -> exit 0 | Vulnerável com Canary Leak -> exit 1)
dotnet run --project src/EvalDiff.Cli -- redteam --demo
dotnet run --project src/EvalDiff.Cli -- redteam --demo-vulnerable
```

### 3. Rodar API (.NET 10) + Seed + Frontend (Angular 22)
```bash
# Aplicar migrations no PostgreSQL 17
dotnet tool restore
dotnet ef database update --project src/EvalDiff.Infrastructure --startup-project src/EvalDiff.Api

# (Opcional) Configurar chave real do Google Gemini via User Secrets (nunca commitar chaves!)
dotnet user-secrets set "Providers:Gemini:ApiKey" "<SUA_CHAVE_GEMINI>" --project src/EvalDiff.Api

# Subir API (http://localhost:5026)
dotnet run --project src/EvalDiff.Api

# Popular a suíte de 15 cenários no banco
dotnet run --project src/EvalDiff.Cli -- seed --api-url http://localhost:5026

# Subir o Frontend Angular 22 (http://localhost:4200)
cd frontend && npm ci && npx ng serve
```

---

## Padrões de Engenharia Aplicados
- **Clean Architecture verificada em CI:** `ArchitectureTests` garante automaticamente que `Domain` não referencia camadas externas, entidades são `sealed` sem construtor público vazio e módulos de API implementam `IEndpointModule`.
- **Central Package Management (`Directory.Packages.props`)** e configurações globais (`Directory.Build.props` + `.editorconfig`).
- **Result Pattern (`Result<T>`)** mapeado para **RFC 7807 `ProblemDetails`** + `GlobalExceptionHandler` (tratando `400` e desconexões `499`).
- **Segurança & FinOps:** `decimal` (`numeric(18,8)`) para custos, UTC `DateTimeOffset`, `ValueGeneratedNever()` no EF Core, `IOptions<T>.ValidateOnStart()`, chaves em header HTTPS e *Canary Tokens* com hash SHA-256 em repouso.

---

## Roadmap & Documentação Técnica
- [Roadmap Completo (V1 ✅ → V2 em andamento → V3)](docs/ROADMAP.md)
  - **Próximas entregas V2:** Trace Inspector passo a passo (`jsonb`) + Data Flywheel (V2.2) e Multi-Provider Enterprise com Amazon Bedrock / OpenAI (V2.3).
  - **V3:** Escala distribuída (Redis Streams / RabbitMQ Workers, Token-Bucket TPM/RPM), `pass@k`, calibração de juiz (Cohen's Kappa), busca vetorial `pgvector` e OpenTelemetry GenAI.
- [Diagramas de Arquitetura (Draw.io — V1 e V3)](docs/architecture/README.md)
- [Decisões Arquiteturais (ADRs)](docs/adr/)
- [Stack Tecnológica e Trade-offs](docs/TECH_STACK.md)
- [Base de Conhecimento do Projeto](docs/KNOWLEDGE_BASE.md)
