# Architecture Diagrams (Draw.io)

This folder stores the editable **Draw.io (`.drawio` XML)** system architecture diagrams following the **Docs-as-Code** standard (versioned alongside source code in Git).

## Available Diagrams

| File | Milestone | Description |
| :--- | :---: | :--- |
| [`evaldiff-v1-architecture.drawio`](evaldiff-v1-architecture.drawio) | **V1 (MVP)** | Lean 4-layer Clean Architecture (.NET 10 Minimal APIs, `SemaphoreSlim`, PostgreSQL 17, deterministic + binary LLM Judge, CLI Release Gate). |
| [`evaldiff-v3-architecture.drawio`](evaldiff-v3-architecture.drawio) | **V3 (Target)** | Full production scale architecture (Redis/RabbitMQ + Distributed Workers, Token-Bucket Rate Limiter, Red Teaming OWASP, OpenTelemetry Trace Inspector, `pgvector`, `pass@k` + Cohen's Kappa, Amazon Bedrock). |

## How to Open & Edit
1. **VS Code (Recommended):** Install the free **`Draw.io Integration`** extension (`hediet.vscode-drawio`) and click any `.drawio` file directly inside the repository.
2. **Draw.io Web:** Open `https://app.diagrams.net/?splash=0` and drag-and-drop any `.drawio` file onto the canvas (or go to **File → Open from → Device...**).
