import { CommonModule } from '@angular/common';
import { Component, EventEmitter, Input, Output, computed, inject, signal } from '@angular/core';
import { PipelineXrayService } from '../../core/services/pipeline-xray.service';

@Component({
  selector: 'app-pipeline-xray',
  standalone: true,
  imports: [CommonModule],
  template: `
    @if (open) {
      <div class="drawer-backdrop" (click)="close.emit()"></div>
      <aside class="drawer-panel" role="dialog" aria-label="Raio-X da Arquitetura">
        <div class="drawer-header">
          <div>
            <span class="eyebrow">RAIO-X DA ARQUITETURA (.NET 10)</span>
            <h3>O que aconteceu no backend</h3>
          </div>
          <button type="button" class="icon-close" (click)="close.emit()" aria-label="Fechar">×</button>
        </div>

        @if (xray.selectedTrace(); as trace) {
          <!-- Active call banner -->
          <div class="call-banner" [class.error]="trace.outcome === 'error'">
            <div class="call-row">
              <span class="method" [class.post]="trace.method === 'POST'">{{ trace.method }}</span>
              <code class="route">{{ trace.path }}</code>
            </div>
            <div class="call-meta">
              @if (trace.statusCode) {
                <span class="badge" [class.ok]="trace.outcome === 'success'" [class.err]="trace.outcome === 'error'">
                  HTTP {{ trace.statusCode }}
                </span>
              } @else {
                <span class="badge running">Executando...</span>
              }
              @if (trace.durationMs !== undefined) {
                <span class="duration">{{ trace.durationMs }} ms</span>
              }
            </div>
            <p class="call-explain">
              {{ trace.outcome === 'error' ? trace.errorMessage : trace.explanation }}
            </p>
          </div>

          <!-- Tabs inside drawer -->
          <div class="drawer-tabs">
            <button type="button" [class.active]="activeTab() === 'flow'" (click)="activeTab.set('flow')">
              Fluxo ({{ activeStages().length }} camadas)
            </button>
            <button type="button" [class.active]="activeTab() === 'req'" (click)="activeTab.set('req')">
              Request JSON
            </button>
            <button type="button" [class.active]="activeTab() === 'res'" (click)="activeTab.set('res')">
              Response JSON
            </button>
          </div>

          <div class="drawer-body">
            @if (activeTab() === 'flow') {
              <div class="timeline">
                @for (stage of activeStages(); track stage.id; let idx = $index; let last = $last) {
                  <div class="tl-item" [attr.data-status]="stage.status">
                    <div class="tl-rail">
                      <span class="tl-node">{{ idx + 1 }}</span>
                      @if (!last) {
                        <span class="tl-line"></span>
                      }
                    </div>
                    <div class="tl-card">
                      <div class="tl-head">
                        <strong>{{ stage.title }}</strong>
                        <span class="tl-layer">{{ stage.subtitle }}</span>
                      </div>
                      <div class="tl-desc">{{ stage.detail }}</div>
                    </div>
                  </div>
                }
              </div>

              @if (skippedCount() > 0) {
                <div class="info-note">
                  <strong>Por que LLM Provider e Evaluators não rodaram aqui?</strong>
                  <span>
                    Esta rota apenas leu ou gravou dados no PostgreSQL 17. O provedor de IA (Gemini/Fake) e os Avaliadores só são acionados quando você clica em <strong>Rodar Avaliação</strong> (<code>POST /api/v1/runs</code>).
                  </span>
                </div>
              }
            }

            @if (activeTab() === 'req') {
              <pre class="code-box">{{ formatJson(trace.requestPayload ?? '// Sem body (requisição GET)') }}</pre>
            }

            @if (activeTab() === 'res') {
              <pre class="code-box">{{ formatJson(trace.responsePayload ?? '// Aguardando resposta da API...') }}</pre>
            }
          </div>

          @if (xray.history().length > 1) {
            <div class="drawer-footer">
              <div class="footer-label">Chamadas recentes</div>
              <div class="recent-list">
                @for (item of xray.history(); track item.id) {
                  <button
                    type="button"
                    class="recent-btn"
                    [class.selected]="item.id === trace.id"
                    (click)="xray.selectTrace(item)"
                  >
                    <span class="mini-m" [class.post]="item.method === 'POST'">{{ item.method }}</span>
                    <span class="recent-title">{{ item.actionTitle }}</span>
                    @if (item.durationMs !== undefined) {
                      <span class="recent-ms">{{ item.durationMs }}ms</span>
                    }
                  </button>
                }
              </div>
            </div>
          }
        } @else {
          <div class="drawer-empty">
            Nenhuma requisição registrada ainda. Execute qualquer ação na tela para inspecionar o fluxo.
          </div>
        }
      </aside>
    }
  `,
  styles: [`
    .drawer-backdrop {
      position: fixed;
      inset: 0;
      background: rgba(15, 23, 42, 0.36);
      backdrop-filter: blur(2px);
      z-index: 40;
    }
    .drawer-panel {
      position: fixed;
      top: 0;
      right: 0;
      bottom: 0;
      width: min(480px, 94vw);
      background: #ffffff;
      border-left: 1px solid #e2e8f0;
      box-shadow: -12px 0 36px rgba(15, 23, 42, 0.14);
      z-index: 50;
      display: flex;
      flex-direction: column;
    }
    .drawer-header {
      padding: 18px 20px;
      border-bottom: 1px solid #e2e8f0;
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .eyebrow {
      font-size: 10px;
      font-weight: 700;
      letter-spacing: 0.08em;
      color: #2563eb;
    }
    .drawer-header h3 {
      margin: 2px 0 0;
      font-size: 16px;
      font-weight: 700;
      color: #0f172a;
    }
    .icon-close {
      width: 32px;
      height: 32px;
      border-radius: 8px;
      border: 1px solid #e2e8f0;
      background: #f8fafc;
      color: #475569;
      font-size: 20px;
      line-height: 1;
      cursor: pointer;
    }
    .icon-close:hover { background: #e2e8f0; color: #0f172a; }

    .call-banner {
      margin: 16px 20px 0;
      padding: 12px 14px;
      border-radius: 10px;
      background: #f8fafc;
      border: 1px solid #e2e8f0;
    }
    .call-banner.error {
      background: #fef2f2;
      border-color: #fecaca;
    }
    .call-row {
      display: flex;
      align-items: center;
      gap: 8px;
      margin-bottom: 6px;
    }
    .method {
      font-family: 'JetBrains Mono', monospace;
      font-size: 11px;
      font-weight: 700;
      padding: 2px 7px;
      border-radius: 6px;
      background: #dbeafe;
      color: #1d4ed8;
    }
    .method.post { background: #dcfce7; color: #15803d; }
    .route {
      font-family: 'JetBrains Mono', monospace;
      font-size: 12px;
      color: #0f172a;
      word-break: break-all;
    }
    .call-meta {
      display: flex;
      align-items: center;
      gap: 8px;
      margin-bottom: 8px;
    }
    .badge {
      font-size: 11px;
      font-weight: 700;
      padding: 2px 8px;
      border-radius: 999px;
    }
    .badge.ok { background: #dcfce7; color: #15803d; }
    .badge.err { background: #fee2e2; color: #b91c1c; }
    .badge.running { background: #e0f2fe; color: #0369a1; }
    .duration {
      font-family: 'JetBrains Mono', monospace;
      font-size: 11px;
      color: #64748b;
    }
    .call-explain {
      margin: 0;
      font-size: 12.5px;
      color: #334155;
      line-height: 1.45;
    }

    .drawer-tabs {
      display: flex;
      gap: 4px;
      padding: 12px 20px 0;
      border-bottom: 1px solid #e2e8f0;
    }
    .drawer-tabs button {
      background: transparent;
      border: none;
      border-bottom: 2px solid transparent;
      padding: 8px 12px;
      font-size: 12.5px;
      font-weight: 600;
      color: #64748b;
      cursor: pointer;
    }
    .drawer-tabs button.active {
      color: #2563eb;
      border-bottom-color: #2563eb;
    }

    .drawer-body {
      flex: 1;
      overflow-y: auto;
      padding: 16px 20px;
    }
    .timeline {
      display: flex;
      flex-direction: column;
    }
    .tl-item {
      display: flex;
      gap: 12px;
    }
    .tl-rail {
      display: flex;
      flex-direction: column;
      align-items: center;
      width: 24px;
      flex-shrink: 0;
    }
    .tl-node {
      width: 24px;
      height: 24px;
      border-radius: 50%;
      background: #e2e8f0;
      color: #334155;
      font-size: 11px;
      font-weight: 700;
      display: flex;
      align-items: center;
      justify-content: center;
    }
    .tl-item[data-status="done"] .tl-node { background: #10b981; color: #fff; }
    .tl-item[data-status="active"] .tl-node { background: #2563eb; color: #fff; }
    .tl-item[data-status="error"] .tl-node { background: #ef4444; color: #fff; }
    .tl-line {
      width: 2px;
      flex: 1;
      min-height: 18px;
      background: #e2e8f0;
      margin: 4px 0;
    }
    .tl-item[data-status="done"] .tl-line { background: #a7f3d0; }

    .tl-card {
      flex: 1;
      padding: 10px 12px;
      margin-bottom: 10px;
      border-radius: 10px;
      border: 1px solid #e2e8f0;
      background: #f8fafc;
    }
    .tl-head {
      display: flex;
      justify-content: space-between;
      align-items: baseline;
      gap: 8px;
      margin-bottom: 4px;
    }
    .tl-head strong { font-size: 13px; color: #0f172a; }
    .tl-layer { font-size: 11px; color: #64748b; }
    .tl-desc { font-size: 12px; color: #475569; line-height: 1.4; }

    .info-note {
      margin-top: 8px;
      padding: 11px 13px;
      border-radius: 10px;
      background: #eff6ff;
      border: 1px solid #bfdbfe;
      font-size: 12px;
      color: #1e40af;
      display: flex;
      flex-direction: column;
      gap: 4px;
      line-height: 1.45;
    }
    .info-note code {
      font-family: 'JetBrains Mono', monospace;
      font-size: 11px;
      background: rgba(255, 255, 255, 0.7);
      padding: 1px 4px;
      border-radius: 4px;
    }

    .code-box {
      margin: 0;
      padding: 14px;
      border-radius: 10px;
      background: #0f172a;
      color: #bae6fd;
      font-family: 'JetBrains Mono', monospace;
      font-size: 11.5px;
      overflow: auto;
      white-space: pre-wrap;
      word-break: break-word;
    }

    .drawer-footer {
      border-top: 1px solid #e2e8f0;
      padding: 12px 20px;
      background: #f8fafc;
    }
    .footer-label {
      font-size: 11px;
      font-weight: 700;
      color: #64748b;
      text-transform: uppercase;
      margin-bottom: 8px;
    }
    .recent-list {
      display: flex;
      flex-direction: column;
      gap: 5px;
      max-height: 130px;
      overflow-y: auto;
    }
    .recent-btn {
      display: flex;
      align-items: center;
      gap: 8px;
      padding: 6px 10px;
      border-radius: 8px;
      border: 1px solid #e2e8f0;
      background: #fff;
      font-size: 12px;
      color: #334155;
      cursor: pointer;
      text-align: left;
    }
    .recent-btn.selected {
      border-color: #2563eb;
      background: #eff6ff;
      color: #0f172a;
      font-weight: 600;
    }
    .mini-m {
      font-family: 'JetBrains Mono', monospace;
      font-size: 10px;
      font-weight: 700;
      color: #1d4ed8;
    }
    .mini-m.post { color: #15803d; }
    .recent-title { flex: 1; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .recent-ms { font-family: 'JetBrains Mono', monospace; font-size: 10.5px; color: #64748b; }
    .drawer-empty { padding: 28px 20px; font-size: 13px; color: #64748b; }
  `]
})
export class PipelineXrayComponent {
  @Input() open = false;
  @Output() close = new EventEmitter<void>();

  readonly xray = inject(PipelineXrayService);
  readonly activeTab = signal<'flow' | 'req' | 'res'>('flow');

  readonly activeStages = computed(() =>
    (this.xray.selectedTrace()?.stages ?? []).filter((s) => s.status !== 'skipped')
  );

  readonly skippedCount = computed(() =>
    (this.xray.selectedTrace()?.stages ?? []).filter((s) => s.status === 'skipped').length
  );

  formatJson(value: unknown): string {
    if (typeof value === 'string') return value;
    try {
      return JSON.stringify(value, null, 2);
    } catch {
      return String(value);
    }
  }
}
