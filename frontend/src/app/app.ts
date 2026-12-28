import { ChangeDetectionStrategy, Component, ElementRef, OnDestroy, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  DatasetDetailDto,
  DatasetDto,
  EvalRunDto,
  EvalRunSummaryDto,
  EvalTraceStep,
  EvalTrialResultDto,
  FALLBACK_PROVIDERS,
  FailureClusteringReportDto,
  NormalizedEvalVerdict,
  ProviderDescriptor,
  ProviderSelectGroup,
  TestCaseDto,
  buildProviderSelectGroups,
  findProviderForModel,
  getProviderSecretHint,
  parseNormalizedVerdicts,
  parseTraceSteps,
  parseTrialResults
} from './core/models/evaldiff.models';
import { EvalDiffApiService, extractApiErrorMessage } from './core/services/evaldiff-api.service';
import { PipelineXrayService } from './core/services/pipeline-xray.service';
import { CalibrationComponent } from './features/calibration/calibration.component';
import { PipelineXrayComponent } from './features/pipeline-xray/pipeline-xray.component';
import { RagDiagnosticsComponent } from './features/rag-diagnostics/rag-diagnostics.component';
import { RedTeamComponent } from './features/red-team/red-team.component';
import { RunCompareComponent } from './features/run-compare/run-compare.component';
import { TelemetryComponent } from './features/telemetry/telemetry.component';
import { ModalDialogComponent } from './shared/modal-dialog.component';
import { TraceTreeComponent } from './shared/trace-tree.component';

type ActiveView = 'evaluate' | 'compare' | 'redteam' | 'calibration' | 'telemetry' | 'rag' | 'cases' | 'history';

interface ResultViewModel {
  id: string;
  testCaseId: string;
  question: string;
  sourceInput: string | null;
  expectedOutput: string | null;
  expectedContext: string | null;
  requireValidJson: boolean;
  passed: boolean;
  isFlaky: boolean;
  trialCount: number;
  passedTrials: number;
  trialPassRate: number;
  trials: EvalTrialResultDto[];
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  totalTokens: number;
  costUsd: number;
  previewAnswer: string;
  prettyOutput: string;
  verdicts: NormalizedEvalVerdict[];
  judgeVerdicts: NormalizedEvalVerdict[];
  traceSteps: EvalTraceStep[];
}

const PASS_RATE_GATE = 0.9;
const MAX_TOTAL_TRIALS_PER_SYNC_RUN = 250;
const MAX_TOTAL_TRIALS_PER_ASYNC_RUN = 1000;

@Component({
  selector: 'app-root',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    FormsModule,
    PipelineXrayComponent,
    RunCompareComponent,
    RedTeamComponent,
    CalibrationComponent,
    TelemetryComponent,
    RagDiagnosticsComponent,
    ModalDialogComponent,
    TraceTreeComponent
  ],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App implements OnInit, OnDestroy {
  private readonly api = inject(EvalDiffApiService);
  readonly xray = inject(PipelineXrayService);

  private datasetLoadSeq = 0;
  private runLoadSeq = 0;
  private clusterLoadSeq = 0;
  private asyncPollTimer: ReturnType<typeof setTimeout> | null = null;
  private asyncPollToken = 0;

  readonly passRateGate = PASS_RATE_GATE;
  readonly activeView = signal<ActiveView>('evaluate');
  readonly xrayOpen = signal(false);

  readonly apiHealthy = signal<boolean | null>(null);
  readonly providers = signal<ProviderDescriptor[]>([]);
  readonly isCatalogFallback = signal(false);
  readonly datasets = signal<DatasetDto[]>([]);
  readonly selectedDataset = signal<DatasetDetailDto | null>(null);
  readonly runs = signal<EvalRunSummaryDto[]>([]);
  readonly selectedRun = signal<EvalRunDto | null>(null);

  readonly isLoadingInitial = signal(true);
  readonly isLoadingDataset = signal(false);
  readonly isLoadingRun = signal(false);
  readonly isSavingDataset = signal(false);
  readonly isSavingCase = signal(false);
  readonly isRunningEval = signal(false);
  readonly isEnqueuingAsync = signal(false);
  readonly isCancellingRun = signal(false);
  readonly isLoadingClusters = signal(false);
  readonly failureClusterReport = signal<FailureClusteringReportDto | null>(null);
  readonly clusterError = signal<string | null>(null);
  readonly clusterStatusAnnouncement = signal('');
  readonly clusterBtnRef = viewChild<ElementRef<HTMLButtonElement>>('clusterBtn');

  readonly errorBanner = signal<string | null>(null);
  readonly successBanner = signal<string | null>(null);
  readonly datasetModalError = signal<string | null>(null);
  readonly caseModalError = signal<string | null>(null);

  readonly showNewDatasetModal = signal(false);
  readonly showNewCaseModal = signal(false);
  readonly showFlywheelModal = signal(false);
  readonly isPromotingFlywheel = signal(false);
  readonly flywheelModalError = signal<string | null>(null);
  readonly flywheelSourceResultId = signal<string | null>(null);
  readonly flywheelSourcePreview = signal<string>('');
  readonly flywheelTargetDatasetId = signal('');
  readonly flywheelInput = signal('');
  readonly flywheelExpectedOutput = signal('');
  readonly flywheelExpectedContext = signal('');
  readonly flywheelRequireJson = signal(true);
  readonly promotedResultIds = signal<Set<string>>(new Set());
  readonly expandedOutputIds = signal<Set<string>>(new Set());

  // New Dataset form (signals for OnPush)
  readonly newDatasetName = signal('');
  readonly newDatasetDescription = signal('');

  // New TestCase form
  readonly newCaseInput = signal('');
  readonly newCaseExpectedOutput = signal('');
  readonly newCaseExpectedContext = signal('');
  readonly newCaseRequireJson = signal(true);

  // Trigger EvalRun form
  readonly selectedModel = signal('gemini-3.5-flash-lite');
  readonly selectedJudgeModel = signal('');
  readonly trialsPerCase = signal(1);
  readonly temperature = signal<number | null>(0.0);
  readonly promptVersion = signal('v1.0.0');
  readonly systemPrompt = signal(
    "You are a helpful customer support assistant. Return ONLY raw valid JSON (no markdown fences) with a single field 'answer'."
  );

  readonly trialOptions = [
    { value: 1, label: 'k = 1 (Determinístico)' },
    { value: 3, label: 'k = 3 (pass@3 / pass^3)' },
    { value: 5, label: 'k = 5 (Rigor estatístico)' },
    { value: 10, label: 'k = 10 (Stress máximo)' }
  ];

  readonly maxTotalTrialsPerSyncRun = MAX_TOTAL_TRIALS_PER_SYNC_RUN;
  readonly maxTotalTrialsPerAsyncRun = MAX_TOTAL_TRIALS_PER_ASYNC_RUN;

  readonly estimatedTotalCalls = computed(
    () => (this.selectedDataset()?.testCases.length ?? 0) * this.trialsPerCase()
  );

  readonly exceedsSyncTrialBudget = computed(
    () => this.estimatedTotalCalls() > MAX_TOTAL_TRIALS_PER_SYNC_RUN
  );

  readonly exceedsAsyncTrialBudget = computed(
    () => this.estimatedTotalCalls() > MAX_TOTAL_TRIALS_PER_ASYNC_RUN
  );

  readonly effectiveProviders = computed<ProviderDescriptor[]>(() =>
    this.providers().length > 0 ? this.providers() : FALLBACK_PROVIDERS
  );

  readonly configuredProviderCount = computed(
    () => this.effectiveProviders().filter((p) => p.isConfigured).length
  );

  readonly targetProviderGroups = computed<ProviderSelectGroup[]>(() =>
    buildProviderSelectGroups(this.effectiveProviders(), (provider, model) =>
      provider.id === 'fake'
        ? model.id === 'fake-gpt-4o-mini' || model.id === 'fake-flaky-v1'
        : true
    )
  );

  readonly judgeProviderGroups = computed<ProviderSelectGroup[]>(() =>
    buildProviderSelectGroups(this.effectiveProviders(), (_provider, model) => model.recommendedForJudge)
  );

  readonly isTargetProviderUnconfigured = computed(() => {
    const provider = findProviderForModel(this.effectiveProviders(), this.selectedModel());
    return Boolean(provider && !provider.isConfigured);
  });

  readonly isJudgeProviderUnconfigured = computed(() => {
    const judgeId = this.selectedJudgeModel().trim();
    if (!judgeId) return false;
    const provider = findProviderForModel(this.effectiveProviders(), judgeId);
    return Boolean(provider && !provider.isConfigured);
  });

  readonly unconfiguredSelectionNotice = computed<string | null>(() => {
    const targetProvider = findProviderForModel(this.effectiveProviders(), this.selectedModel());
    const judgeId = this.selectedJudgeModel().trim();
    const judgeProvider = judgeId ? findProviderForModel(this.effectiveProviders(), judgeId) : null;

    const missing: ProviderDescriptor[] = [];
    if (targetProvider && !targetProvider.isConfigured) {
      missing.push(targetProvider);
    }
    if (judgeProvider && !judgeProvider.isConfigured && !missing.some((p) => p.id === judgeProvider.id)) {
      missing.push(judgeProvider);
    }

    if (missing.length === 0) return null;
    const details = missing
      .map((p) => `${p.name} (${getProviderSecretHint(p.id)})`)
      .join(' e ');
    return `Credenciais pendentes no servidor para ${details}. Configure via dotnet user-secrets ou selecione um provedor ativo.`;
  });

  readonly testCaseById = computed(() => {
    const map = new Map<string, TestCaseDto>();
    for (const tc of this.selectedDataset()?.testCases ?? []) {
      map.set(tc.id, tc);
    }
    return map;
  });

  readonly judgeReadyCaseCount = computed(() =>
    (this.selectedDataset()?.testCases ?? []).filter((tc) => Boolean(tc.expectedContext?.trim())).length
  );

  readonly hasSelfEvaluationBias = computed(() => {
    const judge = this.selectedJudgeModel().trim().toLowerCase();
    return Boolean(judge) && judge === this.selectedModel().trim().toLowerCase();
  });

  readonly isTemperatureInvalid = computed(() => {
    const v = this.temperature();
    return v === null || !Number.isFinite(v) || v < 0 || v > 1;
  });

  readonly evalSubmitDescribedBy = computed<string | null>(() => {
    const ids: string[] = [];
    if (this.unconfiguredSelectionNotice()) ids.push('eval-provider-status');
    if (this.exceedsSyncTrialBudget()) ids.push('trial-budget-status');
    if (this.isTemperatureInvalid()) ids.push('eval-temp-error');
    return ids.length > 0 ? ids.join(' ') : null;
  });

  readonly asyncSubmitDescribedBy = computed<string | null>(() => {
    const ids: string[] = [];
    if (this.unconfiguredSelectionNotice()) ids.push('eval-provider-status');
    if (this.exceedsAsyncTrialBudget()) ids.push('trial-budget-status');
    if (this.isTemperatureInvalid()) ids.push('eval-temp-error');
    return ids.length > 0 ? ids.join(' ') : null;
  });

  readonly isSelectedRunActive = computed(() => {
    const status = this.selectedRun()?.status;
    return status === 'Pending' || status === 'Running';
  });

  readonly failedCaseCount = computed(() =>
    (this.selectedRun()?.results ?? []).filter((r) => !r.passed).length
  );

  readonly isFormBusy = computed(
    () =>
      this.isRunningEval() ||
      this.isEnqueuingAsync() ||
      this.isLoadingDataset() ||
      this.isLoadingRun()
  );

  private readonly canTriggerBase = computed(() => {
    const ds = this.selectedDataset();
    return (
      !this.isFormBusy() &&
      !this.unconfiguredSelectionNotice() &&
      !this.isTemperatureInvalid() &&
      Boolean(ds && ds.testCases.length > 0) &&
      Boolean(this.promptVersion().trim()) &&
      Boolean(this.systemPrompt().trim())
    );
  });

  readonly canTriggerEval = computed(() => this.canTriggerBase() && !this.exceedsSyncTrialBudget());
  readonly canTriggerAsyncEval = computed(() => this.canTriggerBase() && !this.exceedsAsyncTrialBudget());

  // Memoized view models eliminate repeated JSON.parse() during template change detection
  readonly resultViewModels = computed<ResultViewModel[]>(() => {
    const run = this.selectedRun();
    if (!run) return [];
    const tcMap = this.testCaseById();

    return run.results.map((res, idx) => {
      const tc = tcMap.get(res.testCaseId);
      const verdicts = parseNormalizedVerdicts(res.verdictsJson);
      const trialCount = Math.max(1, res.trialCount ?? 1);
      const passedTrials = res.passedTrials ?? (res.passed ? trialCount : 0);
      return {
        id: res.id,
        testCaseId: res.testCaseId,
        question: tc?.input ?? `Cenário #${idx + 1}`,
        sourceInput: tc?.input ?? null,
        expectedOutput: tc?.expectedOutput?.trim() || null,
        expectedContext: tc?.expectedContext?.trim() || null,
        requireValidJson: tc?.requireValidJson ?? true,
        passed: res.passed,
        isFlaky: Boolean(res.isFlaky),
        trialCount,
        passedTrials,
        trialPassRate: res.trialPassRate ?? (res.passed ? 1 : 0),
        trials: parseTrialResults(res.trialsJson),
        latencyMs: res.latencyMs,
        inputTokens: res.inputTokens,
        outputTokens: res.outputTokens,
        totalTokens: res.inputTokens + res.outputTokens,
        costUsd: res.costUsd,
        previewAnswer: this.buildPreviewAnswer(res.actualOutput),
        prettyOutput: this.formatPrettyOutput(res.actualOutput),
        verdicts,
        judgeVerdicts: verdicts.filter((v) => v.isLlmJudge),
        traceSteps: parseTraceSteps(res.traceJson)
      };
    });
  });

  async ngOnInit(): Promise<void> {
    await this.refreshAll();
  }

  ngOnDestroy(): void {
    this.stopAsyncPolling();
  }

  async refreshAll(): Promise<void> {
    this.stopAsyncPolling();
    this.isLoadingInitial.set(true);
    this.errorBanner.set(null);

    try {
      const healthy = await this.api.checkHealth();
      this.apiHealthy.set(healthy);
      if (!healthy) {
        this.errorBanner.set(
          'A API .NET 10 está offline ou inacessível pelo proxy. Suba EvalDiff.Api e clique em "Tentar reconectar".'
        );
        return;
      }

      const [list, catalog] = await Promise.all([
        this.api.listDatasets(),
        this.api.listProviders().catch(() => null)
      ]);
      this.datasets.set(list);
      if (catalog?.providers?.length) {
        this.providers.set(catalog.providers);
        this.isCatalogFallback.set(false);
        this.ensureConfiguredDefaultModel(catalog.providers);
      } else {
        this.isCatalogFallback.set(true);
      }

      const currentId = this.selectedDataset()?.id;
      const targetId =
        currentId && list.some((d) => d.id === currentId) ? currentId : list[0]?.id ?? null;

      if (targetId) {
        await this.selectDataset(targetId);
      } else {
        this.runLoadSeq++;
        this.selectedDataset.set(null);
        this.runs.set([]);
        this.selectedRun.set(null);
        this.clearFailureClusters();
      }
    } catch (err) {
      this.apiHealthy.set(false);
      this.errorBanner.set(extractApiErrorMessage(err, 'Não foi possível conectar na API.'));
    } finally {
      this.isLoadingInitial.set(false);
    }
  }

  async selectDataset(datasetId: string): Promise<void> {
    if (!datasetId || this.isRunningEval() || this.isEnqueuingAsync()) return;
    this.stopAsyncPolling();
    this.runLoadSeq++;
    this.selectedRun.set(null);
    this.clearFailureClusters();

    const seq = ++this.datasetLoadSeq;
    this.isLoadingDataset.set(true);
    this.errorBanner.set(null);

    try {
      const [detail, runList] = await Promise.all([
        this.api.getDatasetById(datasetId),
        this.api.listRunsByDataset(datasetId)
      ]);
      if (seq !== this.datasetLoadSeq) return;

      this.selectedDataset.set(detail);
      this.runs.set(runList);

      if (runList.length > 0) {
        await this.loadRun(runList[0].id);
      } else {
        this.runLoadSeq++;
        this.selectedRun.set(null);
        this.clearFailureClusters();
      }
    } catch (err) {
      if (seq !== this.datasetLoadSeq) return;
      this.errorBanner.set(extractApiErrorMessage(err, 'Erro ao carregar o dataset selecionado.'));
    } finally {
      if (seq === this.datasetLoadSeq) {
        this.isLoadingDataset.set(false);
      }
    }
  }

  openNewDatasetModal(): void {
    this.datasetModalError.set(null);
    this.showNewDatasetModal.set(true);
  }

  closeNewDatasetModal(): void {
    if (this.isSavingDataset()) return;
    this.showNewDatasetModal.set(false);
    this.datasetModalError.set(null);
    this.newDatasetName.set('');
    this.newDatasetDescription.set('');
  }

  openNewCaseModal(): void {
    this.caseModalError.set(null);
    this.showNewCaseModal.set(true);
  }

  closeNewCaseModal(): void {
    if (this.isSavingCase()) return;
    this.showNewCaseModal.set(false);
    this.caseModalError.set(null);
    this.newCaseInput.set('');
    this.newCaseExpectedOutput.set('');
    this.newCaseExpectedContext.set('');
    this.newCaseRequireJson.set(true);
  }

  openFlywheelPromoteModal(res: ResultViewModel): void {
    const activeDsId = this.selectedDataset()?.id ?? this.datasets()[0]?.id ?? '';
    this.flywheelSourceResultId.set(res.id);
    this.flywheelSourcePreview.set(res.previewAnswer);
    this.flywheelTargetDatasetId.set(activeDsId);
    this.flywheelInput.set(res.sourceInput ?? '');
    this.flywheelExpectedOutput.set(res.expectedOutput ?? '');
    this.flywheelExpectedContext.set(res.expectedContext ?? '');
    this.flywheelRequireJson.set(res.requireValidJson);
    this.flywheelModalError.set(null);
    this.showFlywheelModal.set(true);
  }

  closeFlywheelModal(): void {
    if (this.isPromotingFlywheel()) return;
    this.showFlywheelModal.set(false);
    this.flywheelModalError.set(null);
    this.flywheelSourceResultId.set(null);
    this.flywheelSourcePreview.set('');
  }

  async promoteEvalToFlywheel(): Promise<void> {
    const resultId = this.flywheelSourceResultId();
    const targetDatasetId = this.flywheelTargetDatasetId();
    if (!resultId || !targetDatasetId || this.isPromotingFlywheel()) return;

    this.isPromotingFlywheel.set(true);
    this.flywheelModalError.set(null);

    try {
      const promoted = await this.api.promoteEvalResult({
        evalCaseResultId: resultId,
        targetDatasetId,
        inputOverride: this.flywheelInput().trim() || null,
        expectedOutput: this.flywheelExpectedOutput().trim() || null,
        expectedContext: this.flywheelExpectedContext().trim() || null,
        requireValidJson: this.flywheelRequireJson()
      });

      this.promotedResultIds.update((curr) => new Set(curr).add(resultId));
      this.showFlywheelModal.set(false);
      this.flywheelSourceResultId.set(null);
      this.flywheelSourcePreview.set('');
      const targetName = this.datasets().find((d) => d.id === promoted.targetDatasetId)?.name ?? 'dataset';
      this.successBanner.set(`Data Flywheel: falha promovida para cenário permanente em "${targetName}".`);

      if (this.selectedDataset()?.id === promoted.targetDatasetId) {
        await this.refreshActiveDatasetOnly(promoted.targetDatasetId);
      }
    } catch (err) {
      this.flywheelModalError.set(
        extractApiErrorMessage(err, 'Erro ao promover falha pelo Data Flywheel.')
      );
    } finally {
      this.isPromotingFlywheel.set(false);
    }
  }

  isResultPromoted(resultId: string): boolean {
    return this.promotedResultIds().has(resultId);
  }

  async onRedTeamPromoted(targetDatasetId: string): Promise<void> {
    const targetName = this.datasets().find((d) => d.id === targetDatasetId)?.name ?? 'dataset';
    this.successBanner.set(`Data Flywheel: ataque OWASP promovido para cenário de regressão em "${targetName}".`);
    if (this.selectedDataset()?.id === targetDatasetId) {
      await this.refreshActiveDatasetOnly(targetDatasetId);
    }
  }

  private async refreshActiveDatasetOnly(datasetId: string): Promise<void> {
    try {
      const detail = await this.api.getDatasetByIdSilent(datasetId);
      if (this.selectedDataset()?.id === datasetId) {
        this.selectedDataset.set(detail);
      }
    } catch {
      // Non-blocking refresh
    }
  }

  async createDataset(): Promise<void> {
    const name = this.newDatasetName().trim();
    if (!name || this.isSavingDataset()) return;

    this.isSavingDataset.set(true);
    this.datasetModalError.set(null);

    try {
      const created = await this.api.createDataset({
        name,
        description: this.newDatasetDescription().trim()
      });

      this.datasets.update((list) => [created, ...list]);
      this.newDatasetName.set('');
      this.newDatasetDescription.set('');
      this.showNewDatasetModal.set(false);
      await this.selectDataset(created.id);
      this.activeView.set('cases');
    } catch (err) {
      this.datasetModalError.set(
        extractApiErrorMessage(err, 'Erro ao criar dataset. Abra o Raio-X para ver detalhes.')
      );
    } finally {
      this.isSavingDataset.set(false);
    }
  }

  async addTestCase(): Promise<void> {
    const dataset = this.selectedDataset();
    const input = this.newCaseInput().trim();
    if (!dataset || !input || this.isSavingCase()) return;

    this.isSavingCase.set(true);
    this.caseModalError.set(null);

    try {
      const created = await this.api.addTestCase(dataset.id, {
        input,
        expectedOutput: this.newCaseExpectedOutput().trim() || null,
        expectedContext: this.newCaseExpectedContext().trim() || null,
        requireValidJson: this.newCaseRequireJson()
      });

      this.selectedDataset.update((curr) =>
        curr && curr.id === dataset.id ? { ...curr, testCases: [...curr.testCases, created] } : curr
      );

      this.newCaseInput.set('');
      this.newCaseExpectedOutput.set('');
      this.newCaseExpectedContext.set('');
      this.newCaseRequireJson.set(true);
      this.showNewCaseModal.set(false);
    } catch (err) {
      this.caseModalError.set(
        extractApiErrorMessage(err, 'Erro ao salvar cenário. Abra o Raio-X para ver detalhes.')
      );
    } finally {
      this.isSavingCase.set(false);
    }
  }

  onTrialsPerCaseChange(value: number | string): void {
    const nextK = Math.min(10, Math.max(1, Math.floor(Number(value) || 1)));
    const prevK = this.trialsPerCase();
    this.trialsPerCase.set(nextK);
    // Suggest stochastic sampling when moving from deterministic k=1 to multi-trial k>1
    if (prevK === 1 && nextK > 1 && this.temperature() === 0) {
      this.temperature.set(0.7);
    } else if (nextK === 1 && prevK > 1 && this.temperature() === 0.7) {
      this.temperature.set(0.0);
    }
  }

  onTemperatureChange(value: unknown): void {
    if (value === '' || value === null || value === undefined) {
      this.temperature.set(null);
      return;
    }
    const parsed = Number(value);
    this.temperature.set(Number.isFinite(parsed) ? parsed : null);
  }

  async runEvaluation(): Promise<void> {
    const dataset = this.selectedDataset();
    if (!dataset || dataset.testCases.length === 0 || !this.canTriggerEval()) return;

    const promptVersion = this.promptVersion().trim();
    const systemPrompt = this.systemPrompt().trim();
    if (!promptVersion || !systemPrompt) {
      this.errorBanner.set('Preencha a Versão do Prompt e o System Prompt antes de rodar a avaliação.');
      return;
    }

    const judgeModel = this.selectedJudgeModel().trim() || null;

    this.stopAsyncPolling();
    this.runLoadSeq++;
    this.clearFailureClusters();
    this.isRunningEval.set(true);
    this.errorBanner.set(null);

    try {
      const run = await this.api.triggerEvalRun({
        datasetId: dataset.id,
        modelName: this.selectedModel(),
        promptVersion,
        systemPrompt,
        judgeModel,
        trialsPerCase: this.trialsPerCase(),
        temperature: this.temperature()
      });

      if (this.selectedDataset()?.id === dataset.id) {
        this.selectedRun.set(run);
        this.clearFailureClusters();
        this.expandedOutputIds.set(new Set());
        if (run.status === 'Pending' || run.status === 'Running') {
          this.startAsyncPolling(run.id, dataset.id);
        }
        const updatedRuns = await this.api.listRunsByDataset(dataset.id);
        if (this.selectedDataset()?.id === dataset.id) {
          this.runs.set(updatedRuns);
        }
      }
    } catch (err) {
      this.errorBanner.set(
        extractApiErrorMessage(
          err,
          'A execução falhou. Clique no botão "Raio-X" no topo direito para inspecionar o erro exato da API.'
        )
      );
      if (this.selectedDataset()?.id === dataset.id) {
        const updatedRuns = await this.api.listRunsByDataset(dataset.id).catch(() => null);
        if (updatedRuns && this.selectedDataset()?.id === dataset.id) {
          this.runs.set(updatedRuns);
        }
      }
    } finally {
      this.isRunningEval.set(false);
    }
  }

  async enqueueAsyncEvaluation(): Promise<void> {
    const dataset = this.selectedDataset();
    if (!dataset || dataset.testCases.length === 0 || !this.canTriggerAsyncEval()) return;

    const promptVersion = this.promptVersion().trim();
    const systemPrompt = this.systemPrompt().trim();
    const judgeModel = this.selectedJudgeModel().trim() || null;

    this.stopAsyncPolling();
    this.runLoadSeq++;
    this.clearFailureClusters();
    this.isEnqueuingAsync.set(true);
    this.errorBanner.set(null);

    try {
      const queued = await this.api.enqueueEvalRunAsync({
        datasetId: dataset.id,
        modelName: this.selectedModel(),
        promptVersion,
        systemPrompt,
        judgeModel,
        trialsPerCase: this.trialsPerCase(),
        temperature: this.temperature()
      });

      if (this.selectedDataset()?.id === dataset.id) {
        this.selectedRun.set(queued);
        this.clearFailureClusters();
        this.expandedOutputIds.set(new Set());
        this.successBanner.set(`Job enfileirado (HTTP 202 Accepted) no worker assíncrono — acompanhando conclusão...`);
        this.startAsyncPolling(queued.id, dataset.id);
        const updatedRuns = await this.api.listRunsByDataset(dataset.id).catch(() => null);
        if (updatedRuns && this.selectedDataset()?.id === dataset.id) {
          this.runs.set(updatedRuns);
        }
      }
    } catch (err) {
      this.errorBanner.set(extractApiErrorMessage(err, 'Erro ao enfileirar execução assíncrona.'));
    } finally {
      this.isEnqueuingAsync.set(false);
    }
  }

  async cancelActiveRun(): Promise<void> {
    const run = this.selectedRun();
    if (!run || !this.isSelectedRunActive() || this.isCancellingRun()) return;

    this.isCancellingRun.set(true);
    try {
      const updated = await this.api.cancelEvalRun(run.id);
      if (updated.status !== 'Pending' && updated.status !== 'Running') {
        this.stopAsyncPolling();
        this.selectedRun.set(updated);
        this.successBanner.set(`Execução ${run.promptVersion} cancelada (${updated.status}).`);
        const dsId = this.selectedDataset()?.id;
        if (dsId) {
          const updatedRuns = await this.api.listRunsByDataset(dsId).catch(() => null);
          if (updatedRuns && this.selectedDataset()?.id === dsId) {
            this.runs.set(updatedRuns);
          }
        }
      } else {
        this.selectedRun.set(updated);
        this.successBanner.set(`Cancelamento sinalizado ao worker para ${run.promptVersion}...`);
      }
    } catch (err) {
      this.errorBanner.set(extractApiErrorMessage(err, 'Não foi possível cancelar a execução.'));
    } finally {
      this.isCancellingRun.set(false);
    }
  }

  private startAsyncPolling(runId: string, datasetId: string): void {
    this.stopAsyncPolling();
    const token = ++this.asyncPollToken;
    let consecutiveErrors = 0;

    const tick = async (): Promise<void> => {
      if (token !== this.asyncPollToken) return;
      try {
        const latest = await this.api.getRunByIdSilent(runId);
        if (token !== this.asyncPollToken) return;
        consecutiveErrors = 0;
        if (this.selectedDataset()?.id !== datasetId || this.selectedRun()?.id !== runId) {
          this.stopAsyncPolling();
          return;
        }
        this.selectedRun.set(latest);
        if (latest.status !== 'Pending' && latest.status !== 'Running') {
          this.stopAsyncPolling();
          this.successBanner.set(
            latest.status === 'Completed'
              ? `Execução assíncrona concluída (${latest.promptVersion}): Pass Rate ${this.formatPercent(latest.passRate)}.`
              : null
          );
          const updatedRuns = await this.api.listRunsByDataset(datasetId).catch(() => null);
          if (updatedRuns && this.selectedDataset()?.id === datasetId) {
            this.runs.set(updatedRuns);
          }
          return;
        }
      } catch {
        if (token !== this.asyncPollToken) return;
        if (++consecutiveErrors >= 5) {
          this.stopAsyncPolling();
          this.errorBanner.set('Perda de conexão ao acompanhar o worker assíncrono. Reabra a execução no Histórico.');
          return;
        }
      }
      if (token === this.asyncPollToken) {
        this.asyncPollTimer = setTimeout(() => void tick(), 1000);
      }
    };

    this.asyncPollTimer = setTimeout(() => void tick(), 1000);
  }

  private stopAsyncPolling(): void {
    this.asyncPollToken++;
    if (this.asyncPollTimer !== null) {
      clearTimeout(this.asyncPollTimer);
      this.asyncPollTimer = null;
    }
  }

  async openRunFromHistory(runId: string): Promise<void> {
    this.activeView.set('evaluate');
    await this.loadRun(runId);
  }

  private async loadRun(runId: string): Promise<void> {
    this.stopAsyncPolling();
    const seq = ++this.runLoadSeq;
    this.isLoadingRun.set(true);
    this.errorBanner.set(null);

    try {
      const detail = await this.api.getRunById(runId);
      if (seq !== this.runLoadSeq) return;
      this.selectedRun.set(detail);
      this.clearFailureClusters();
      this.expandedOutputIds.set(new Set());
      if (detail.status === 'Pending' || detail.status === 'Running') {
        this.startAsyncPolling(detail.id, detail.datasetId);
      } else {
        this.stopAsyncPolling();
      }
    } catch (err) {
      if (seq !== this.runLoadSeq) return;
      this.errorBanner.set(extractApiErrorMessage(err, 'Erro ao carregar execução salva.'));
    } finally {
      if (seq === this.runLoadSeq) {
        this.isLoadingRun.set(false);
      }
    }
  }

  private clearFailureClusters(): void {
    this.clusterLoadSeq++;
    this.failureClusterReport.set(null);
    this.clusterError.set(null);
    this.isLoadingClusters.set(false);
  }

  hideFailureClusters(): void {
    this.failureClusterReport.set(null);
    this.clusterStatusAnnouncement.set('Painel de clusters de falhas ocultado.');
    queueMicrotask(() => this.clusterBtnRef()?.nativeElement.focus());
  }

  async loadFailureClusters(): Promise<void> {
    const run = this.selectedRun();
    if (!run || this.failedCaseCount() === 0 || this.isLoadingClusters() || this.isFormBusy()) return;

    const seq = ++this.clusterLoadSeq;
    this.isLoadingClusters.set(true);
    this.clusterError.set(null);
    this.clusterStatusAnnouncement.set('Agrupando falhas por similaridade semântica...');

    try {
      const report = await this.api.getRunFailureClusters(run.id, 0.45);
      if (seq !== this.clusterLoadSeq || this.selectedRun()?.id !== run.id) return;
      this.failureClusterReport.set(report);
      this.clusterStatusAnnouncement.set(
        `Agrupamento concluído: ${report.clusters.length} padrão(ões) encontrado(s) em ${report.totalFailedCases} falha(s).`
      );
    } catch (err) {
      if (seq !== this.clusterLoadSeq || this.selectedRun()?.id !== run.id) return;
      this.clusterError.set(extractApiErrorMessage(err, 'Erro ao agrupar falhas por similaridade semântica.'));
    } finally {
      if (seq === this.clusterLoadSeq) {
        this.isLoadingClusters.set(false);
      }
    }
  }

  formatSharePct(value: number | null | undefined): string {
    const n = typeof value === 'number' && Number.isFinite(value) ? value : 0;
    return `${n.toFixed(1)}%`;
  }

  toggleOutput(resultId: string): void {
    this.expandedOutputIds.update((set) => {
      const next = new Set(set);
      if (next.has(resultId)) {
        next.delete(resultId);
      } else {
        next.add(resultId);
      }
      return next;
    });
  }

  isOutputExpanded(resultId: string): boolean {
    return this.expandedOutputIds().has(resultId);
  }

  formatPercent(rate: number): string {
    return `${Math.round(rate * 100)}%`;
  }

  formatUsd(cost: number): string {
    return `$${cost.toFixed(6)}`;
  }

  formatTimestamp(iso?: string | null): string {
    if (!iso) return '—';
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return '—';
    return new Intl.DateTimeFormat('pt-BR', {
      day: '2-digit',
      month: '2-digit',
      hour: '2-digit',
      minute: '2-digit'
    }).format(date);
  }

  async reloadProviderCatalog(): Promise<void> {
    try {
      const catalog = await this.api.listProviders();
      if (catalog?.providers?.length) {
        this.providers.set(catalog.providers);
        this.isCatalogFallback.set(false);
        this.ensureConfiguredDefaultModel(catalog.providers);
      }
    } catch {
      this.isCatalogFallback.set(true);
    }
  }

  private ensureConfiguredDefaultModel(providers: ProviderDescriptor[]): void {
    const current = findProviderForModel(providers, this.selectedModel());
    if (current?.isConfigured) return;

    const preferredOrder = ['gemini', 'openai', 'bedrock', 'fake'];
    for (const id of preferredOrder) {
      const p = providers.find((item) => item.id === id && item.isConfigured);
      const firstModel = p?.models.find((m) => (p.id === 'fake' ? m.id === 'fake-gpt-4o-mini' : true));
      if (firstModel) {
        this.selectedModel.set(firstModel.id);
        return;
      }
    }

    const anyConfigured = providers.find((p) => p.isConfigured && p.models.length > 0);
    if (anyConfigured) {
      this.selectedModel.set(anyConfigured.models[0].id);
    }
  }

  private formatPrettyOutput(raw: string): string {
    if (!raw.trim()) return '(Resposta vazia)';
    try {
      return JSON.stringify(JSON.parse(raw), null, 2);
    } catch {
      return raw;
    }
  }

  private buildPreviewAnswer(raw: string): string {
    if (!raw.trim()) return '(Resposta vazia)';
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
    return raw.length > 180 ? `${raw.slice(0, 180)}...` : raw;
  }
}
