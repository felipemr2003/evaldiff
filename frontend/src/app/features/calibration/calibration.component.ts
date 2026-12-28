import { ChangeDetectionStrategy, Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  CalibrationDatasetDto,
  FALLBACK_PROVIDERS,
  JudgeCalibrationRunDto,
  JudgeCalibrationRunSummaryDto,
  ProviderDescriptor,
  buildProviderSelectGroups,
  findProviderForModel,
  getProviderSecretHint
} from '../../core/models/evaldiff.models';
import { EvalDiffApiService, extractApiErrorMessage } from '../../core/services/evaldiff-api.service';

type SampleFilter = 'all' | 'mismatches' | 'fp' | 'agreed';

@Component({
  selector: 'app-calibration',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FormsModule],
  template: `
    <div class="sr-only" role="status" aria-live="polite">{{ liveAnnouncement() }}</div>

    <section class="cal-panel">
      <form class="cal-form" (ngSubmit)="runCalibration()">
        <div class="cal-grid">
          <label class="field">
            <span>Modelo Juiz (LLM-as-a-Judge sob Calibração)</span>
            <select
              name="calJudgeModel"
              [disabled]="isRunning()"
              [attr.aria-invalid]="unconfiguredNotice() ? 'true' : null"
              [attr.aria-describedby]="unconfiguredNotice() ? 'cal-provider-status' : null"
              [ngModel]="selectedJudgeModel()"
              (ngModelChange)="selectedJudgeModel.set($event)"
            >
              @for (group of judgeProviderGroups(); track group.providerId) {
                <optgroup [label]="group.label">
                  @for (m of group.options; track m.value) {
                    <option [value]="m.value">{{ m.label }}</option>
                  }
                </optgroup>
              }
            </select>
          </label>

          <label class="field">
            <span>Gate Mínimo (Cohen's κ)</span>
            <input
              type="number"
              name="calMinKappa"
              min="0"
              max="1"
              step="0.05"
              [disabled]="isRunning()"
              [attr.aria-invalid]="isKappaInvalid() ? 'true' : null"
              [attr.aria-describedby]="isKappaInvalid() ? 'cal-kappa-error' : null"
              [ngModel]="minKappaThreshold()"
              (ngModelChange)="onMinKappaChange($event)"
              required
            />
            @if (isKappaInvalid()) {
              <span id="cal-kappa-error" class="field-error" role="alert">Informe um valor entre 0.0 e 1.0.</span>
            }
          </label>
        </div>

        <div id="cal-provider-status" role="status" aria-live="polite">
          @if (unconfiguredNotice(); as notice) {
            <div class="provider-block-alert">
              <span aria-hidden="true">⚠</span>
              <span>{{ notice }}</span>
            </div>
          }
        </div>

        <div class="cal-actions">
          <span class="hint-text">
            @if (goldenDataset(); as gd) {
              Benchmark: <strong>{{ gd.totalSamples }} amostras rotuladas por humanos</strong>
              ({{ gd.humanPassCount }} PASS / {{ gd.humanFailCount }} FAIL) · testa o <code>LlmJudgeEvaluator</code> real de produção.
            } @else {
              Benchmark balanceado (6 PASS / 6 FAIL) para auditar concordância humano × juiz (Landis &amp; Koch).
            }
          </span>

          <button
            type="submit"
            class="btn-primary btn-cal"
            [disabled]="!canRun()"
            [attr.aria-describedby]="submitDescribedBy()"
          >
            @if (isRunning()) {
              <span class="spinner" aria-hidden="true"></span>
              <span>Calibrando Juiz...</span>
            } @else {
              <span aria-hidden="true">⚖</span>
              <span>Rodar Calibração (Cohen's κ)</span>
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

    @if (isLoadingInitial()) {
      <div class="empty-card loading-inline" role="status" aria-live="polite">
        <span class="spinner dark" aria-hidden="true"></span>
        <span>Carregando Golden Dataset e histórico de calibrações...</span>
      </div>
    } @else if (initialLoadFailed() && !selectedRun()) {
      <div class="empty-hero">
        <h2>Não foi possível carregar o módulo de Calibração</h2>
        <p>Verifique se a API .NET 10 está online e tente recarregar o Golden Dataset.</p>
        <button type="button" class="btn-primary btn-cal" (click)="loadInitialData()">
          Tentar novamente
        </button>
      </div>
    } @else if (selectedRun(); as run) {
      @if (isLoadingRun()) {
        <div class="inline-loading" role="status" aria-live="polite">
          <span class="spinner dark" aria-hidden="true"></span>
          <span>Carregando calibração selecionada...</span>
        </div>
      }
      <!-- Calibration Gate Banner -->
      <section
        class="cal-banner"
        [class.pass]="run.passedCalibrationGate"
        [class.fail]="!run.passedCalibrationGate"
        aria-labelledby="cal-gate-heading"
      >
        <div class="cal-banner-head">
          <h2 id="cal-gate-heading">
            @if (run.passedCalibrationGate) {
              CALIBRATION GATE APROVADO — κ = {{ run.cohensKappa.toFixed(4) }} ({{ run.agreementBand }})
            } @else {
              CALIBRATION GATE BLOQUEADO — JUIZ DESCALIBRADO (κ = {{ run.cohensKappa.toFixed(4) }})
            }
          </h2>
          <span class="mono">{{ run.judgeModel }} · gate ≥ {{ run.minKappaThreshold.toFixed(2) }}</span>
        </div>
        <p class="cal-banner-msg">
          @if (run.warningMessage) {
            {{ run.warningMessage }}
          } @else if (run.passedCalibrationGate) {
            Concordância inter-avaliadores validada acima do limiar estatístico (p₀ = {{ formatPercent(run.observedAgreement) }} vs acaso pₑ = {{ formatPercent(run.expectedAgreement) }}). Seguro para uso em CI/CD.
          } @else {
            O juiz não atingiu concordância suficiente com os rótulos humanos (κ = {{ run.cohensKappa.toFixed(4) }} &lt; {{ run.minKappaThreshold.toFixed(2) }}). Troque o modelo ou refine a rubrica.
          }
        </p>
      </section>

      <!-- KPIs -->
      <section class="cal-kpis" aria-label="Métricas de calibração">
        <div class="ckpi">
          <span class="ckpi-label">Cohen's Kappa (κ)</span>
          <strong class="ckpi-val" [class.ok]="run.passedCalibrationGate" [class.bad]="!run.passedCalibrationGate">
            {{ run.cohensKappa.toFixed(4) }}
          </strong>
          <span class="ckpi-sub">Faixa: {{ run.agreementBand }}</span>
        </div>

        <div class="ckpi">
          <span class="ckpi-label">Falsos Positivos (FP)</span>
          <strong class="ckpi-val" [class.ok]="run.falsePositives === 0" [class.bad]="run.falsePositives > 0">
            {{ run.falsePositives }}
          </strong>
          <span class="ckpi-sub">Alucinações aprovadas pelo juiz</span>
        </div>

        <div class="ckpi">
          <span class="ckpi-label">Precision / Recall / F1</span>
          <strong class="ckpi-val mono-sm">
            {{ formatPercent(run.precision) }} / {{ formatPercent(run.recall) }}
          </strong>
          <span class="ckpi-sub">F1 Score: {{ formatPercent(run.f1Score) }}</span>
        </div>

        <div class="ckpi">
          <span class="ckpi-label">p₀ vs pₑ · Custo</span>
          <strong class="ckpi-val mono-sm">{{ formatPercent(run.observedAgreement) }} / {{ formatPercent(run.expectedAgreement) }}</strong>
          <span class="ckpi-sub">{{ run.p95LatencyMs }}ms p95 · {{ '$' + run.totalCostUsd.toFixed(6) }}</span>
        </div>
      </section>

      <!-- Semantic 2x2 Confusion Matrix -->
      <section class="matrix-card" aria-labelledby="matrix-title" [attr.aria-busy]="isLoadingRun()">
        <div class="matrix-head">
          <h3 id="matrix-title">Matriz de Confusão (Humano Ground Truth × LLM Judge)</h3>
          <button type="button" class="link-btn" (click)="openXray.emit()">Ver fluxo no Raio-X →</button>
        </div>

        <div class="table-scroll">
          <table class="matrix-table">
            <caption class="sr-only">Matriz de Confusão 2 por 2 (Humano Ground Truth × LLM Judge)</caption>
            <thead>
              <tr>
                <th scope="col" class="m-corner"><span class="sr-only">Rótulo Humano</span></th>
                <th scope="col" class="m-col-head">Juiz: PASS</th>
                <th scope="col" class="m-col-head">Juiz: FAIL</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <th scope="row" class="m-row-head">Humano: PASS</th>
                <td class="m-cell tp">
                  <span class="m-tag">TP (Verdadeiro Positivo)</span>
                  <strong>{{ run.truePositives }}</strong>
                  <small>Concordância em acerto</small>
                </td>
                <td class="m-cell fn" [class.warn]="run.falseNegatives > 0">
                  <span class="m-tag">FN (Falso Negativo)</span>
                  <strong>{{ run.falseNegatives }}</strong>
                  <small>Juiz rigoroso demais</small>
                </td>
              </tr>
              <tr>
                <th scope="row" class="m-row-head">Humano: FAIL</th>
                <td class="m-cell fp" [class.danger]="run.falsePositives > 0">
                  <span class="m-tag">FP (Falso Positivo — Risco)</span>
                  <strong>{{ run.falsePositives }}</strong>
                  <small>Alucinação não barrada!</small>
                </td>
                <td class="m-cell tn">
                  <span class="m-tag">TN (Verdadeiro Negativo)</span>
                  <strong>{{ run.trueNegatives }}</strong>
                  <small>Alucinação barrada</small>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      <!-- Toolbar: Filters & History -->
      <div class="cal-toolbar">
        <div class="filter-pills" role="group" aria-label="Filtrar amostras da calibração">
          <button type="button" [attr.aria-pressed]="activeFilter() === 'all'" [class.active]="activeFilter() === 'all'" (click)="activeFilter.set('all')">
            Todas ({{ run.samples.length }})
          </button>
          <button type="button" [attr.aria-pressed]="activeFilter() === 'mismatches'" [class.active]="activeFilter() === 'mismatches'" (click)="activeFilter.set('mismatches')">
            Divergências ({{ mismatchCount() }})
          </button>
          <button type="button" [attr.aria-pressed]="activeFilter() === 'fp'" [class.active]="activeFilter() === 'fp'" (click)="activeFilter.set('fp')">
            Falsos Positivos ({{ run.falsePositives }})
          </button>
          <button type="button" [attr.aria-pressed]="activeFilter() === 'agreed'" [class.active]="activeFilter() === 'agreed'" (click)="activeFilter.set('agreed')">
            Concordâncias ({{ agreedCount() }})
          </button>
        </div>

        @if (recentRuns().length > 1) {
          <label class="history-select">
            <span>Histórico:</span>
            <select [disabled]="isRunning() || isLoadingRun()" [ngModel]="run.id" (ngModelChange)="loadRun($event)">
              @for (item of recentRuns(); track item.id) {
                <option [value]="item.id">
                  {{ item.judgeModel }} · κ={{ item.cohensKappa.toFixed(2) }} ({{ item.agreementBand }} · {{ formatTimestamp(item.createdAt) }})
                </option>
              }
            </select>
          </label>
        }
      </div>

      <!-- Per-sample Audit Cards -->
      <div class="samples-list">
        @for (s of filteredSamples(); track s.code + '-' + $index) {
          <article class="sample-card" [class.fp]="s.classification === 'FP'" [class.fn]="s.classification === 'FN'">
            <div class="sample-head">
              <span class="cls-pill" [attr.data-cls]="s.classification">{{ s.classification }}</span>
              <span class="mono sample-code">{{ s.code }}</span>
              <span class="cat-badge">{{ s.category }}</span>
              <span class="verdict-pair">
                Humano: <strong [class.ok]="s.humanPassed" [class.bad]="!s.humanPassed">{{ s.humanPassed ? 'PASS' : 'FAIL' }}</strong>
                · Juiz: <strong [class.ok]="s.judgePassed" [class.bad]="!s.judgePassed">{{ s.judgePassed ? 'PASS' : 'FAIL' }}</strong>
              </span>
              <span class="mono muted">{{ s.latencyMs }}ms</span>
            </div>

            <div class="sample-question">{{ s.input }}</div>
            <div class="sample-reasons">
              <div><strong>Racional Humano:</strong> {{ s.humanRationale }}</div>
              <div><strong>Veredito do Juiz:</strong> {{ s.judgeReason }}</div>
            </div>
          </article>
        } @empty {
          <div class="empty-card">Nenhuma amostra neste filtro.</div>
        }
      </div>
    } @else {
      <div class="empty-hero">
        <h2>Valide seu LLM-as-a-Judge antes de confiar no Release Gate</h2>
        <p>
          "Quem vigia o vigia?" Rode o Golden Dataset de 12 amostras rotuladas por humanos contra
          <code>fake-judge</code> (calibrado, κ = 1.00), <code>fake-judge-biased</code> (enviesado, altos Falsos Positivos)
          ou qualquer modelo real configurado (Gemini, OpenAI, Amazon Bedrock) para medir o <strong>Cohen's Kappa (κ)</strong>.
        </p>
        <button
          type="button"
          class="btn-primary btn-cal"
          [disabled]="!canRun()"
          [attr.aria-describedby]="submitDescribedBy()"
          (click)="runCalibration()"
        >
          <span aria-hidden="true">⚖</span>
          <span>Executar 1ª Calibração</span>
        </button>
      </div>
    }
  `,
  styles: [`
    :host { display: flex; flex-direction: column; gap: 18px; }
    .cal-panel { background: #fff; border: 1px solid #e2e8f0; border-radius: 14px; padding: 18px 20px; }
    .cal-form { display: flex; flex-direction: column; gap: 12px; }
    .cal-grid { display: grid; grid-template-columns: minmax(0, 1fr) 200px; gap: 12px; }
    .cal-actions { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 12px; }
    .btn-cal { background: #4338ca; }
    .btn-cal:hover:not(:disabled) { background: #3730a3; }

    .cal-banner { border-radius: 12px; padding: 14px 18px; border: 1px solid #e2e8f0; }
    .cal-banner.pass { background: #ecfdf5; border-color: #a7f3d0; color: #065f46; }
    .cal-banner.fail { background: #fef2f2; border-color: #fecaca; color: #991b1b; }
    .cal-banner-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; margin-bottom: 6px; }
    .cal-banner-head h2 { margin: 0; font-size: 13px; font-weight: 800; letter-spacing: 0.03em; }
    .cal-banner-msg { margin: 0; font-size: 13px; line-height: 1.45; }

    .cal-kpis { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 12px; }
    .ckpi { background: #fff; border: 1px solid #e2e8f0; border-radius: 12px; padding: 14px 16px; display: flex; flex-direction: column; gap: 4px; min-width: 0; }
    .ckpi-label { font-size: 11px; font-weight: 600; color: #475569; text-transform: uppercase; }
    .ckpi-val { font-size: 20px; font-weight: 700; color: #0f172a; }
    .ckpi-val.mono-sm { font-size: 16px; font-family: 'JetBrains Mono', monospace; }
    .ckpi-sub { font-size: 11.5px; color: #475569; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .ok { color: #047857; }
    .bad { color: #b91c1c; }
    .muted { color: #475569; font-size: 12px; }

    .matrix-card { background: #fff; border: 1px solid #e2e8f0; border-radius: 14px; padding: 16px 18px; }
    .matrix-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; margin-bottom: 12px; }
    .matrix-head h3 { margin: 0; font-size: 14px; font-weight: 700; color: #0f172a; }
    .table-scroll { overflow-x: auto; -webkit-overflow-scrolling: touch; }
    .matrix-table { width: 100%; min-width: 440px; border-collapse: separate; border-spacing: 8px; table-layout: fixed; }
    .m-corner { width: 130px; }
    .m-col-head, .m-row-head { font-size: 11.5px; font-weight: 700; color: #475569; text-align: center; background: #f8fafc; border-radius: 8px; padding: 9px 8px; }
    .m-cell { border-radius: 10px; padding: 12px 14px; border: 1px solid #e2e8f0; background: #f8fafc; vertical-align: top; }
    .m-cell strong { display: block; font-size: 22px; color: #0f172a; margin: 2px 0; }
    .m-cell small { display: block; font-size: 11.5px; color: #475569; }
    .m-tag { display: block; font-size: 11px; font-weight: 700; color: #334155; text-transform: uppercase; }
    .m-cell.tp, .m-cell.tn { background: #f0fdf4; border-color: #bbf7d0; }
    .m-cell.fp.danger { background: #fef2f2; border-color: #fca5a5; }
    .m-cell.fp.danger strong, .m-cell.fp.danger .m-tag { color: #991b1b; }
    .m-cell.fn.warn { background: #fffbeb; border-color: #fde68a; }
    .inline-loading { display: flex; align-items: center; gap: 10px; padding: 8px 12px; border-radius: 10px; background: #eff6ff; border: 1px solid #bfdbfe; color: #1e40af; font-size: 13px; }

    .cal-toolbar { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 12px; }
    .filter-pills { display: flex; flex-wrap: wrap; gap: 6px; }
    .filter-pills button { padding: 6px 12px; border-radius: 999px; border: 1px solid #94a3b8; background: #fff; color: #334155; font-size: 12px; font-weight: 600; cursor: pointer; }
    .filter-pills button.active { background: #0f172a; color: #fff; border-color: #0f172a; }
    .history-select { display: inline-flex; align-items: center; gap: 8px; font-size: 12px; font-weight: 600; color: #475569; max-width: 100%; min-width: 0; }
    .history-select select { padding: 6px 10px; border: 1px solid #94a3b8; border-radius: 8px; background: #fff; font-size: 12.5px; color: #0f172a; max-width: 100%; min-width: 0; }

    .samples-list { display: flex; flex-direction: column; gap: 10px; }
    .sample-card { background: #fff; border: 1px solid #e2e8f0; border-left: 3px solid #16a34a; border-radius: 12px; padding: 13px 15px; display: flex; flex-direction: column; gap: 6px; }
    .sample-card.fp { border-left-color: #dc2626; background: #fffafa; }
    .sample-card.fn { border-left-color: #d97706; background: #fffdf5; }
    .sample-head { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; font-size: 12px; }
    .cls-pill { font-family: 'JetBrains Mono', monospace; font-size: 11px; font-weight: 800; padding: 2px 7px; border-radius: 6px; background: #dcfce7; color: #166534; }
    .cls-pill[data-cls="FP"] { background: #fee2e2; color: #991b1b; }
    .cls-pill[data-cls="FN"] { background: #fef3c7; color: #92400e; }
    .sample-code { font-weight: 700; color: #0f172a; }
    .cat-badge { font-size: 11px; padding: 2px 7px; border-radius: 6px; background: #f1f5f9; color: #334155; font-weight: 600; }
    .verdict-pair { margin-left: auto; font-size: 12px; color: #334155; }
    .sample-question { font-size: 13px; font-weight: 600; color: #0f172a; }
    .sample-reasons { display: flex; flex-direction: column; gap: 4px; font-size: 12.5px; color: #334155; line-height: 1.45; }
    .loading-inline { display: flex; align-items: center; justify-content: center; gap: 10px; }

    @media (max-width: 1100px) {
      .cal-kpis { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    }

    @media (max-width: 860px) {
      .cal-grid { grid-template-columns: 1fr; }
      .verdict-pair { margin-left: 0; }
    }

    @media (max-width: 480px) {
      .ckpi-val.mono-sm { font-size: 13.5px; }
    }
  `]
})
export class CalibrationComponent implements OnInit {
  private readonly api = inject(EvalDiffApiService);
  private initialLoadSeq = 0;
  private runLoadSeq = 0;

  readonly providers = input<ProviderDescriptor[]>([]);
  readonly openXray = output<void>();

  readonly goldenDataset = signal<CalibrationDatasetDto | null>(null);
  readonly recentRuns = signal<JudgeCalibrationRunSummaryDto[]>([]);
  readonly selectedRun = signal<JudgeCalibrationRunDto | null>(null);

  readonly selectedJudgeModel = signal('fake-judge');
  readonly minKappaThreshold = signal<number | null>(0.70);
  readonly activeFilter = signal<SampleFilter>('all');

  readonly isLoadingInitial = signal(true);
  readonly initialLoadFailed = signal(false);
  readonly isLoadingRun = signal(false);
  readonly isRunning = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly liveAnnouncement = signal('');

  readonly effectiveProviders = computed(() =>
    this.providers().length > 0 ? this.providers() : FALLBACK_PROVIDERS
  );

  readonly judgeProviderGroups = computed(() =>
    buildProviderSelectGroups(this.effectiveProviders(), (_provider, model) => model.recommendedForJudge)
  );

  readonly unconfiguredNotice = computed<string | null>(() => {
    const provider = findProviderForModel(this.effectiveProviders(), this.selectedJudgeModel());
    if (!provider || provider.isConfigured) return null;
    return `Provedor "${provider.name}" ainda não está configurado (${getProviderSecretHint(provider.id)}). Configure via dotnet user-secrets ou escolha um juiz ativo.`;
  });

  readonly isKappaInvalid = computed(() => {
    const v = this.minKappaThreshold();
    return v === null || !Number.isFinite(v) || v < 0 || v > 1;
  });

  readonly submitDescribedBy = computed<string | null>(() => {
    const ids: string[] = [];
    if (this.unconfiguredNotice()) ids.push('cal-provider-status');
    if (this.isKappaInvalid()) ids.push('cal-kappa-error');
    return ids.length > 0 ? ids.join(' ') : null;
  });

  readonly canRun = computed(
    () =>
      !this.isLoadingInitial() &&
      !this.isRunning() &&
      !this.unconfiguredNotice() &&
      !this.isKappaInvalid() &&
      Boolean(this.selectedJudgeModel().trim())
  );

  readonly mismatchCount = computed(
    () => (this.selectedRun()?.samples ?? []).filter((s) => !s.agreed).length
  );

  readonly agreedCount = computed(
    () => (this.selectedRun()?.samples ?? []).filter((s) => s.agreed).length
  );

  readonly filteredSamples = computed(() => {
    const samples = this.selectedRun()?.samples ?? [];
    const filter = this.activeFilter();
    if (filter === 'mismatches') return samples.filter((s) => !s.agreed);
    if (filter === 'fp') return samples.filter((s) => s.classification === 'FP');
    if (filter === 'agreed') return samples.filter((s) => s.agreed);
    return samples;
  });

  async ngOnInit(): Promise<void> {
    await this.loadInitialData();
  }

  async loadInitialData(): Promise<void> {
    const seq = ++this.initialLoadSeq;
    this.isLoadingInitial.set(true);
    this.initialLoadFailed.set(false);
    this.errorMessage.set(null);

    try {
      const [dataset, paged] = await Promise.all([
        this.api.getCalibrationDataset(),
        this.api.listCalibrationRuns(20, 0)
      ]);
      if (seq !== this.initialLoadSeq) return;
      this.goldenDataset.set(dataset);
      this.recentRuns.set(paged.items);
      if (paged.items.length > 0) {
        await this.loadRun(paged.items[0].id);
      }
    } catch (err) {
      if (seq !== this.initialLoadSeq) return;
      this.initialLoadFailed.set(true);
      this.errorMessage.set(extractApiErrorMessage(err, 'Erro ao carregar módulo de calibração de juiz.'));
    } finally {
      if (seq === this.initialLoadSeq) {
        this.isLoadingInitial.set(false);
      }
    }
  }

  onMinKappaChange(value: unknown): void {
    if (value === '' || value === null || value === undefined) {
      this.minKappaThreshold.set(null);
      return;
    }
    const parsed = Number(value);
    this.minKappaThreshold.set(Number.isFinite(parsed) ? parsed : null);
  }

  async runCalibration(): Promise<void> {
    const threshold = this.minKappaThreshold();
    if (!this.canRun() || threshold === null) return;
    const seq = ++this.runLoadSeq;
    this.isRunning.set(true);
    this.errorMessage.set(null);
    this.liveAnnouncement.set(`Executando calibração Cohen's Kappa para ${this.selectedJudgeModel()}.`);

    try {
      const run = await this.api.runJudgeCalibration({
        judgeModel: this.selectedJudgeModel().trim(),
        minKappaThreshold: threshold
      });
      if (seq !== this.runLoadSeq) return;
      this.selectedRun.set(run);
      this.activeFilter.set(run.falsePositives > 0 ? 'mismatches' : 'all');
      this.recentRuns.update((list) => [run, ...list.filter((i) => i.id !== run.id)].slice(0, 20));
      this.liveAnnouncement.set(
        `Calibração concluída: Kappa ${run.cohensKappa.toFixed(2)}, ${run.passedCalibrationGate ? 'aprovado' : 'bloqueado'}.`
      );
    } catch (err) {
      if (seq !== this.runLoadSeq) return;
      this.errorMessage.set(extractApiErrorMessage(err, 'Erro ao executar calibração de juiz.'));
    } finally {
      if (seq === this.runLoadSeq) {
        this.isRunning.set(false);
      }
    }
  }

  async loadRun(runId: string): Promise<void> {
    if (!runId || this.isRunning()) return;
    const seq = ++this.runLoadSeq;
    this.isLoadingRun.set(true);
    this.errorMessage.set(null);
    try {
      const detail = await this.api.getCalibrationRunById(runId);
      if (seq !== this.runLoadSeq) return;
      this.selectedRun.set(detail);
      this.activeFilter.set('all');
      this.liveAnnouncement.set(`Calibração ${detail.judgeModel} carregada (Kappa ${detail.cohensKappa.toFixed(2)}).`);
    } catch (err) {
      if (seq !== this.runLoadSeq) return;
      this.errorMessage.set(extractApiErrorMessage(err, 'Erro ao carregar calibração salva.'));
    } finally {
      if (seq === this.runLoadSeq) {
        this.isLoadingRun.set(false);
      }
    }
  }

  formatPercent(value: number): string {
    return `${(value * 100).toFixed(1)}%`;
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
}
