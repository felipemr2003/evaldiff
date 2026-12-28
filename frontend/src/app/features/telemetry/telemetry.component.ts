import { ChangeDetectionStrategy, Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { TelemetrySummaryDto } from '../../core/models/evaldiff.models';
import { EvalDiffApiService, extractApiErrorMessage } from '../../core/services/evaldiff-api.service';

@Component({
  selector: 'app-telemetry',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="tel-toolbar">
      <div class="tel-title-meta">
        <span class="otel-badge">OpenTelemetry GenAI · gen_ai.*</span>
        @if (summary(); as s) {
          <span class="mono muted">{{ s.genAi.sourceName }} v{{ s.genAi.version }}</span>
        }
      </div>

      <div class="tel-actions">
        <label class="auto-toggle">
          <input
            type="checkbox"
            [checked]="autoRefresh()"
            (change)="toggleAutoRefresh()"
          />
          <span>Auto-atualizar (3s)</span>
        </label>
        <button type="button" class="btn-ghost" [disabled]="isLoading()" (click)="loadTelemetry()">
          <span aria-hidden="true">↻</span>
          <span>{{ isLoading() ? 'Atualizando...' : 'Atualizar' }}</span>
        </button>
      </div>
    </div>

    @if (errorMessage()) {
      <div class="alert-error" role="alert">
        <span>{{ errorMessage() }}</span>
        <button type="button" aria-label="Dispensar erro" (click)="errorMessage.set(null)">×</button>
      </div>
    }

    @if (isLoading() && !summary()) {
      <div class="empty-card loading-inline" role="status" aria-live="polite">
        <span class="spinner dark" aria-hidden="true"></span>
        <span>Carregando telemetria OpenTelemetry GenAI, fila de workers e Token-Buckets...</span>
      </div>
    } @else if (summary(); as s) {
      <!-- Section 1: Background Worker & Queue -->
      <section class="tel-card" aria-labelledby="worker-heading">
        <div class="tel-card-head">
          <h2 id="worker-heading">Background Worker &amp; Fila Assíncrona (IEvalJobQueue)</h2>
          <span
            class="pill"
            [class.running]="s.worker.activeJobs > 0"
            [class.pass]="s.worker.activeJobs === 0 && !s.worker.isDurableQueue"
          >
            {{ s.worker.isDurableQueue ? 'Broker Durável' : 'Channel In-Process (Pluggable)' }} · Modo {{ s.worker.executionMode }}
          </span>
        </div>

        <div class="tel-kpis">
          <div class="tkpi">
            <span class="tkpi-label">Fila (Depth / Cap)</span>
            <strong>{{ s.worker.queueDepth }} / {{ s.worker.queueCapacity }}</strong>
            <small>Total enfileirados: {{ s.worker.totalEnqueuedJobs }}</small>
          </div>
          <div class="tkpi">
            <span class="tkpi-label">Workers Ativos</span>
            <strong [class.ok]="s.worker.activeJobs > 0">{{ s.worker.activeJobs }} / {{ s.worker.maxConcurrentRuns }}</strong>
            <small>Concorrência de runs</small>
          </div>
          <div class="tkpi">
            <span class="tkpi-label">Concluídos / Falhos</span>
            <strong><span class="ok">{{ s.worker.totalCompletedJobs }}</span> / <span class="bad">{{ s.worker.totalFailedJobs }}</span></strong>
            <small>Cancelados: {{ s.worker.totalCancelledJobs }}</small>
          </div>
          <div class="tkpi">
            <span class="tkpi-label">GenAI Spans · Custo</span>
            <strong>{{ s.genAi.totals.totalRequests }} reqs</strong>
            <small class="mono">{{ '$' + s.genAi.totals.totalCostUsd.toFixed(6) }} · média {{ formatMs(s.genAi.totals.averageDurationMs) }}ms</small>
          </div>
        </div>
      </section>

      <!-- Section 2: Dual Token-Bucket Rate Limiters (RPM + TPM) -->
      <section class="tel-card" aria-labelledby="ratelimit-heading">
        <div class="tel-card-head">
          <h2 id="ratelimit-heading">Dual Token-Bucket Rate Limiter (RPM + TPM por Provedor)</h2>
          <span class="muted">Proteção proativa contra HTTP 429 + reconciliação de tokens reais</span>
        </div>

        <div class="rl-grid">
          @for (rl of s.rateLimits; track rl.provider) {
            <article class="rl-item" [class.disabled]="!rl.enabled">
              <div class="rl-head">
                <strong>{{ rl.provider }}</strong>
                <span class="pill" [class.pass]="rl.enabled" [class.running]="!rl.enabled">
                  {{ rl.enabled ? 'Ativo' : 'Ilimitado' }}
                </span>
              </div>

              @if (rl.enabled) {
                <div class="rl-meter">
                  <div class="rl-meter-label">
                    <span>RPM Disponível</span>
                    <span class="mono">{{ rl.availableRpmTokens }} / {{ rl.requestsPerMinute }}</span>
                  </div>
                  <div
                    class="bar-track"
                    role="progressbar"
                    [attr.aria-valuenow]="percent(rl.availableRpmTokens, rl.requestsPerMinute)"
                    [attr.aria-valuetext]="rl.availableRpmTokens + ' de ' + rl.requestsPerMinute + ' RPM (' + percent(rl.availableRpmTokens, rl.requestsPerMinute) + '%)'"
                    aria-valuemin="0"
                    aria-valuemax="100"
                    [attr.aria-label]="'RPM disponível ' + rl.provider"
                  >
                    <div class="bar-fill" [style.width.%]="percent(rl.availableRpmTokens, rl.requestsPerMinute)"></div>
                  </div>
                </div>

                <div class="rl-meter">
                  <div class="rl-meter-label">
                    <span>TPM Disponível</span>
                    <span class="mono">{{ rl.availableTpmTokens }} / {{ rl.tokensPerMinute }}</span>
                  </div>
                  <div
                    class="bar-track"
                    role="progressbar"
                    [attr.aria-valuenow]="percent(rl.availableTpmTokens, rl.tokensPerMinute)"
                    [attr.aria-valuetext]="rl.availableTpmTokens + ' de ' + rl.tokensPerMinute + ' TPM (' + percent(rl.availableTpmTokens, rl.tokensPerMinute) + '%)'"
                    aria-valuemin="0"
                    aria-valuemax="100"
                    [attr.aria-label]="'TPM disponível ' + rl.provider"
                  >
                    <div class="bar-fill tpm" [style.width.%]="percent(rl.availableTpmTokens, rl.tokensPerMinute)"></div>
                  </div>
                </div>
              } @else {
                <div class="rl-unlimited">Sem throttling ativo (RPM/TPM ilimitados para testes locais/$0).</div>
              }

              <div class="rl-foot mono">
                Reqs: {{ rl.totalRequests }} · Throttled: {{ rl.throttledRequests }} · Wait: {{ formatMs(rl.totalWaitMs) }}ms
              </div>
            </article>
          }
        </div>
      </section>

      <!-- Section 3: OpenTelemetry GenAI Spans Ring Buffer -->
      <section class="tel-card" aria-labelledby="spans-heading">
        <div class="tel-card-head">
          <h2 id="spans-heading">OpenTelemetry GenAI Spans Recentes ({{ s.genAi.recentSpans.length }} / 50)</h2>
          <span class="muted">Zero PII / prompts nos spans · Tokens: {{ totalTokensLabel() }} · Espera RL: {{ formatMs(s.genAi.totals.totalRateLimitWaitMs) }}ms</span>
        </div>

        @if (s.genAi.recentSpans.length > 0) {
          <div class="table-scroll" tabindex="0" role="region" aria-label="Tabela de spans OpenTelemetry GenAI">
            <table class="spans-table">
              <caption class="sr-only">Spans OpenTelemetry GenAI recentes capturados em memória</caption>
              <thead>
                <tr>
                  <th scope="col">Hora</th>
                  <th scope="col">Trace</th>
                  <th scope="col">gen_ai.system</th>
                  <th scope="col">gen_ai.request.model</th>
                  <th scope="col">Tokens (in/out)</th>
                  <th scope="col">Custo</th>
                  <th scope="col">Wait RL</th>
                  <th scope="col">Duração</th>
                  <th scope="col">Status</th>
                </tr>
              </thead>
              <tbody>
                @for (sp of s.genAi.recentSpans; track sp.spanId) {
                  <tr>
                    <td class="mono">{{ formatTime(sp.timestampUtc) }}</td>
                    <td class="mono muted">{{ sp.traceId.slice(0, 8) }}</td>
                    <td><code>{{ sp.genAiSystem }}</code></td>
                    <td><code>{{ sp.model }}</code></td>
                    <td class="mono">{{ sp.inputTokens }} / {{ sp.outputTokens }}</td>
                    <td class="mono">{{ '$' + sp.costUsd.toFixed(6) }}</td>
                    <td class="mono">{{ formatMs(sp.rateLimitWaitMs) }}ms</td>
                    <td class="mono">{{ formatMs(sp.durationMs) }}ms</td>
                    <td>
                      <span
                        class="pill"
                        [class.pass]="sp.status === 'Ok'"
                        [class.flaky]="sp.status === 'Blocked'"
                        [class.fail]="sp.status === 'Error'"
                      >
                        {{ sp.status === 'Error' && sp.errorType ? sp.errorType : sp.status }}
                      </span>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <div class="empty-inline">
            Nenhum span GenAI capturado ainda nesta sessão. Rode uma Avaliação, Red Team ou Calibração para ver os spans <code>gen_ai.*</code> aparecerem ao vivo!
          </div>
        }
      </section>
    } @else {
      <div class="empty-hero">
        <h2>Não foi possível carregar a telemetria</h2>
        <p>Verifique se a API .NET 10 está online e tente atualizar novamente.</p>
        <button type="button" class="btn-primary" (click)="loadTelemetry()">Tentar novamente</button>
      </div>
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 18px; min-width: 0; }
    .tel-toolbar { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 12px; }
    .tel-title-meta { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; }
    .otel-badge { font-family: 'JetBrains Mono', monospace; font-size: 11px; font-weight: 700; padding: 4px 9px; border-radius: 999px; background: #e0f2fe; color: #0369a1; border: 1px solid #bae6fd; }
    .tel-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; }
    .auto-toggle { display: inline-flex; align-items: center; gap: 6px; min-height: 36px; padding: 4px 2px; font-size: 12.5px; font-weight: 600; color: #334155; cursor: pointer; }
    .tel-card { background: #fff; border: 1px solid #e2e8f0; border-radius: 14px; padding: 16px 18px; display: flex; flex-direction: column; gap: 14px; min-width: 0; }
    .tel-card-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; }
    .tel-card-head h2 { margin: 0; font-size: 14.5px; font-weight: 700; color: #0f172a; }
    .muted { color: #475569; font-size: 12px; }
    .ok { color: #047857; }
    .bad { color: #b91c1c; }

    .tel-kpis { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; }
    .tkpi { background: #f8fafc; border: 1px solid #e2e8f0; border-radius: 10px; padding: 12px 14px; display: flex; flex-direction: column; gap: 3px; min-width: 0; }
    .tkpi-label { font-size: 10.5px; font-weight: 700; color: #475569; text-transform: uppercase; }
    .tkpi strong { font-size: 18px; color: #0f172a; }
    .tkpi small { font-size: 11.5px; color: #475569; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

    .rl-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 12px; }
    .rl-item { background: #f8fafc; border: 1px solid #cbd5e1; border-radius: 10px; padding: 12px 14px; display: flex; flex-direction: column; gap: 9px; min-width: 0; }
    .rl-item.disabled { border-style: dashed; background: #f8fafc; }
    .rl-head { display: flex; justify-content: space-between; align-items: center; font-size: 13px; color: #0f172a; }
    .rl-meter { display: flex; flex-direction: column; gap: 4px; }
    .rl-meter-label { display: flex; justify-content: space-between; font-size: 11.5px; color: #334155; }
    .rl-unlimited { font-size: 12px; color: #334155; padding: 4px 0; }
    .bar-track { height: 7px; background: #e2e8f0; border-radius: 999px; overflow: hidden; }
    .bar-fill { height: 100%; background: #2563eb; border-radius: 999px; transition: width 0.25s ease; }
    .bar-fill.tpm { background: #0f766e; }
    .rl-foot { font-size: 11px; color: #334155; }

    .table-scroll { overflow-x: auto; -webkit-overflow-scrolling: touch; }
    .spans-table { width: 100%; min-width: 720px; border-collapse: collapse; font-size: 12px; }
    .spans-table th { text-align: left; padding: 8px 10px; font-size: 10.5px; text-transform: uppercase; color: #475569; border-bottom: 1px solid #e2e8f0; background: #f8fafc; }
    .spans-table td { padding: 8px 10px; border-bottom: 1px solid #f1f5f9; color: #0f172a; }
    .spans-table code { font-family: 'JetBrains Mono', monospace; font-size: 11px; background: #f1f5f9; padding: 2px 5px; border-radius: 4px; }
    .empty-inline { font-size: 13px; color: #475569; padding: 14px; text-align: center; background: #f8fafc; border-radius: 10px; }
    .loading-inline { display: flex; align-items: center; justify-content: center; gap: 10px; }

    @media (max-width: 1080px) {
      .tel-kpis { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .rl-grid { grid-template-columns: 1fr; }
    }

    @media (max-width: 560px) {
      .tel-kpis { grid-template-columns: 1fr; }
      .tkpi small { white-space: normal; }
      .tel-card { padding: 14px; }
    }
  `]
})
export class TelemetryComponent implements OnInit, OnDestroy {
  private readonly api = inject(EvalDiffApiService);
  private pollTimer: ReturnType<typeof setTimeout> | null = null;
  private isDestroyed = false;
  private activeManualLoads = 0;
  private reqSeq = 0;

  readonly summary = signal<TelemetrySummaryDto | null>(null);
  readonly isLoading = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly autoRefresh = signal(false);

  readonly totalTokensLabel = computed(() => {
    const totals = this.summary()?.genAi.totals;
    if (!totals) return '0';
    return `${totals.totalInputTokens} in / ${totals.totalOutputTokens} out`;
  });

  async ngOnInit(): Promise<void> {
    await this.loadTelemetry();
  }

  ngOnDestroy(): void {
    this.isDestroyed = true;
    this.reqSeq++;
    this.stopAutoRefresh();
  }

  toggleAutoRefresh(): void {
    const next = !this.autoRefresh();
    this.autoRefresh.set(next);
    this.stopAutoRefresh();
    if (next) {
      this.scheduleNextPoll();
    }
  }

  async loadTelemetry(silent = false): Promise<void> {
    if (this.isDestroyed) return;
    if (silent && this.activeManualLoads > 0) {
      this.scheduleNextPoll();
      return;
    }

    const seq = ++this.reqSeq;
    if (!silent) {
      this.activeManualLoads++;
      this.isLoading.set(true);
    }

    try {
      const data = await this.api.getTelemetrySummary();
      if (this.isDestroyed || seq !== this.reqSeq) return;
      this.summary.set(data);
      this.errorMessage.set(null);
    } catch (err) {
      if (this.isDestroyed || seq !== this.reqSeq) return;
      if (!silent) {
        this.errorMessage.set(extractApiErrorMessage(err, 'Erro ao carregar telemetria OpenTelemetry GenAI.'));
      }
    } finally {
      if (!silent) {
        this.activeManualLoads = Math.max(0, this.activeManualLoads - 1);
        if (this.activeManualLoads === 0 && !this.isDestroyed) {
          this.isLoading.set(false);
        }
      }
      if (this.autoRefresh() && !this.isDestroyed) {
        this.scheduleNextPoll();
      }
    }
  }

  percent(available: number, capacity: number): number {
    if (capacity <= 0) return 0;
    return Math.round(Math.min(100, Math.max(0, (available / capacity) * 100)));
  }

  formatMs(value: number): string {
    return Number.isFinite(value) ? String(Math.round(value)) : '0';
  }

  formatTime(iso: string): string {
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return '—';
    return new Intl.DateTimeFormat('pt-BR', {
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit'
    }).format(d);
  }

  private scheduleNextPoll(): void {
    if (!this.autoRefresh() || this.isDestroyed) return;
    this.stopAutoRefresh();
    this.pollTimer = setTimeout(() => void this.loadTelemetry(true), 3000);
  }

  private stopAutoRefresh(): void {
    if (this.pollTimer !== null) {
      clearTimeout(this.pollTimer);
      this.pollTimer = null;
    }
  }
}
