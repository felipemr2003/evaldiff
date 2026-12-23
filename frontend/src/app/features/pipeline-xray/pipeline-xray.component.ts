import { CommonModule } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { PipelineXrayService } from '../../core/services/pipeline-xray.service';

@Component({
  selector: 'app-pipeline-xray',
  standalone: true,
  imports: [CommonModule],
  template: `
    <section class="xray-shell">
      <div class="xray-header">
        <div class="xray-title-group">
          <span class="xray-badge">RAIO-X AO VIVO</span>
          <h2>Fluxo na Arquitetura Clean Architecture (.NET 10)</h2>
        </div>

        @if (xray.selectedTrace(); as trace) {
          <div class="xray-meta">
            <span class="method-pill" [class.post]="trace.method === 'POST'">{{ trace.method }}</span>
            <code class="path-code">{{ trace.path }}</code>
            @if (trace.statusCode) {
              <span
                class="status-pill"
                [class.ok]="trace.outcome === 'success'"
                [class.err]="trace.outcome === 'error'"
              >
                HTTP {{ trace.statusCode }}
              </span>
            }
            @if (trace.durationMs !== undefined) {
              <span class="latency-pill">{{ trace.durationMs }} ms</span>
            }
            <button type="button" class="btn-ghost-sm" (click)="showInspector.set(!showInspector())">
              {{ showInspector() ? 'Ocultar JSON' : '{ } Ver Request / Response' }}
            </button>
          </div>
        }
      </div>

      @if (xray.selectedTrace(); as trace) {
        <div class="stages-track">
          @for (stage of trace.stages; track stage.id; let last = $last) {
            <div class="stage-node" [attr.data-status]="stage.status">
              <div class="stage-top">
                <span class="stage-num">{{ stage.stepNumber }}</span>
                <span class="stage-name">{{ stage.title }}</span>
                <span class="stage-dot"></span>
              </div>
              <div class="stage-sub">{{ stage.subtitle }}</div>
              <div class="stage-detail">{{ stage.detail }}</div>
            </div>
            @if (!last) {
              <div class="stage-arrow" [class.dim]="stage.status === 'skipped'">→</div>
            }
          }
        </div>

        <div class="xray-summary" [class.error-bar]="trace.outcome === 'error'">
          @if (trace.outcome === 'running') {
            <span class="spinner-xs"></span>
          }
          <span>
            <strong>{{ trace.actionTitle }}:</strong>
            {{ trace.outcome === 'error' ? trace.errorMessage : trace.explanation }}
          </span>
        </div>

        @if (showInspector()) {
          <div class="json-drawer">
            <div class="json-pane">
              <div class="json-pane-title">Request enviado pelo Angular</div>
              <pre>{{ formatJson(trace.requestPayload ?? '(sem body — requisição GET)') }}</pre>
            </div>
            <div class="json-pane">
              <div class="json-pane-title">Response devolvido pela API .NET 10</div>
              <pre>{{ formatJson(trace.responsePayload ?? '(aguardando resposta...)') }}</pre>
            </div>
          </div>
        }

        @if (xray.history().length > 1) {
          <div class="history-strip">
            <span class="history-label">Últimas chamadas:</span>
            @for (item of xray.history(); track item.id) {
              <button
                type="button"
                class="history-chip"
                [class.selected]="item.id === trace.id"
                [class.failed]="item.outcome === 'error'"
                (click)="xray.selectTrace(item)"
              >
                <span class="chip-method">{{ item.method }}</span>
                <span>{{ item.actionTitle }}</span>
                @if (item.durationMs !== undefined) {
                  <span class="chip-ms">{{ item.durationMs }}ms</span>
                }
              </button>
            }
          </div>
        }
      } @else {
        <div class="xray-empty">
          Clique em qualquer ação abaixo (criar dataset, adicionar caso ou rodar avaliação) para acompanhar ao vivo cada camada da sua arquitetura .NET 10.
        </div>
      }
    </section>
  `,
  styles: [`
    .xray-shell {
      background: #0f172a;
      color: #e2e8f0;
      border: 1px solid #1e293b;
      border-radius: 14px;
      padding: 16px 20px;
      margin-bottom: 20px;
      box-shadow: 0 8px 24px rgba(15, 23, 42, 0.14);
    }
    .xray-header {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
      margin-bottom: 14px;
    }
    .xray-title-group {
      display: flex;
      align-items: center;
      gap: 10px;
    }
    .xray-title-group h2 {
      margin: 0;
      font-size: 14px;
      font-weight: 600;
      color: #f8fafc;
    }
    .xray-badge {
      background: rgba(56, 189, 248, 0.15);
      color: #38bdf8;
      border: 1px solid rgba(56, 189, 248, 0.35);
      font-size: 10px;
      font-weight: 700;
      letter-spacing: 0.08em;
      padding: 3px 8px;
      border-radius: 999px;
    }
    .xray-meta {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
    }
    .method-pill {
      font-family: 'JetBrains Mono', monospace;
      font-size: 11px;
      font-weight: 600;
      padding: 2px 7px;
      border-radius: 6px;
      background: #1e3a8a;
      color: #93c5fd;
    }
    .method-pill.post {
      background: #064e3b;
      color: #6ee7b7;
    }
    .path-code {
      font-family: 'JetBrains Mono', monospace;
      font-size: 12px;
      color: #cbd5e1;
    }
    .status-pill {
      font-size: 11px;
      font-weight: 600;
      padding: 2px 8px;
      border-radius: 999px;
    }
    .status-pill.ok { background: rgba(16, 185, 129, 0.18); color: #34d399; }
    .status-pill.err { background: rgba(239, 68, 68, 0.2); color: #fca5a5; }
    .latency-pill {
      font-family: 'JetBrains Mono', monospace;
      font-size: 11px;
      color: #94a3b8;
    }
    .btn-ghost-sm {
      background: #1e293b;
      color: #e2e8f0;
      border: 1px solid #334155;
      border-radius: 8px;
      padding: 5px 10px;
      font-size: 12px;
      font-weight: 500;
      cursor: pointer;
    }
    .btn-ghost-sm:hover { background: #334155; }

    .stages-track {
      display: grid;
      grid-template-columns: 1fr auto 1fr auto 1fr auto 1fr auto 1fr;
      align-items: stretch;
      gap: 8px;
    }
    @media (max-width: 1080px) {
      .stages-track {
        grid-template-columns: 1fr;
      }
      .stage-arrow { display: none; }
    }
    .stage-node {
      background: #1e293b;
      border: 1px solid #334155;
      border-radius: 10px;
      padding: 10px 12px;
      transition: all 0.2s ease;
    }
    .stage-node[data-status="done"] {
      border-color: #10b981;
      background: rgba(16, 185, 129, 0.08);
    }
    .stage-node[data-status="active"] {
      border-color: #38bdf8;
      background: rgba(56, 189, 248, 0.12);
      box-shadow: 0 0 0 2px rgba(56, 189, 248, 0.2);
    }
    .stage-node[data-status="error"] {
      border-color: #ef4444;
      background: rgba(239, 68, 68, 0.1);
    }
    .stage-node[data-status="skipped"] {
      opacity: 0.42;
      border-style: dashed;
    }
    .stage-top {
      display: flex;
      align-items: center;
      gap: 7px;
      margin-bottom: 3px;
    }
    .stage-num {
      width: 18px;
      height: 18px;
      border-radius: 999px;
      background: #334155;
      color: #f8fafc;
      font-size: 10px;
      font-weight: 700;
      display: inline-flex;
      align-items: center;
      justify-content: center;
    }
    .stage-node[data-status="done"] .stage-num { background: #10b981; color: #052e16; }
    .stage-node[data-status="active"] .stage-num { background: #38bdf8; color: #082f49; }
    .stage-node[data-status="error"] .stage-num { background: #ef4444; color: #fff; }
    .stage-name {
      font-size: 12px;
      font-weight: 600;
      color: #f8fafc;
    }
    .stage-dot {
      margin-left: auto;
      width: 7px;
      height: 7px;
      border-radius: 50%;
      background: #475569;
    }
    .stage-node[data-status="done"] .stage-dot { background: #10b981; }
    .stage-node[data-status="active"] .stage-dot { background: #38bdf8; animation: pulse 1s infinite; }
    .stage-node[data-status="error"] .stage-dot { background: #ef4444; }
    .stage-sub {
      font-size: 10px;
      color: #94a3b8;
      margin-bottom: 5px;
    }
    .stage-detail {
      font-size: 11px;
      color: #cbd5e1;
      line-height: 1.35;
    }
    .stage-arrow {
      display: flex;
      align-items: center;
      justify-content: center;
      color: #64748b;
      font-weight: 700;
      font-size: 15px;
    }
    .stage-arrow.dim { opacity: 0.3; }

    .xray-summary {
      margin-top: 12px;
      padding: 9px 12px;
      border-radius: 8px;
      background: rgba(148, 163, 184, 0.08);
      font-size: 12.5px;
      color: #e2e8f0;
      display: flex;
      align-items: center;
      gap: 8px;
    }
    .xray-summary.error-bar {
      background: rgba(239, 68, 68, 0.14);
      color: #fecaca;
    }
    .json-drawer {
      margin-top: 12px;
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 12px;
    }
    @media (max-width: 900px) {
      .json-drawer { grid-template-columns: 1fr; }
    }
    .json-pane {
      background: #020617;
      border: 1px solid #1e293b;
      border-radius: 10px;
      overflow: hidden;
    }
    .json-pane-title {
      padding: 7px 12px;
      font-size: 11px;
      font-weight: 600;
      color: #94a3b8;
      border-bottom: 1px solid #1e293b;
      background: #0b1120;
    }
    .json-pane pre {
      margin: 0;
      padding: 12px;
      max-height: 240px;
      overflow: auto;
      font-family: 'JetBrains Mono', monospace;
      font-size: 11.5px;
      color: #bae6fd;
      white-space: pre-wrap;
      word-break: break-word;
    }
    .history-strip {
      margin-top: 10px;
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 6px;
    }
    .history-label {
      font-size: 11px;
      color: #94a3b8;
      margin-right: 4px;
    }
    .history-chip {
      background: #1e293b;
      color: #cbd5e1;
      border: 1px solid #334155;
      border-radius: 999px;
      padding: 3px 10px;
      font-size: 11px;
      display: inline-flex;
      align-items: center;
      gap: 6px;
      cursor: pointer;
    }
    .history-chip.selected {
      border-color: #38bdf8;
      color: #f8fafc;
      background: rgba(56, 189, 248, 0.16);
    }
    .history-chip.failed { border-color: #ef4444; }
    .chip-method {
      font-family: 'JetBrains Mono', monospace;
      font-weight: 700;
      font-size: 10px;
      color: #38bdf8;
    }
    .chip-ms { color: #94a3b8; font-size: 10px; }
    .xray-empty {
      font-size: 13px;
      color: #94a3b8;
      padding: 8px 0;
    }
    .spinner-xs {
      width: 13px;
      height: 13px;
      border: 2px solid rgba(56, 189, 248, 0.3);
      border-top-color: #38bdf8;
      border-radius: 50%;
      animation: spin 0.7s linear infinite;
    }
    @keyframes spin { to { transform: rotate(360deg); } }
    @keyframes pulse { 0%, 100% { opacity: 1; } 50% { opacity: 0.35; } }
  `]
})
export class PipelineXrayComponent {
  readonly xray = inject(PipelineXrayService);
  readonly showInspector = signal(false);

  formatJson(value: unknown): string {
    if (typeof value === 'string') return value;
    try {
      return JSON.stringify(value, null, 2);
    } catch {
      return String(value);
    }
  }
}
