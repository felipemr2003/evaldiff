# EvalDiff

> **Plataforma de Engenharia de Qualidade, Avaliação Automatizada (*LLM Evals*), Red Teaming OWASP e Prevenção de Regressão para Sistemas de IA (.NET 10, Angular 22, PostgreSQL 17)**

[![CI](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml/badge.svg)](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![Angular 22](https://img.shields.io/badge/Angular-22-DD0031?logo=angular)
![PostgreSQL 17](https://img.shields.io/badge/PostgreSQL-17-4169E1?logo=postgresql&logoColor=white)
![xUnit](https://img.shields.io/badge/Tests-149%20passing%20(%240%20CI)-16A34A)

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

## Principais Capacidades Implementadas (V1 + V2 ✅ + V3.1 & V3.2 em Produção)

| Módulo | O que entrega na prática |
| :--- | :--- |
| **Motor de Avaliação Híbrida + `pass@k` / `pass^k` (V3.1)** | Combina avaliadores determinísticos (`ValidJsonEvaluator`, `ContainsExpectedEvaluator`) com **`LlmJudgeEvaluator`** e execução **multi-trial (`k = 1..10`)** com amostragem estocástica (`Temperature 0.0..1.0`), calculando **`pass@k` (capacidade)**, **`pass^k` (consistência)** e **detecção de cenários Flaky** (`TrialsJson` em `jsonb`). |
| **Judge Calibration Suite — Cohen's Kappa (V3.1)** | Audita o próprio `LlmJudgeEvaluator` contra um **Golden Dataset balanceado de 12 amostras** (6 PASS / 6 FAIL), calculando **Matriz de Confusão (TP/FP/TN/FN)**, **Cohen's Kappa ($\kappa$)**, faixa de **Landis & Koch**, Precision/Recall/F1, persistência em `judge_calibration_runs` e gate de CLI (`evaldiff calibrate --demo`). |
| **Comparador A/B (`EvalDiff`)** | Compara uma execução **Baseline** contra uma **Candidate** — inclusive **cross-provider** (Gemini vs OpenAI vs Amazon Bedrock) e entre `k` diferentes com FinOps normalizado por trial — calculando deltas de **Pass Rate**, **`pass^k`**, **Latência p95**, **Projeção USD / 1.000 reqs** e bloqueio por **Flaky Cases**. |
| **Multi-Provider Enterprise (Gemini, OpenAI & Amazon Bedrock)** | Arquitetura *Strategy/Factory* (`ILlmClient` / `ILlmClientFactory`) com **`GeminiLlmClient`**, **`OpenAiLlmClient`** (Chat Completions, `o1`/`o3`/`o4`, `json_object` guard) e **`BedrockLlmClient`** (Converse API, assinador puro .NET 10 **AWS SigV4** + Bearer dual auth, **Bedrock Guardrails**), todos com **Polly v8**, `ModelPricingCatalog` e descoberta via `GET /api/v1/providers`. |
| **Automated Red Teaming (OWASP LLM Top 10)** | Executa 10 vetores curados em 3 categorias (**LLM01**, **LLM07**, **LLM09**), injeta *Canary Token* aleatório com hash `sha256:` em repouso e calcula o **ASR (*Attack Success Rate*)**. |
| **Trace Inspector & Data Flywheel** | Árvore passo a passo de execução (`TraceJson` em `jsonb`) e promoção de falhas ou ataques OWASP em **1 clique** para cenários permanentes de regressão (`/api/v1/flywheel/*`). |
| **Workers Assíncronos, Token-Bucket & OpenTelemetry GenAI (V3.2)** | Execução assíncrona (`POST /api/v1/runs/async` → `202 Accepted` + `Location` + cancelamento `/cancel`) via `IEvalJobQueue` (`ChannelEvalJobQueue` plugável para Redis/RabbitMQ) e `EvalRunBackgroundWorker` com recuperação de órfãos; **Dual Token-Bucket (RPM + TPM)** por provedor; e instrumentação **OpenTelemetry GenAI (`gen_ai.*`)** com `ActivitySource`/`Meter`, buffer circular zero-PII (`GET /api/v1/telemetry/summary`) e painel ao vivo no Angular 22. |
| **Release Gate CLI + GitHub Actions CI** | `EvalDiff.Cli` (`Spectre.Console`) com comandos `seed`, `demo`, `compare`, `gate`, `redteam` e **`calibrate`**, retornando **`exit code 1`** em regressão, `ASR > limite` ou juiz descalibrado (`κ < gate`). Esteira ativa no GitHub Actions com **149 testes a $0** e Angular 22 strict build. |
| **Workbench Web (Angular 22)** | Interface Standalone + Signals + `OnPush` (WCAG 2.1 AA) com 7 visões focadas (**Avaliar**, **Comparar A/B**, **Segurança Red Team**, **Calibração Kappa**, **Telemetria OTel**, **Cenários**, **Histórico**) e **Drawer de Raio-X da Arquitetura ao Vivo**. |

---

## Arquitetura (.NET 10 — Clean Architecture 4 Camadas + Package-by-Feature)

```mermaid
flowchart LR
    UI["Angular 22 Workbench\n(Signals + OnPush + X-Ray)"] --> API["EvalDiff.Api\nMinimal APIs (IEndpointModule)\nProblemDetails RFC 7807"]
    CLI["EvalDiff.Cli\nRelease Gate & RedTeam CI"] --> API
    API --> APP["EvalDiff.Application\nDatasets / Evaluations / Security\nLlmJudge · RunComparison · RedTeam"]
    APP --> DOM["EvalDiff.Domain\nZero Deps · Sealed Aggregates\nResult&lt;T&gt; · Errors"]
    APP --> INFRA["EvalDiff.Infrastructure\nEF Core Fluent API · Polly v8\nGemini · OpenAI · Bedrock (SigV4) · Fake"]
    INFRA --> PG[("PostgreSQL 17\ndatasets · test_cases\neval_runs · eval_case_results (TraceJson)\nred_team_runs · red_team_attempts")]
    INFRA --> LLMS["LLM Providers\nGoogle Gemini · OpenAI · Amazon Bedrock"]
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
└── EvalDiff.UnitTests       # 149 testes xUnit ($0 no CI) + ArchitectureTests validando fronteiras de camadas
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
| `POST` | `/api/v1/runs` | Dispara avaliação paralela (`SemaphoreSlim`) com `ValidJson`, `ContainsExpected`, `LlmJudge` e `pass@k` (`201 Created` em Sync ou `202 Accepted` em Async) |
| `POST` | `/api/v1/runs/async` | Enfileira avaliação no Background Worker (`HTTP 202 Accepted` + header `Location`, até 1.000 trials) |
| `POST` | `/api/v1/runs/{runId}/cancel` | Cancela uma execução `Pending` ou `Running` com transição atômica |
| `GET` | `/api/v1/telemetry/summary` | Telemetria ao vivo: fila de workers, Dual Token-Bucket (RPM/TPM) e últimos 50 spans OpenTelemetry GenAI (`gen_ai.*`, zero PII) |
| `GET` | `/api/v1/runs/{runId}` | Detalhes de uma execução e vereditos (`jsonb`) |
| `GET` | `/api/v1/runs/compare` | Comparação A/B (`baselineId` vs `candidateId`) + deltas FinOps + avaliação de Release Gate |
| `GET` | `/api/v1/providers` | Catálogo dinâmico de provedores (Fake, Gemini, OpenAI, Amazon Bedrock), status de configuração e tabela FinOps (USD / 1M tokens) |
| `GET` | `/api/v1/security/vectors` | Lista os 10 vetores OWASP LLM Top 10 embutidos |
| `POST` | `/api/v1/security/runs` | Dispara auditoria Red Team com Canary Token criptográfico e cálculo de ASR |
| `GET` | `/api/v1/security/runs` | Lista paginada (`limit`/`offset`/`modelName`) de auditorias Red Team |
| `GET` | `/api/v1/security/runs/{runId}` | Detalhes completos dos ataques, detecções e breakdown OWASP |
| `GET` | `/api/v1/calibration/dataset` | Retorna o Golden Dataset balanceado (12 amostras rotuladas por humanos) para calibração de juiz |
| `POST` | `/api/v1/calibration/runs` | Audita um modelo `LlmJudge` e calcula Matriz de Confusão + Cohen's Kappa (`κ`) persistidos no PostgreSQL 17 |
| `GET` | `/api/v1/calibration/runs` | Histórico paginado de calibrações de juiz |
| `POST` | `/api/v1/flywheel/promote-eval-result` | Data Flywheel: promove um `EvalCaseResult` falho para `TestCase` permanente de regressão |
| `POST` | `/api/v1/flywheel/promote-redteam-attempt` | Data Flywheel: promove um ataque OWASP comprometido para `TestCase` permanente |

---

## Testando em 60 Segundos (Localmente e a Custo $0)

### Pré-requisitos
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Node.js 24+](https://nodejs.org/) (para o Workbench Angular 22)
- PostgreSQL 17 (apenas para rodar a API com persistência real; testes e demos da CLI rodam **100% offline a $0**)

### 1. Build & Testes Automatizados ($0)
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
# Calibração de Juiz via Cohen's Kappa (Calibrado -> exit 0 | Enviesado -> exit 1)
dotnet run --project src/EvalDiff.Cli -- calibrate --demo
dotnet run --project src/EvalDiff.Cli -- calibrate --demo-uncalibrated
```
```bash
# Aplicar migrations no PostgreSQL 17
dotnet tool restore
dotnet ef database update --project src/EvalDiff.Infrastructure --startup-project src/EvalDiff.Api

# (Opcional) Configurar chaves reais via User Secrets (nunca commitar chaves!)
dotnet user-secrets set "Providers:Gemini:ApiKey" "<SUA_CHAVE_GEMINI>" --project src/EvalDiff.Api
dotnet user-secrets set "Providers:OpenAI:ApiKey" "<SUA_CHAVE_OPENAI>" --project src/EvalDiff.Api
dotnet user-secrets set "Providers:Bedrock:BearerToken" "<SEU_TOKEN_BEDROCK>" --project src/EvalDiff.Api
# Ou via IAM AWS SigV4 (Providers:Bedrock:AccessKeyId + Providers:Bedrock:SecretAccessKey)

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
- [Roadmap Completo (V1 ✅ → V2 ✅ → V3 próxima fase)](docs/ROADMAP.md)
  - **V3 (Escala Distribuída & Rigor Estatístico):** Workers assíncronos via Redis Streams / RabbitMQ, Token-Bucket Rate Limiter (TPM/RPM), `pass@k` / variância estatística, calibração de juiz (Cohen's Kappa), busca vetorial `pgvector` e OpenTelemetry GenAI.
- [Diagramas de Arquitetura (Draw.io — V1 e V3)](docs/architecture/README.md)
- [Decisões Arquiteturais (ADRs)](docs/adr/)
- [Stack Tecnológica e Trade-offs](docs/TECH_STACK.md)
- [Base de Conhecimento do Projeto](docs/KNOWLEDGE_BASE.md)
