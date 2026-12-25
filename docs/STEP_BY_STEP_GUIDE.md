# EvalDiff — Guia Passo a Passo da V1 (Roteiro de Execução)

> Cada passo abaixo foi desenhado para virar **1 ou 2 commits pequenos e atômicos na branch `develop`**, sempre terminando com `dotnet build` e `dotnet test` 100% verdes.

---

## Status Geral da V1

| Passo | Entrega | Status |
| :---: | :--- | :---: |
| **0** | Fundação: 4 camadas Clean Architecture, Minimal APIs, `FakeLlmClient`, `ArchitectureTests`, Diagramas Draw.io e Docs | ✅ Concluído |
| **1** | **Banco de Dados Real:** EF Core Migration (`InitialCreate`) aplicada no PostgreSQL 17 + teste E2E dos endpoints via HTTP | ✅ Concluído |
| **2** | **Provedor Real de IA + Resiliência:** `GeminiLlmClient` (Free Tier) via `HttpClientFactory` + **Polly** (Retry/Backoff/Timeout) + tabela de preços por token | ✅ Concluído |
| **3** | **Inteligência de Avaliação:** `LlmJudgeEvaluator` binário (`PASS`/`FAIL` + motivo em JSON estruturado, proteção XML anti-injection, fail-closed e FinOps) + testes com `FakeLlmClient` | ✅ Concluído |
| **4** | **Comparador A/B & Release Gate:** Endpoint `GET /api/v1/runs/compare?baselineId=...&candidateId=...` + política de regressão + `EvalDiff.Cli` (`gate` com `exit code 1`) + Tela A/B no Angular | ✅ Concluído |
| **5** | **Demo Agent Real & GitHub Actions CI:** Seed JSON de 15 cenários de Suporte/RAG (`samples/support-agent-suite.json`), comandos `evaldiff seed` / `evaldiff demo`, e workflow `.github/workflows/ci.yml` | ✅ Concluído |
| **6** | **Frontend Web (Angular 22 Workbench + X-Ray + LlmJudge + Matriz A/B):** Cadastro de Datasets/Cases, disparo de Runs com JudgeModel, Comparador A/B (destacando regressões e Release Gate) e Histórico | ✅ **V1 Completa** |

---

## Detalhamento de Cada Passo (O que fazer, Como fazer e Como validar)

### Passo 1 — EF Core Migration & Teste Real de Ponta a Ponta no PostgreSQL 17 🔜
**Por que agora?** Antes de plugar qualquer IA externa, precisamos provar que toda a espinha dorsal (`HTTP → Minimal API → Application → Domain → EF Core → PostgreSQL 17`) funciona de ponta a ponta com dados reais persistidos.

* **O que implementar:**
  1. Instalar a ferramenta local `dotnet-ef` (manifesto `.config/dotnet-tools.json` no repositório — assim seu colega só roda `dotnet tool restore`).
  2. Gerar a primeira Migration: `InitialCreate` em `src/EvalDiff.Infrastructure/Persistence/Migrations/`.
  3. Aplicar a migration no banco local `evaldiff` (`dotnet ef database update`) criando as 4 tabelas (`datasets`, `test_cases`, `eval_runs`, `eval_case_results`).
  4. Criar arquivo `src/EvalDiff.Api/EvalDiff.Api.http` com o roteiro completo de requisições para testar direto no Visual Studio 2026 / VS Code.
* **Como validar:**
  * Subir a API (`dotnet run --project src/EvalDiff.Api`), bater em `GET /health` (`200 Healthy`), criar um Dataset (`POST /api/v1/datasets`), adicionar 2 TestCases, rodar uma avaliação com `fake-v1` (`POST /api/v1/runs`), consultar o resultado (`GET /api/v1/runs/{id}`) e confirmar os registros no PostgreSQL via `psql`.
* **Commits pequenos previstos:**
  * `chore: add dotnet-ef local tool manifest`
  * `feat(persistence): add InitialCreate EF Core migration for PostgreSQL 17`
  * `docs(api): add end-to-end HTTP test requests in EvalDiff.Api.http`

---

### Passo 2 — Primeiro Provedor Real de IA (`GeminiLlmClient`) + Polly Resilience
**Por que agora?** Com o banco funcionando, plugamos a primeira IA real respeitando o *Strategy/Factory Pattern* sem alterar uma linha de `Domain` ou `Application`.

* **O que implementar:**
  1. Criar `GeminiOptions` (`ApiKey`, `BaseUrl`, `TimeoutSeconds`, `InputPricePer1MTokens`, `OutputPricePer1MTokens`) com `IOptions<T>` + `User Secrets` (nunca commitar API Key!).
  2. Implementar `GeminiLlmClient : ILlmClient` usando `IHttpClientFactory` + **Polly** (`AddStandardResilienceHandler` para retry exponencial em `429`/`5xx`).
  3. Registrar `GeminiLlmClient` no `DependencyInjection.cs` (automaticamente descoberto pela `LlmClientFactory`).
  4. Escrever testes unitários simulando `HttpMessageHandler` (resposta válida, cálculo de custo em `decimal` e tratamento de erro).
* **Como validar:** `dotnet test` 100% verde + 1 chamada real manual via `POST /api/v1/runs` usando `modelName: "gemini-2.5-flash"` com sua chave gratuita do Google AI Studio.

---

### Passo 3 — Avaliador `LlmJudgeEvaluator` (Juiz Binário `PASS`/`FAIL`)
**Por que agora?** É o grande diferencial de Engenharia de IA: sair só de checagens determinísticas (`ValidJson`, `ContainsExpected`) e avaliar **fidelidade ao contexto (anti-alucinação)** com rubrica estruturada.

* **O que implementar:**
  1. Criar `LlmJudgeEvaluator : IEvaluator` na camada `EvalDiff.Application/Evaluations/Evaluators/`.
  2. Prompt de avaliação exigindo JSON estrito `{ "passed": true/false, "reason": "..." }` comparando `ActualOutput` contra `TestCase.ExpectedContext`.
  3. Permitir configurar qual modelo atua como juiz (`JudgeModel` no `EvalEngineOptions`) para evitar *self-preference bias*.
  4. Testes unitários com `FakeLlmClient` validando `PASS`, `FAIL` e fallback seguro se o juiz retornar JSON inválido.

---

### Passo 4 — Comparador A/B (`EvalDiff` de verdade!) + Release Gate na CLI
**Por que agora?** Este é o recurso que dá nome ao projeto (**EvalDiff**): comparar *Baseline (v1)* vs *Candidate (v2)* e decidir se a mudança pode ir para produção.

* **O que implementar:**
  1. Serviço `RunComparisonService` na `Application/Evaluations/` que compara dois `EvalRun` do mesmo dataset:
     * Delta de `PassRate` (ex: `95% -> 82% = -13%`)
     * Delta de `P95LatencyMs` e `TotalCostUsd` (e custo projetado por 1.000 requisições)
     * Lista exata de **Regressões** (casos que eram `PASS` no baseline e viraram `FAIL` no candidato) e **Melhorias** (`FAIL -> PASS`).
  2. Endpoint `GET /api/v1/runs/compare?baselineId=...&candidateId=...`.
  3. Comando na `EvalDiff.Cli` (`evaldiff compare` / `evaldiff gate`) que exibe a tabela no terminal e retorna **`exit code 1`** se violar o limite configurado (ex: queda de acurácia > 5%).

---

### Passo 5 — Demo Agent + Prova Viva no GitHub Actions
**Por que agora?** Para qualquer recrutador ou Tech Lead conseguir rodar o projeto e ver valor real em 60 segundos.

* **O que implementar:**
  1. Criar um dataset pronto (seed JSON) de um cenário realista de **Suporte / RAG** com 15–20 casos.
  2. Ativar o workflow `.github/workflows/ci.yml` (`gh auth refresh -s workflow`).
  3. Abrir 1 Pull Request demonstrativo na `develop` com uma mudança que degrada o prompt e mostrar o Gate pegando a regressão.

---

### Passo 6 — Frontend Web (Pode ser iniciado pelo Dev B já logo após o Passo 1!)
**Por que após o Passo 1?** Assim que o Passo 1 finalizar, o Swagger/OpenAPI e o banco PostgreSQL já estarão vivos com dados reais via `FakeLlmClient` — o Dev B já consegue desenvolver 100% das telas em paralelo sem depender de chave de IA!

* **Telas essenciais da V1:**
  1. Lista e criação de **Datasets & Test Cases**.
  2. Tela para disparar um **EvalRun** e listar execuções anteriores.
  3. **Comparador A/B (`EvalDiff`):** selecionar Baseline vs Candidato, ver cards de delta (Acurácia, p95, Custo/1k) e tabela lado a lado destacando regressões em vermelho.
  4. 2 gráficos limpos: Evolução da Acurácia e Relação Custo × Latência.
