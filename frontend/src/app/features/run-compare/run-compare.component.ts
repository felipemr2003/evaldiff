import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CaseDiffDto,
  EvalRunSummaryDto,
  NormalizedEvalVerdict,
  RunComparisonDto,
  parseNormalizedVerdicts
} from '../../core/models/evaldiff.models';
import { EvalDiffApiService, extractApiErrorMessage } from '../../core/services/evaldiff-api.service';

type DiffFilter = 'all' | 'regressions' | 'improvements';

interface CaseDiffViewModel {
  raw: CaseDiffDto;
  baselineVerdicts: NormalizedEvalVerdict[];
  candidateVerdicts: NormalizedEvalVerdict[];
  baselinePreview: string;
  candidatePreview: string;
}

@Component({
  selector: 'app-run-compare',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  template: `
    @if (runs().length < 2) {
      <div class="empty-hero">
        <h2>Execute pelo menos 2 avaliações para comparar A/B</h2>
        <p>
          O comparador <strong>EvalDiff</strong> coloca uma execução <em>Baseline (ex: v1.0.0)</em> lado a lado com
          uma <em>Candidate (ex: v1.1.0)</em> de <strong>{{ datasetName() }}</strong> para detectar regressões
          (<code>PASS → FAIL</code>) e avaliar o Release Gate.
        </p>
        <button type="button" class="btn-primary" (click)="goToEvaluate.emit()">
          Ir para Avaliar →
        </button>
      </div>
    } @else {
      <section class="compare-panel">
        <form class="compare-form" (ngSubmit)="runComparison()">
          <div class="compare-grid">
            <label class="field">
              <span>Baseline (Referência)</span>
              <select
                name="baselineId"
                [ngModel]="baselineId()"
                (ngModelChange)="baselineId.set($event)"
              >
                @for (r of runs(); track r.id) {
                  <option [value]="r.id">
                    {{ r.promptVersion }} · {{ r.modelName }} ({{ formatPercent(r.passRate) }} · {{ formatTimestamp(r.createdAt) }})
                  </option>
                }
              </select>
            </label>

            <label class="field">
              <span>Candidate (Nova versão)</span>
              <select
                name="candidateId"
                [ngModel]="candidateId()"
                (ngModelChange)="candidateId.set($event)"
              >
                @for (r of runs(); track r.id) {
                  <option [value]="r.id">
                    {{ r.promptVersion }} · {{ r.modelName }} ({{ formatPercent(r.passRate) }} · {{ formatTimestamp(r.createdAt) }})
                  </option>
                }
              </select>
            </label>

            <label class="field">
              <span>Queda máx. (%)</span>
              <input
                type="number"
                name="maxDropPct"
                min="0"
                max="100"
                step="1"
                [ngModel]="maxPassRateDropPct()"
                (ngModelChange)="onMaxDropChange($event)"
              />
            </label>

            <label class="field">
              <span>Regressões máx.</span>
              <input
                type="number"
                name="maxRegressions"
                min="0"
                max="100"
                step="1"
                [ngModel]="maxRegressions()"
                (ngModelChange)="onMaxRegressionsChange($event)"
              />
            </label>
          </div>

          <div class="compare-actions">
            @if (sameRunSelected()) {
              <span class="warn-inline" role="status" aria-live="polite">
                Selecione duas execuções diferentes para comparar.
              </span>
            } @else {
              <span class="hint-inline">
                Release Gate bloqueia automaticamente se houver mais de {{ effectiveMaxRegressions() }} regressão(ões) ou queda acima de {{ effectiveMaxDropPct() }}%.
              </span>
            }

            <button
              type="submit"
              class="btn-primary btn-run"
              [disabled]="isComparing() || sameRunSelected() || !baselineId() || !candidateId()"
            >
              @if (isComparing()) {
                <span class="spinner" aria-hidden="true"></span>
                <span>Comparando...</span>
              } @else {
                <span aria-hidden="true">⇄</span>
                <span>Comparar A/B</span>
              }
            </button>
          </div>
        </form>
      </section>

      @if (errorMessage()) {
        <div class="alert-error" role="alert">
          <span>{{ errorMessage() }}</span>
          <button type="button" aria-label="Dispensar erro" (click)="errorMessage.set(null)">×</button>
        </div>
      }

      @if (comparison(); as diff) {
        @if (isResultStale()) {
          <div class="stale-notice" role="status" aria-live="polite">
            Parâmetros alterados — clique em <strong>⇄ Comparar A/B</strong> para recalcular o resultado abaixo.
          </div>
        }

        <!-- Release Gate Banner -->
        <section
          class="gate-banner"
          [class.passed]="diff.gate.passed"
          [class.blocked]="!diff.gate.passed"
          role="status"
          aria-live="polite"
        >
          <div class="gate-head">
            <span class="gate-badge">{{ diff.gate.passed ? 'RELEASE GATE APROVADO' : 'RELEASE GATE BLOQUEADO' }}</span>
            <span class="gate-pair">
              <code>{{ diff.baseline.promptVersion }}</code> → <code>{{ diff.candidate.promptVersion }}</code>
            </span>
          </div>
          @if (diff.gate.passed) {
            <p class="gate-msg">
              Nenhuma violação detectada. A versão candidata atendeu aos critérios de qualidade e regressão configurados.
            </p>
          } @else {
            <ul class="gate-violations">
              @for (v of diff.gate.violations; track $index) {
                <li>{{ v }}</li>
              }
            </ul>
          }
        </section>

        <!-- Delta KPI Cards -->
        <section class="delta-kpis" aria-label="Deltas da comparação A/B">
          <div class="dkpi">
            <span class="dkpi-label">Pass Rate (Δ)</span>
            <strong
              class="dkpi-val"
              [class.pos]="diff.passRateDelta > 0"
              [class.neg]="diff.passRateDelta < 0"
            >
              {{ formatSignedPercent(diff.passRateDelta) }}
            </strong>
            <span class="dkpi-sub">
              {{ formatPercent(diff.baseline.passRate) }} → {{ formatPercent(diff.candidate.passRate) }}
            </span>
          </div>

          <div class="dkpi">
            <span class="dkpi-label">Latência p95 (Δ)</span>
            <strong
              class="dkpi-val"
              [class.pos]="diff.p95LatencyDeltaMs < 0"
              [class.neg]="diff.p95LatencyDeltaMs > 0"
            >
              {{ diff.p95LatencyDeltaMs >= 0 ? '+' : '' }}{{ diff.p95LatencyDeltaMs }} ms
            </strong>
            <span class="dkpi-sub">
              {{ diff.baseline.p95LatencyMs }}ms → {{ diff.candidate.p95LatencyMs }}ms
            </span>
          </div>

          <div class="dkpi">
            <span class="dkpi-label">Custo / 1.000 reqs</span>
            <strong class="dkpi-val mono">
              {{ '$' + diff.candidateProjectedCostPer1kUsd.toFixed(4) }}
            </strong>
            <span class="dkpi-sub mono">
              Baseline: {{ '$' + diff.baselineProjectedCostPer1kUsd.toFixed(4) }}
            </span>
          </div>

          <div class="dkpi">
            <span class="dkpi-label">Mudanças por Caso</span>
            <strong class="dkpi-val">
              <span class="neg">{{ diff.regressionsCount }} reg</span>
              <span class="sep" aria-hidden="true">·</span>
              <span class="pos">{{ diff.improvementsCount }} melh</span>
            </strong>
            <span class="dkpi-sub">{{ diff.totalCasesCompared }} caso(s) comparado(s)</span>
          </div>
        </section>

        <!-- Semantic Filter Buttons -->
        <div class="diff-toolbar">
          <div class="filter-pills" role="group" aria-label="Filtrar casos comparados">
            <button
              type="button"
              [attr.aria-pressed]="activeFilter() === 'all'"
              [class.active]="activeFilter() === 'all'"
              (click)="activeFilter.set('all')"
            >
              Todos ({{ diff.allCases.length }})
            </button>
            <button
              type="button"
              [attr.aria-pressed]="activeFilter() === 'regressions'"
              [class.active]="activeFilter() === 'regressions'"
              (click)="activeFilter.set('regressions')"
            >
              Regressões ({{ diff.regressionsCount }})
            </button>
            <button
              type="button"
              [attr.aria-pressed]="activeFilter() === 'improvements'"
              [class.active]="activeFilter() === 'improvements'"
              (click)="activeFilter.set('improvements')"
            >
              Melhorias ({{ diff.improvementsCount }})
            </button>
          </div>
        </div>

        <!-- Case Diff Cards -->
        <div class="diff-list">
          @for (item of filteredCases(); track item.raw.testCaseId) {
            <article
              class="diff-card"
              [class.regression]="item.raw.status === 'Regression'"
              [class.improvement]="item.raw.status === 'Improvement'"
            >
              <div class="diff-card-head">
                <span class="status-tag" [attr.data-status]="item.raw.status">
                  {{ formatStatusLabel(item.raw.status) }}
                </span>
                <strong class="diff-question">{{ item.raw.input }}</strong>
                <button
                  type="button"
                  class="link-btn-muted"
                  [attr.aria-expanded]="isExpanded(item.raw.testCaseId)"
                  [attr.aria-controls]="'diff-side-' + item.raw.testCaseId"
                  (click)="toggleExpand(item.raw.testCaseId)"
                >
                  {{ isExpanded(item.raw.testCaseId) ? 'Ocultar lado a lado' : 'Comparar saídas' }}
                </button>
              </div>

              <div class="diff-summary-row">
                <div class="side-pill">
                  <span class="side-label">Baseline:</span>
                  <span class="pill" [class.pass]="item.raw.baselinePassed === true" [class.fail]="item.raw.baselinePassed === false">
                    {{ item.raw.baselinePassed === true ? 'PASS' : item.raw.baselinePassed === false ? 'FAIL' : 'N/A' }}
                  </span>
                  @if (item.raw.baselineLatencyMs !== null && item.raw.baselineLatencyMs !== undefined) {
                    <span class="mono muted">{{ item.raw.baselineLatencyMs }}ms</span>
                  }
                </div>

                <span class="arrow" aria-hidden="true">→</span>

                <div class="side-pill">
                  <span class="side-label">Candidate:</span>
                  <span class="pill" [class.pass]="item.raw.candidatePassed === true" [class.fail]="item.raw.candidatePassed === false">
                    {{ item.raw.candidatePassed === true ? 'PASS' : item.raw.candidatePassed === false ? 'FAIL' : 'N/A' }}
                  </span>
                  @if (item.raw.candidateLatencyMs !== null && item.raw.candidateLatencyMs !== undefined) {
                    <span class="mono muted">{{ item.raw.candidateLatencyMs }}ms</span>
                  }
                </div>
              </div>

              @if (isExpanded(item.raw.testCaseId)) {
                <div class="side-by-side" [id]="'diff-side-' + item.raw.testCaseId">
                  <div class="side-box">
                    <div class="side-box-title">Baseline ({{ diff.baseline.promptVersion }})</div>
                    <p class="side-text">{{ item.baselinePreview }}</p>
                    <div class="side-verdicts">
                      @for (v of item.baselineVerdicts; track $index + '-' + v.evaluatorName) {
                        <div class="sv-row" [class.pass]="v.passed" [class.fail]="!v.passed">
                          <strong>{{ v.evaluatorName }}:</strong> {{ v.reason }}
                        </div>
                      }
                    </div>
                  </div>

                  <div class="side-box">
                    <div class="side-box-title">Candidate ({{ diff.candidate.promptVersion }})</div>
                    <p class="side-text">{{ item.candidatePreview }}</p>
                    <div class="side-verdicts">
                      @for (v of item.candidateVerdicts; track $index + '-' + v.evaluatorName) {
                        <div class="sv-row" [class.pass]="v.passed" [class.fail]="!v.passed">
                          <strong>{{ v.evaluatorName }}:</strong> {{ v.reason }}
                        </div>
                      }
                    </div>
                  </div>
                </div>
              }
            </article>
          } @empty {
            <div class="empty-card">Nenhum caso neste filtro.</div>
          }
        </div>
      }
    }
  `,
  styles: [`
    :host {
      display: flex;
      flex-direction: column;
      gap: 20px;
    }
    .compare-panel {
      background: #fff;
      border: 1px solid #e2e8f0;
      border-radius: 14px;
      padding: 18px 20px;
    }
    .compare-form { display: flex; flex-direction: column; gap: 14px; }
    .compare-grid {
      display: grid;
      grid-template-columns: 1fr 1fr 130px 130px;
      gap: 12px;
    }
    .compare-grid > .field { min-width: 0; }
    .compare-actions {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      align-items: center;
      gap: 12px;
    }
    .hint-inline { font-size: 12.5px; color: #475569; }
    .warn-inline { font-size: 12.5px; font-weight: 600; color: #b91c1c; }

    .stale-notice {
      background: #fffbeb;
      border: 1px solid #fde68a;
      color: #92400e;
      border-radius: 10px;
      padding: 9px 14px;
      font-size: 12.5px;
    }

    .gate-banner {
      border-radius: 12px;
      padding: 14px 18px;
      border: 1px solid #e2e8f0;
    }
    .gate-banner.passed { background: #ecfdf5; border-color: #a7f3d0; color: #065f46; }
    .gate-banner.blocked { background: #fef2f2; border-color: #fecaca; color: #991b1b; }
    .gate-head {
      display: flex;
      flex-wrap: wrap;
      justify-content: space-between;
      align-items: center;
      gap: 8px;
      margin-bottom: 6px;
    }
    .gate-badge { font-size: 12px; font-weight: 800; letter-spacing: 0.04em; }
    .gate-pair { font-size: 12px; font-weight: 600; }
    .gate-pair code { font-family: 'JetBrains Mono', monospace; }
    .gate-msg { margin: 0; font-size: 13px; }
    .gate-violations { margin: 4px 0 0; padding-left: 18px; font-size: 13px; line-height: 1.5; }

    .delta-kpis {
      display: grid;
      grid-template-columns: repeat(4, 1fr);
      gap: 12px;
    }
    .dkpi {
      background: #fff;
      border: 1px solid #e2e8f0;
      border-radius: 12px;
      padding: 14px 16px;
      display: flex;
      flex-direction: column;
      gap: 4px;
      min-width: 0;
    }
    .dkpi-label { font-size: 11px; font-weight: 600; color: #475569; text-transform: uppercase; }
    .dkpi-val { font-size: 20px; font-weight: 700; color: #0f172a; }
    .dkpi-sub { font-size: 11.5px; color: #475569; }
    .pos { color: #047857; }
    .neg { color: #b91c1c; }
    .sep { margin: 0 6px; color: #64748b; }

    .diff-toolbar { display: flex; justify-content: space-between; align-items: center; }
    .filter-pills { display: flex; flex-wrap: wrap; gap: 6px; }
    .filter-pills button {
      padding: 6px 12px;
      border-radius: 999px;
      border: 1px solid #cbd5e1;
      background: #fff;
      color: #334155;
      font-size: 12px;
      font-weight: 600;
      cursor: pointer;
    }
    .filter-pills button.active { background: #0f172a; color: #fff; border-color: #0f172a; }

    .diff-list { display: flex; flex-direction: column; gap: 10px; }
    .diff-card {
      background: #fff;
      border: 1px solid #e2e8f0;
      border-left: 3px solid #94a3b8;
      border-radius: 12px;
      padding: 14px 16px;
    }
    .diff-card.regression { border-left-color: #dc2626; background: #fffafa; }
    .diff-card.improvement { border-left-color: #047857; background: #f8fffb; }
    .diff-card-head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 8px;
      margin-bottom: 8px;
    }
    .diff-question { flex: 1; font-size: 14px; color: #0f172a; min-width: 180px; }

    .status-tag {
      font-size: 10.5px;
      font-weight: 800;
      padding: 3px 8px;
      border-radius: 6px;
      background: #f1f5f9;
      color: #334155;
    }
    .status-tag[data-status="Regression"] { background: #fee2e2; color: #991b1b; }
    .status-tag[data-status="Improvement"] { background: #dcfce7; color: #166534; }
    .status-tag[data-status="UnchangedPass"] { background: #ecfdf5; color: #065f46; }
    .status-tag[data-status="UnchangedFail"] { background: #fef3c7; color: #92400e; }

    .diff-summary-row {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 10px;
      font-size: 12.5px;
    }
    .side-pill { display: inline-flex; align-items: center; gap: 6px; }
    .side-label { color: #475569; font-weight: 600; }
    .muted { color: #475569; }
    .arrow { color: #475569; font-weight: 700; }

    .side-by-side {
      display: grid;
      grid-template-columns: 1fr 1fr;
      gap: 12px;
      margin-top: 12px;
      padding-top: 12px;
      border-top: 1px solid #e2e8f0;
    }
    .side-box {
      background: #f8fafc;
      border: 1px solid #e2e8f0;
      border-radius: 10px;
      padding: 10px 12px;
      display: flex;
      flex-direction: column;
      gap: 8px;
      min-width: 0;
    }
    .side-box-title { font-size: 11px; font-weight: 700; text-transform: uppercase; color: #475569; }
    .side-text {
      margin: 0;
      font-size: 13px;
      color: #0f172a;
      line-height: 1.45;
      white-space: pre-wrap;
      overflow-wrap: anywhere;
    }
    .side-verdicts { display: flex; flex-direction: column; gap: 5px; }
    .sv-row { font-size: 11.5px; padding: 5px 8px; border-radius: 6px; overflow-wrap: anywhere; }
    .sv-row.pass { background: #ecfdf5; color: #065f46; }
    .sv-row.fail { background: #fef2f2; color: #991b1b; }

    @media (max-width: 1080px) {
      .compare-grid { grid-template-columns: 1fr 1fr; }
    }

    @media (max-width: 860px) {
      .compare-grid { grid-template-columns: 1fr; }
      .delta-kpis { grid-template-columns: repeat(2, 1fr); }
      .side-by-side { grid-template-columns: 1fr; }
    }
  `]
})
export class RunCompareComponent {
  private readonly api = inject(EvalDiffApiService);
  private compareSeq = 0;

  readonly runs = input.required<EvalRunSummaryDto[]>();
  readonly datasetName = input.required<string>();
  readonly goToEvaluate = output<void>();

  readonly baselineId = signal('');
  readonly candidateId = signal('');
  readonly maxPassRateDropPct = signal<number | null>(5);
  readonly maxRegressions = signal<number | null>(0);

  readonly isComparing = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly comparison = signal<RunComparisonDto | null>(null);
  readonly lastParamsKey = signal<string | null>(null);
  readonly activeFilter = signal<DiffFilter>('all');
  readonly expandedIds = signal<Set<string>>(new Set());

  readonly effectiveMaxDropPct = computed(() => {
    const raw = this.maxPassRateDropPct();
    return raw !== null && Number.isFinite(raw) ? Math.max(0, Math.min(100, raw)) : 0;
  });

  readonly effectiveMaxRegressions = computed(() => {
    const raw = this.maxRegressions();
    return raw !== null && Number.isFinite(raw) ? Math.max(0, Math.floor(raw)) : 0;
  });

  readonly currentParamsKey = computed(
    () => `${this.baselineId()}|${this.candidateId()}|${this.effectiveMaxDropPct()}|${this.effectiveMaxRegressions()}`
  );

  readonly isResultStale = computed(
    () => Boolean(this.comparison()) && this.lastParamsKey() !== this.currentParamsKey()
  );

  readonly sameRunSelected = computed(
    () => Boolean(this.baselineId()) && this.baselineId() === this.candidateId()
  );

  readonly caseViewModels = computed<CaseDiffViewModel[]>(() => {
    const diff = this.comparison();
    if (!diff) return [];
    return diff.allCases.map((raw) => ({
      raw,
      baselineVerdicts: raw.baselineVerdictsJson ? parseNormalizedVerdicts(raw.baselineVerdictsJson) : [],
      candidateVerdicts: raw.candidateVerdictsJson ? parseNormalizedVerdicts(raw.candidateVerdictsJson) : [],
      baselinePreview: this.extractAnswerPreview(raw.baselineOutput),
      candidatePreview: this.extractAnswerPreview(raw.candidateOutput)
    }));
  });

  readonly filteredCases = computed(() => {
    const filter = this.activeFilter();
    const all = this.caseViewModels();
    if (filter === 'regressions') {
      return all.filter((c) => c.raw.status === 'Regression');
    }
    if (filter === 'improvements') {
      return all.filter((c) => c.raw.status === 'Improvement');
    }
    return all;
  });

  constructor() {
    effect(() => {
      const list = this.runs();
      const ids = new Set(list.map((r) => r.id));
      const [currCand, currBase] = untracked(() => [this.candidateId(), this.baselineId()]);

      if (list.length >= 2) {
        if (!ids.has(currCand) || !ids.has(currBase)) {
          this.compareSeq++;
          this.isComparing.set(false);
          this.candidateId.set(list[0].id);
          this.baselineId.set(list[1].id);
          this.comparison.set(null);
          this.lastParamsKey.set(null);
          this.errorMessage.set(null);
        }
      } else {
        this.compareSeq++;
        this.isComparing.set(false);
        this.baselineId.set('');
        this.candidateId.set('');
        this.comparison.set(null);
        this.lastParamsKey.set(null);
        this.errorMessage.set(null);
      }
    });
  }

  onMaxDropChange(value: unknown): void {
    if (value === '' || value === null || value === undefined) {
      this.maxPassRateDropPct.set(null);
      return;
    }
    const n = Number(value);
    this.maxPassRateDropPct.set(Number.isFinite(n) ? Math.max(0, Math.min(100, n)) : 0);
  }

  onMaxRegressionsChange(value: unknown): void {
    if (value === '' || value === null || value === undefined) {
      this.maxRegressions.set(null);
      return;
    }
    const n = Number(value);
    this.maxRegressions.set(Number.isFinite(n) ? Math.max(0, Math.floor(n)) : 0);
  }

  async runComparison(): Promise<void> {
    const baseId = this.baselineId();
    const candId = this.candidateId();
    if (!baseId || !candId || baseId === candId || this.isComparing()) return;

    const seq = ++this.compareSeq;
    const paramsSnapshot = this.currentParamsKey();
    this.isComparing.set(true);
    this.errorMessage.set(null);

    try {
      const result = await this.api.compareRuns(baseId, candId, {
        maxPassRateDrop: this.effectiveMaxDropPct() / 100,
        maxRegressions: this.effectiveMaxRegressions()
      });

      if (seq !== this.compareSeq) return;
      this.comparison.set(result);
      this.lastParamsKey.set(paramsSnapshot);
      this.activeFilter.set('all');
      this.expandedIds.set(new Set(result.regressions.map((r) => r.testCaseId)));
    } catch (err) {
      if (seq !== this.compareSeq) return;
      this.errorMessage.set(extractApiErrorMessage(err, 'Erro ao comparar as execuções selecionadas.'));
    } finally {
      if (seq === this.compareSeq) {
        this.isComparing.set(false);
      }
    }
  }

  toggleExpand(testCaseId: string): void {
    this.expandedIds.update((curr) => {
      const next = new Set(curr);
      if (next.has(testCaseId)) {
        next.delete(testCaseId);
      } else {
        next.add(testCaseId);
      }
      return next;
    });
  }

  isExpanded(testCaseId: string): boolean {
    return this.expandedIds().has(testCaseId);
  }

  formatPercent(rate: number): string {
    return `${Math.round(rate * 100)}%`;
  }

  formatSignedPercent(delta: number): string {
    const pp = Math.round(delta * 1000) / 10;
    return `${pp >= 0 ? '+' : ''}${pp}%`;
  }

  formatTimestamp(iso?: string | null): string {
    if (!iso) return '—';
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return '—';
    return new Intl.DateTimeFormat('pt-BR', {
      day: '2-digit',
      month: '2-digit',
      hour: '2-digit',
      minute: '2-digit'
    }).format(d);
  }

  formatStatusLabel(status: string): string {
    switch (status) {
      case 'Regression':
        return 'REGRESSÃO (PASS → FAIL)';
      case 'Improvement':
        return 'MELHORIA (FAIL → PASS)';
      case 'UnchangedPass':
        return 'ESTÁVEL (PASS)';
      case 'UnchangedFail':
        return 'ESTÁVEL (FAIL)';
      default:
        return status.toUpperCase();
    }
  }

  private extractAnswerPreview(raw?: string | null): string {
    if (!raw || !raw.trim()) return '(Sem saída)';
    try {
      const parsed: unknown = JSON.parse(raw);
      if (parsed && typeof parsed === 'object' && 'answer' in parsed) {
        const answer = (parsed as Record<string, unknown>)['answer'];
        if (typeof answer === 'string' && answer.trim()) {
          return answer;
        }
      }
    } catch {
      // plain text fallback
    }
    return raw;
  }
}
