import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  viewChild
} from '@angular/core';
import { PipelineXrayService } from '../../core/services/pipeline-xray.service';

@Component({
  selector: 'app-pipeline-xray',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (open()) {
      <div class="drawer-backdrop" (click)="close.emit()"></div>
      <aside
        #drawerPanel
        class="drawer-panel"
        role="dialog"
        aria-modal="true"
        aria-labelledby="xray-drawer-title"
        tabindex="-1"
      >
        <div class="drawer-header">
          <div>
            <span class="eyebrow">RAIO-X DA ARQUITETURA (.NET 10)</span>
            <h2 id="xray-drawer-title">O que aconteceu no backend</h2>
          </div>
          <button type="button" class="icon-close" (click)="close.emit()" aria-label="Fechar Raio-X">×</button>
        </div>

        @if (xray.selectedTrace(); as trace) {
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

          <div class="drawer-tabs" role="tablist" aria-label="Abas de inspeção">
            <button
              type="button"
              role="tab"
              [attr.aria-selected]="activeTab() === 'flow'"
              [class.active]="activeTab() === 'flow'"
              (click)="activeTab.set('flow')"
            >
              Fluxo ({{ activeStages().length }} camadas)
            </button>
            <button
              type="button"
              role="tab"
              [attr.aria-selected]="activeTab() === 'req'"
              [class.active]="activeTab() === 'req'"
              (click)="activeTab.set('req')"
            >
              Request JSON
            </button>
            <button
              type="button"
              role="tab"
              [attr.aria-selected]="activeTab() === 'res'"
              [class.active]="activeTab() === 'res'"
              (click)="activeTab.set('res')"
            >
              Response JSON
            </button>
          </div>

          <div class="drawer-body" role="tabpanel">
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
                    Esta rota apenas leu ou gravou dados no PostgreSQL 17. O provedor de IA (Gemini/Fake) e os Avaliadores só são acionados em <strong>Rodar Avaliação</strong> (<code>POST /api/v1/runs</code>) ou <strong>Red Teaming</strong> (<code>POST /api/v1/security/runs</code>).
                  </span>
                </div>
              }
            }

            @if (activeTab() === 'req') {
              <pre class="code-box">{{ formattedRequest() }}</pre>
            }

            @if (activeTab() === 'res') {
              <pre class="code-box">{{ formattedResponse() }}</pre>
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
      color: #1d4ed8;
    }
    .drawer-header h2 {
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
      color: #334155;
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
      color: #475569;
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
      color: #475569;
      cursor: pointer;
    }
    .drawer-tabs button.active {
      color: #1d4ed8;
      border-bottom-color: #1d4ed8;
    }

    .drawer-body {
      flex: 1;
      overflow-y: auto;
      padding: 16px 20px;
    }
    .timeline { display: flex; flex-direction: column; }
    .tl-item { display: flex; gap: 12px; }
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
    .tl-item[data-status="done"] .tl-node { background: #047857; color: #fff; }
    .tl-item[data-status="active"] .tl-node { background: #2563eb; color: #fff; }
    .tl-item[data-status="error"] .tl-node { background: #dc2626; color: #fff; }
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
    .tl-layer { font-size: 11px; color: #475569; }
    .tl-desc { font-size: 12px; color: #334155; line-height: 1.4; }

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
      color: #475569;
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
    .recent-ms { font-family: 'JetBrains Mono', monospace; font-size: 10.5px; color: #475569; }
    .drawer-empty { padding: 28px 20px; font-size: 13px; color: #475569; }
  `]
})
export class PipelineXrayComponent {
  readonly open = input<boolean>(false);
  readonly close = output<void>();

  readonly xray = inject(PipelineXrayService);
  readonly activeTab = signal<'flow' | 'req' | 'res'>('flow');

  private readonly drawerPanel = viewChild<ElementRef<HTMLElement>>('drawerPanel');
  private previouslyFocused: HTMLElement | null = null;

  readonly activeStages = computed(() =>
    (this.xray.selectedTrace()?.stages ?? []).filter((s) => s.status !== 'skipped')
  );

  readonly skippedCount = computed(() =>
    (this.xray.selectedTrace()?.stages ?? []).filter((s) => s.status === 'skipped').length
  );

  readonly formattedRequest = computed(() =>
    this.formatJson(this.xray.selectedTrace()?.requestPayload ?? '// Sem body (requisição GET)')
  );

  readonly formattedResponse = computed(() =>
    this.formatJson(this.xray.selectedTrace()?.responsePayload ?? '// Aguardando resposta da API...')
  );

  constructor() {
    effect(() => {
      if (this.open()) {
        this.previouslyFocused =
          typeof document !== 'undefined' && document.activeElement instanceof HTMLElement
            ? document.activeElement
            : null;
        queueMicrotask(() => this.drawerPanel()?.nativeElement.focus());
      } else if (this.previouslyFocused) {
        this.previouslyFocused.focus();
        this.previouslyFocused = null;
      }
    });
  }

  @HostListener('document:keydown.escape')
  onEscapeKey(): void {
    if (this.open()) {
      this.close.emit();
    }
  }

  private formatJson(value: unknown): string {
    if (typeof value === 'string') return value;
    try {
      return JSON.stringify(value, null, 2);
    } catch {
      return String(value);
    }
  }
}
