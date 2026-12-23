# EvalDiff — Stack Tecnológica e Justificativa de Decisões

> Guia das tecnologias escolhidas para o projeto, o papel de cada uma e o **porquê** da escolha (trade-offs prontos para entrevistas técnicas).

---

## 1. Backend & Core (.NET 10)

| Tecnologia | Papel no Projeto | Por que escolhemos ela? (Trade-off Sênior) |
| :--- | :--- | :--- |
| **C# / .NET 10 (LTS)** | Linguagem e runtime de todo o backend e CLI | Alta performance, tipagem forte, `async/await` nativo excelente para I/O concorrente (`SemaphoreSlim`) e forte demanda em grandes empresas e bancos. Não precisamos de Python para IA aplicada (chamar LLMs é HTTP + JSON). |
| **ASP.NET Core Minimal APIs (`IEndpointModule`)** | Camada HTTP (`EvalDiff.Api`) | Padrão moderno recomendado pela Microsoft no .NET 8/9/10: menor overhead por requisição, sem pipeline pesado de MVC e compatível com Native AOT. O contrato `IEndpointModule` + `ArchitectureTests` resolve o risco de desorganização. |
| **Central Package Management (`Directory.Packages.props`)** | Gestão centralizada de pacotes NuGet | Evita conflitos de versão entre os 6 projetos da Solution — padrão de times .NET escaláveis. |
| **Options Pattern (`IOptions<T>` + `ValidateOnStart`)** | Configuração de chaves, modelos e concorrência | Falha rápido no startup (*fail-fast*) se uma configuração obrigatória estiver inválida, em vez de quebrar em produção horas depois. |
| **Polly / `Microsoft.Extensions.Http.Resilience`** *(Passo 2)* | Resiliência para chamadas às APIs de IA | APIs de LLM retornam `HTTP 429` (Rate Limit) e timeouts com frequência. Polly entrega Retry com *Exponential Backoff + Jitter*, Timeout e Circuit Breaker sem sujar o código de negócio. |

---

## 2. Persistência & Dados

| Tecnologia | Papel no Projeto | Por que escolhemos ela? (Trade-off Sênior) |
| :--- | :--- | :--- |
| **PostgreSQL 17** | Banco relacional principal (`datasets`, `test_cases`, `eval_runs`, `eval_case_results`) | Banco open-source mais respeitado do mercado; suporta nativamente **`jsonb`** (ideal para guardar vereditos e futuros traces) e extensão **`pgvector`** na V2/V3 — evitando manter 3 bancos diferentes (SQL + NoSQL + Vector DB). |
| **Entity Framework Core + Npgsql** | ORM, Migrations e consultas tipadas | Produtividade com controle total via **Fluent API (`IEntityTypeConfiguration<T>`)**, mantendo as entidades do `Domain` 100% limpas de atributos de banco. |

---

## 3. IA Aplicada & Avaliação

| Tecnologia / Padrão | Papel no Projeto | Por que escolhemos? |
| :--- | :--- | :--- |
| **Adapter próprio (`ILlmClient` / `ILlmClientFactory`)** | Comunicação multi-provedor (Fake, Gemini, OpenAI, futuro Bedrock) | Evita dependência pesada de frameworks "caixa preta" (como LangChain), dando controle total sobre contagem de tokens, custo exato em `decimal`, latência e troca limpa de provedor. |
| **Google Gemini API (Free Tier)** *(Passo 2)* | Primeiro provedor real na V1 | Oferece cota gratuita diária para desenvolvimento e portfólio + excelente velocidade e suporte a *Structured Outputs* (JSON). |
| **OpenAI API (`gpt-4o-mini`)** *(Passo 2/opcional)* | Segundo provedor para comparação A/B real | Permite demonstrar comparação real entre provedores diferentes (ex: Gemini vs OpenAI) e usar um modelo juiz diferente do avaliado (reduz *self-preference bias*). |
| **Amazon Bedrock** *(V2/V3)* | Provedor enterprise AWS | Muito valorizado em bancos e empresas corporativas na AWS (Claude/Llama/Nova sob IAM). Entra limpo como mais 1 implementação de `ILlmClient`. |

---

## 4. CLI, Testes, Frontend & Infra

| Tecnologia | Papel no Projeto | Por que escolhemos ela? |
| :--- | :--- | :--- |
| **Spectre.Console (`EvalDiff.Cli`)** | Interface de terminal e Release Gate no CI/CD | Gera tabelas ricas e legíveis no terminal e saída padronizada para pipelines do GitHub Actions com `exit code` 0 (aprovado) ou 1 (regressão bloqueada). |
| **xUnit + `FakeLlmClient` + `ArchitectureTests`** | Testes unitários, de motor e de arquitetura | Execução determinística em ~2 segundos a **custo $0**, sem depender de internet ou gastar créditos de LLM a cada commit. |
| **Frontend Web (Angular ou React + TypeScript)** *(Passo 6)* | Dashboard de Datasets, Comparação A/B e Gráficos | Consome os endpoints REST `/api/v1/...` da API .NET para exibir regressões lado a lado e gráficos de Acurácia × Latência (`p95`) × Custo. |
| **Docker Compose** | Reprodutibilidade do ambiente | Permite que qualquer desenvolvedor ou recrutador suba o PostgreSQL com 1 comando (`docker compose up -d`), mesmo enquanto rodamos Postgres 17 nativamente no `D:\`. |
| **GitHub Actions** | CI/CD e Release Gate de Pull Requests | Garante `dotnet build` + `dotnet test` automáticos e, no final da V1, executa o próprio `EvalDiff.Cli` para provar um bloqueio real de PR por regressão de prompt. |
