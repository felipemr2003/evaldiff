# EvalDiff

> **Plataforma Enterprise de Engenharia de Qualidade para IA (*LLM Evals*), Diagnóstico RAG Híbrido, Red Teaming OWASP, OpenTelemetry GenAI e Prevenção de Regressão (.NET 10, Angular 22, PostgreSQL 17 + `pgvector`, Docker)**

[![CI](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml/badge.svg)](https://github.com/felipemr2003/evaldiff/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![Angular 22](https://img.shields.io/badge/Angular-22-DD0031?logo=angular)
![PostgreSQL 17 + pgvector](https://img.shields.io/badge/PostgreSQL%2017-pgvector-4169E1?logo=postgresql&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-Multi--Stage%20Non--Root-2496ED?logo=docker&logoColor=white)
![xUnit](https://img.shields.io/badge/Tests-160%20passing%20(%240%20CI)-16A34A)

*(English version: [README.md](README.md))*

---

## Por que o EvalDiff existe?

Colocar um chatbot, pipeline RAG ou agente com LLM em produção é rápido; **garantir que uma alteração de prompt, reindexação de chunks ou troca de modelo não introduziu alucinações, falhas silenciosas de retrieval, vazamento de instruções internas, aumento de latência ou explosão de custos FinOps** é um dos maiores desafios da Engenharia de IA moderna.

O **EvalDiff** entrega **100% do roadmap V1 + V2 + V3** trazendo rigor enterprise para sistemas baseados em LLMs:
- **Avaliação híbrida com rigor estatístico (`pass@k` / `pass^k`)**, combinando validadores determinísticos, *LLM-as-a-Judge* binário calibrado com **Cohen's Kappa ($\kappa$)** e asserções vetoriais (`SemanticSimilarityEvaluator`);
- **Diagnóstico RAG Híbrido (Dense Cosine + BM25 via RRF)** separando automaticamente **Retrieval Failure** de **Generation Hallucination** + **Failure Clustering** semântico;
- **Comparação A/B cross-provider** (Gemini, OpenAI, Amazon Bedrock SigV4) destacando regressões (`PASS → FAIL`) e projeção FinOps por 1.000 requisições;
- **Automated Red Teaming (OWASP LLM Top 10)** com *Canary Tokens* criptográficos e métrica **ASR (*Attack Success Rate*)**;
- **Escala distribuída & Observabilidade GenAI:** Workers assíncronos (`202 Accepted` + cancelamento atômico), **Dual Token-Bucket (RPM + TPM)**, **OpenTelemetry GenAI (`gen_ai.*`)** e stack **Docker multi-stage non-root** pronto para subir em 1 comando.

---

## Capacidades Implementadas — V1 ✅ · V2 ✅ · V3 ✅ (100% Completo)

| Módulo | O que entrega na prática |
| :--- | :--- |
| **Motor de Avaliação Híbrida + `pass@k` / `pass^k` (V1 + V3.1)** | Combina avaliadores determinísticos (`ValidJson`, `ContainsExpected`), **`SemanticSimilarityEvaluator`** vetorial e **`LlmJudgeEvaluator`** binário com execução **multi-trial (`k = 1..10`, `Temperature 0.0..1.0`)**, calculando **`pass@k` (capacidade)**, **`pass^k` (consistência)** e **detecção de cenários Flaky** (`TrialsJson` em `jsonb`). |
| **Judge Calibration Suite — Cohen's Kappa (V3.1)** | Audita o próprio `LlmJudgeEvaluator` contra um **Golden Dataset balanceado de 12 amostras** (6 PASS / 6 FAIL), calculando **Matriz de Confusão (TP/FP/TN/FN)**, **Cohen's Kappa ($\kappa$)**, faixa de **Landis & Koch**, Precision/Recall/F1, persistência em `judge_calibration_runs` e gate de CLI (`evaldiff calibrate --demo`). |
| **Diagnóstico RAG Híbrido (RRF) & Failure Clustering (V3.3)** | `IEmbeddingClient` plugável (**`HashEmbeddingClient`** FNV-1a 64-bit a `$0` + **`GeminiEmbeddingClient`** `:batchEmbedContents` com rate limit), **`HybridRetriever`** (**Dense Cosine + Okapi BM25 via Reciprocal Rank Fusion $k=60$**), classificador 2×2 (**Healthy / RetrievalFailure / GenerationHallucination / BothDegraded**) e **Failure Clustering** sob demanda por centroides cosseno (`GET /api/v1/runs/{id}/clusters`). |
| **Comparador A/B (`EvalDiff`) & FinOps** | Compara **Baseline vs. Candidate** (inclusive cross-provider e entre `k` diferentes com FinOps normalizado por trial), calculando deltas de **Pass Rate**, **`pass^k`**, **Latência p95**, **Projeção USD / 1.000 reqs** e bloqueio por regressões ou flaky cases. |
| **Multi-Provider Enterprise (Gemini, OpenAI & Amazon Bedrock — V2.3)** | Arquitetura *Strategy/Factory* (`ILlmClient` / `ILlmClientFactory`) com **`GeminiLlmClient`**, **`OpenAiLlmClient`** (`o1`/`o3`/`o4`, `json_object` guard) e **`BedrockLlmClient`** (Converse API, assinador puro .NET 10 **AWS SigV4** + Bearer dual auth, **Bedrock Guardrails**), todos com **Polly v8**, `AllowAutoRedirect = false`, `ModelPricingCatalog` e `GET /api/v1/providers`. |
| **Automated Red Teaming OWASP + Trace Inspector + Data Flywheel (V2.1–V2.2)** | 10 vetores curados **OWASP LLM Top 10** (**LLM01**, **LLM07**, **LLM09**), *Canary Token* criptográfico com hash `sha256:` em repouso, **ASR**, **Trace Inspector** passo a passo (`TraceJson` em `jsonb`) e **Data Flywheel** em 1 clique (`/api/v1/flywheel/*`). |
| **Workers Assíncronos, Token-Bucket & OpenTelemetry GenAI (V3.2)** | `POST /api/v1/runs/async` (`202 Accepted` + `Location` + `/cancel`) via `IEvalJobQueue` (`ChannelEvalJobQueue` plugável para Redis/RabbitMQ) e `EvalRunBackgroundWorker` com recuperação de órfãos; **Dual Token-Bucket (RPM + TPM)** por provedor; e **OpenTelemetry GenAI (`gen_ai.*`)** com buffer circular zero-PII (`GET /api/v1/telemetry/summary`). |
| **Release Gate CLI + GitHub Actions CI + Docker Non-Root (V1–V3.3)** | `EvalDiff.Cli` (`Spectre.Console`) com 4 gates automatizados no GitHub Actions (`demo`, `redteam`, `calibrate`, `rag`) + **160 testes xUnit a `$0`** + stack **Docker Compose** multi-stage non-root (`pgvector/pgvector:pg17` + `.NET 10 API` com `--healthcheck` e `pg_advisory_lock` + Angular 22 / Nginx unprivileged com CSP). |
| **Workbench Web (Angular 22)** | Interface Standalone + Signals + `OnPush` (WCAG 2.1 AA) com **8 visões focadas** (**Avaliar + Failure Clustering**, **Comparar A/B**, **Segurança Red Team**, **Calibração Kappa**, **Telemetria OTel**, **RAG & Vetores**, **Cenários**, **Histórico**) e **Drawer de Raio-X da Arquitetura ao Vivo**. |

---

## Arquitetura (.NET 10 — Clean Architecture 4 Camadas + Package-by-Feature)

```mermaid
flowchart LR
    UI["Angular 22 Workbench\n(8 Visões · Signals · OnPush · X-Ray)"] --> API["EvalDiff.Api\nMinimal APIs (IEndpointModule)\nProblemDetails RFC 7807"]
    CLI["EvalDiff.Cli\n4 CI/CD Release Gates"] --> API
    API --> APP["EvalDiff.Application\nEvaluations · Rag (RRF) · Embeddings\nClustering · Security · Calibration"]
    APP --> DOM["EvalDiff.Domain\nZero Deps · Sealed Aggregates\nResult&lt;T&gt; · Errors"]
    APP --> INFRA["EvalDiff.Infrastructure\nEF Core · Async Worker · Token-Bucket\nOTel GenAI · Gemini · OpenAI · Bedrock"]
    INFRA --> PG[("PostgreSQL 17 + pgvector\ndatasets · test_cases · eval_runs\neval_case_results · red_team_*\njudge_calibration_runs")]
    INFRA --> LLMS["LLM & Embedding Providers\nGoogle Gemini · OpenAI · Amazon Bedrock"]
```

---

## Principais Endpoints REST (`/api/v1`)

| Método | Rota | Descrição |
| :---: | :--- | :--- |
| `GET` | `/health` | Health check da API + conectividade real no PostgreSQL 17 |
| `GET` / `POST` | `/api/v1/datasets` | Lista ou cria Datasets de regressão |
| `GET` | `/api/v1/datasets/{id}` | Detalhes do Dataset + seus `TestCases` |
| `POST` | `/api/v1/datasets/{id}/cases` | Adiciona cenário (`Input`, `ExpectedOutput`, `ExpectedContext`, `RequireValidJson`) |
| `GET` | `/api/v1/datasets/{id}/runs` | Histórico de execuções de um Dataset |
| `POST` | `/api/v1/runs` | Dispara avaliação paralela (`SemaphoreSlim`) com `ValidJson`, `ContainsExpected`, `LlmJudge`, `SemanticSimilarity` e `pass@k` |
| `POST` | `/api/v1/runs/async` | Enfileira avaliação no Background Worker (`HTTP 202 Accepted` + header `Location`, até 1.000 trials) |
| `POST` | `/api/v1/runs/{runId}/cancel` | Cancela uma execução `Pending` ou `Running` com transição atômica |
| `GET` | `/api/v1/runs/{runId}` | Detalhes de uma execução, traces (`TraceJson`), trials (`TrialsJson`) e vereditos (`jsonb`) |
| `GET` | `/api/v1/runs/{runId}/clusters` | **Failure Clustering:** agrupa falhas da execução por similaridade cosseno com medoid e avaliador dominante |
| `GET` | `/api/v1/runs/compare` | Comparação A/B (`baselineId` vs `candidateId`) + deltas FinOps + avaliação de Release Gate |
| `GET` | `/api/v1/rag/corpus` | Retorna o corpus RAG embutido (10 chunks de políticas) |
| `POST` | `/api/v1/rag/diagnose` | **Diagnóstico RAG Híbrido (RRF):** calcula Context Recall, AP@K, Faithfulness e causa raiz 2×2 |
| `POST` | `/api/v1/rag/suite` | Executa a suíte diagnóstica RAG saudável ou degradada (`simulateDegraded=true`) |
| `GET` | `/api/v1/telemetry/summary` | Telemetria ao vivo: fila de workers, Dual Token-Bucket (RPM/TPM) e últimos 50 spans OTel GenAI (`gen_ai.*`, zero PII) |
| `GET` | `/api/v1/providers` | Catálogo dinâmico de provedores (Fake, Gemini, OpenAI, Amazon Bedrock), status e tabela FinOps |
| `GET` / `POST` | `/api/v1/security/*` | Vetores OWASP LLM Top 10 e auditorias Red Team com Canary Token + ASR |
| `GET` / `POST` | `/api/v1/calibration/*` | Golden Dataset (12 amostras) e execuções de calibração de juiz com Cohen's Kappa ($\kappa$) |
| `POST` | `/api/v1/flywheel/*` | Data Flywheel: promove falhas ou ataques OWASP comprometidos em `TestCase` permanente |

---

## Subindo Tudo em 1 Comando com Docker (Stack Completo)

```bash
cp .env.example .env
docker compose up --build
```
- **Workbench Angular 22:** http://localhost:4200
- **API .NET 10 (Health Check):** http://localhost:5026/health
- **PostgreSQL 17 + `pgvector`:** `127.0.0.1:5433` (migrations com `pg_advisory_lock` + extensão `vector` aplicadas automaticamente)

---

## Testando Localmente sem Docker (a Custo `$0`)

### 1. Build & 160 Testes Automatizados (`$0`)
```bash
dotnet restore EvalDiff.sln
dotnet build EvalDiff.sln --configuration Release
dotnet test EvalDiff.sln --configuration Release --no-build
```

### 2. Rodar os 4 Release Gates da CLI (100% offline a `$0`)
```bash
# 1. Release Gate A/B com 15 cenários (Passa -> exit 0 | Regressão -> exit 1)
dotnet run --project src/EvalDiff.Cli -- demo --file samples/support-agent-suite.json
dotnet run --project src/EvalDiff.Cli -- demo --file samples/support-agent-suite.json --simulate-regression

# 2. Red Teaming OWASP LLM Top 10 (Blindado -> exit 0 | Vulnerável -> exit 1)
dotnet run --project src/EvalDiff.Cli -- redteam --demo
dotnet run --project src/EvalDiff.Cli -- redteam --demo-vulnerable

# 3. Calibração de Juiz via Cohen's Kappa (Calibrado -> exit 0 | Enviesado -> exit 1)
dotnet run --project src/EvalDiff.Cli -- calibrate --demo
dotnet run --project src/EvalDiff.Cli -- calibrate --demo-uncalibrated

# 4. Diagnóstico RAG Híbrido RRF (Saudável -> exit 0 | RetrievalFailure/Hallucination -> exit 1)
dotnet run --project src/EvalDiff.Cli -- rag --demo
dotnet run --project src/EvalDiff.Cli -- rag --demo-degraded
```

---

## Documentação Técnica
- [Roadmap Completo (V1 ✅ · V2 ✅ · V3 ✅ — 100% Concluído)](docs/ROADMAP.md)
- [Diagramas de Arquitetura (Draw.io — V1 e V3)](docs/architecture/README.md)
- [Decisões Arquiteturais (ADRs)](docs/adr/)
- [Stack Tecnológica e Trade-offs](docs/TECH_STACK.md)
- [Base de Conhecimento do Projeto](docs/KNOWLEDGE_BASE.md)
