import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  AddTestCaseCommand,
  AttackVectorDto,
  CalibrationDatasetDto,
  CreateDatasetCommand,
  DatasetDetailDto,
  DatasetDto,
  DiagnoseRagQueryCommand,
  EvalRunDto,
  EvalRunSummaryDto,
  FailureClusteringReportDto,
  FlywheelPromotionDto,
  JudgeCalibrationRunDto,
  PagedCalibrationRunsDto,
  PagedRedTeamRunsDto,
  PromoteEvalResultCommand,
  PromoteRedTeamAttemptCommand,
  ProviderCatalogDto,
  RagChunkDto,
  RagDiagnosticResultDto,
  RagRetrievalMode,
  RagSuiteResultDto,
  RedTeamRunDto,
  RunCalibrationCommand,
  RunComparisonDto,
  TelemetrySummaryDto,
  TestCaseDto,
  TriggerEvalRunCommand,
  TriggerRedTeamRunCommand,
  resolveProviderLabel
} from '../models/evaldiff.models';
import { PipelineXrayService, TraceBlueprint } from './pipeline-xray.service';

export function extractApiErrorMessage(err: unknown, fallback: string): string {
  const httpErr = err as HttpErrorResponse | null;
  const body = httpErr?.error;
  if (body && typeof body === 'object') {
    const record = body as Record<string, unknown>;
    if (typeof record['detail'] === 'string' && record['detail'].trim()) {
      return record['detail'].trim();
    }
    const validationErrors = record['errors'];
    if (validationErrors && typeof validationErrors === 'object' && !Array.isArray(validationErrors)) {
      const messages = Object.values(validationErrors as Record<string, unknown>)
        .flatMap((val) => (Array.isArray(val) ? val : [val]))
        .filter((m): m is string => typeof m === 'string' && m.trim().length > 0);
      if (messages.length > 0) {
        return messages.join(' ');
      }
    }
    if (typeof record['title'] === 'string' && record['title'].trim()) {
      return record['title'].trim();
    }
  }
  if (typeof httpErr?.message === 'string' && httpErr.status === 0) {
    return 'Não foi possível alcançar a API. Verifique se o backend EvalDiff.Api está em execução.';
  }
  return fallback;
}

@Injectable({ providedIn: 'root' })
export class EvalDiffApiService {
  private readonly http = inject(HttpClient);
  private readonly xray = inject(PipelineXrayService);

  async checkHealth(): Promise<boolean> {
    try {
      const res = await firstValueFrom(this.http.get('/health', { responseType: 'text' }));
      return res.trim().toLowerCase() === 'healthy';
    } catch {
      return false;
    }
  }

  listProviders(): Promise<ProviderCatalogDto> {
    return firstValueFrom(this.http.get<ProviderCatalogDto>('/api/v1/providers'));
  }

  listDatasets(): Promise<DatasetDto[]> {
    return this.tracedCall(
      {
        method: 'GET',
        path: '/api/v1/datasets',
        actionTitle: 'Listar Datasets',
        explanation: 'DatasetEndpoints -> DatasetService -> SELECT na tabela datasets do PostgreSQL 17.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/datasets',
          application: 'DatasetService.ListAsync()',
          postgres: 'SELECT * FROM datasets'
        }
      },
      () => firstValueFrom(this.http.get<DatasetDto[]>('/api/v1/datasets', { observe: 'response' })),
      (res) => `Carregou ${res.length} dataset(s) persistido(s) na tabela datasets do PostgreSQL 17.`
    );
  }

  getDatasetById(datasetId: string): Promise<DatasetDetailDto> {
    const encodedId = encodeURIComponent(datasetId);
    return this.tracedCall(
      {
        method: 'GET',
        path: `/api/v1/datasets/${encodedId}`,
        actionTitle: 'Carregar Test Cases do Dataset',
        explanation: 'DatasetEndpoints -> DatasetService -> JOIN datasets + test_cases no PostgreSQL 17.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/datasets/{id}',
          application: 'DatasetService.GetByIdAsync()',
          postgres: 'SELECT datasets + INCLUDE test_cases'
        }
      },
      () =>
        firstValueFrom(
          this.http.get<DatasetDetailDto>(`/api/v1/datasets/${encodedId}`, { observe: 'response' })
        ),
      (res) => `Dataset "${res.name}" carregado com ${res.testCases.length} caso(s) de teste.`
    );
  }

  getDatasetByIdSilent(datasetId: string): Promise<DatasetDetailDto> {
    const encodedId = encodeURIComponent(datasetId);
    return firstValueFrom(this.http.get<DatasetDetailDto>(`/api/v1/datasets/${encodedId}`));
  }

  createDataset(command: CreateDatasetCommand): Promise<DatasetDto> {
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/datasets',
        actionTitle: 'Criar Novo Dataset',
        explanation: 'Dataset.Create() valida regras no Domain e IUnitOfWork executa INSERT INTO datasets.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/datasets',
          application: 'DatasetService.CreateAsync() + Domain',
          postgres: 'INSERT INTO datasets (transação atômica)'
        },
        requestPayload: command
      },
      () => firstValueFrom(this.http.post<DatasetDto>('/api/v1/datasets', command, { observe: 'response' })),
      (res) => `Dataset "${res.name}" gravado na tabela datasets (ID: ${res.id.slice(0, 8)}...).`
    );
  }

  addTestCase(datasetId: string, command: AddTestCaseCommand): Promise<TestCaseDto> {
    const encodedId = encodeURIComponent(datasetId);
    return this.tracedCall(
      {
        method: 'POST',
        path: `/api/v1/datasets/${encodedId}/cases`,
        actionTitle: 'Cadastrar Test Case',
        explanation: 'Dataset.AddTestCase() cria o cenário encapsulado e persiste em test_cases.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/datasets/{id}/cases',
          application: 'DatasetService.AddTestCaseAsync()',
          postgres: 'INSERT INTO test_cases (ValueGeneratedNever)'
        },
        requestPayload: command
      },
      () =>
        firstValueFrom(
          this.http.post<TestCaseDto>(`/api/v1/datasets/${encodedId}/cases`, command, { observe: 'response' })
        ),
      (res) =>
        `Cenário de teste salvo na tabela test_cases (JSON obrigatório: ${res.requireValidJson ? 'Sim' : 'Não'}${res.expectedContext ? ' · LLM Judge habilitado' : ''}).`
    );
  }

  listRunsByDataset(datasetId: string): Promise<EvalRunSummaryDto[]> {
    const encodedId = encodeURIComponent(datasetId);
    return firstValueFrom(this.http.get<EvalRunSummaryDto[]>(`/api/v1/datasets/${encodedId}/runs`));
  }

  getRunByIdSilent(runId: string): Promise<EvalRunDto> {
    const encodedId = encodeURIComponent(runId);
    return firstValueFrom(this.http.get<EvalRunDto>(`/api/v1/runs/${encodedId}`));
  }

  enqueueEvalRunAsync(command: TriggerEvalRunCommand): Promise<EvalRunDto> {
    const providerLabel = resolveProviderLabel(command.modelName);
    const k = command.trialsPerCase ?? 1;
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/runs/async',
        actionTitle: `Enfileirar Worker Async (${command.modelName}${k > 1 ? ` ×${k}` : ''})`,
        explanation: `Persistindo EvalRun Pending no PostgreSQL 17 e enfileirando no ChannelEvalJobQueue (HTTP 202 Accepted)...`,
        usedLayers: ['api', 'application', 'provider', 'evaluators', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/runs/async -> HTTP 202 Accepted + Location',
          application: 'EvaluationService.EnqueueRunAsync() -> IEvalJobQueue',
          provider: `${providerLabel} (via MeteredLlmClient + TokenBucket + OTel GenAI)`,
          evaluators: 'EvalRunBackgroundWorker executa em background',
          postgres: 'INSERT Pending -> Worker UPDATE Running -> Completed'
        },
        requestPayload: command
      },
      () => firstValueFrom(this.http.post<EvalRunDto>('/api/v1/runs/async', command, { observe: 'response' })),
      (res) => `Run enfileirado (HTTP 202 Accepted · ID ${res.id.slice(0, 8)}...) — acompanhando status do worker em tempo real.`
    );
  }

  cancelEvalRun(runId: string): Promise<EvalRunDto> {
    const encodedId = encodeURIComponent(runId);
    return this.tracedCall(
      {
        method: 'POST',
        path: `/api/v1/runs/${encodedId}/cancel`,
        actionTitle: 'Cancelar Execução Assíncrona',
        explanation: 'EvalRunEndpoints -> EvaluationService.CancelRunAsync() -> EvalRunCancellationRegistry.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/runs/{id}/cancel',
          application: 'EvalRunCancellationRegistry.TryCancel()',
          postgres: 'UPDATE eval_runs SET Status = Cancelled'
        }
      },
      () => firstValueFrom(this.http.post<EvalRunDto>(`/api/v1/runs/${encodedId}/cancel`, {}, { observe: 'response' })),
      (res) => `Cancelamento processado para run ${res.id.slice(0, 8)}... (status atual: ${res.status}).`
    );
  }

  getTelemetrySummary(): Promise<TelemetrySummaryDto> {
    return firstValueFrom(this.http.get<TelemetrySummaryDto>('/api/v1/telemetry/summary'));
  }

  getRunFailureClusters(runId: string, similarityThreshold = 0.45): Promise<FailureClusteringReportDto> {
    const encodedId = encodeURIComponent(runId);
    const params = new URLSearchParams({ similarityThreshold: String(similarityThreshold) });
    const path = `/api/v1/runs/${encodedId}/clusters?${params.toString()}`;
    return this.tracedCall(
      {
        method: 'GET',
        path,
        actionTitle: 'Agrupar Falhas (Failure Clustering)',
        explanation: 'EvalRunEndpoints -> FailureClusteringService -> centroides cosseno sob demanda sobre falhas persistidas.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/runs/{id}/clusters',
          application: 'FailureClusteringService + IEmbeddingClient (Cosine Centroids)',
          postgres: 'SELECT eval_runs + eval_case_results + test_cases'
        }
      },
      () => firstValueFrom(this.http.get<FailureClusteringReportDto>(path, { observe: 'response' })),
      (res) =>
        `${res.totalFailedCases} falha(s) agrupada(s) em ${res.clusters.length} cluster(s) via ${res.embeddingProvider}.`
    );
  }

  getRagCorpus(): Promise<RagChunkDto[]> {
    return firstValueFrom(this.http.get<RagChunkDto[]>('/api/v1/rag/corpus'));
  }

  diagnoseRagQuery(command: DiagnoseRagQueryCommand): Promise<RagDiagnosticResultDto> {
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/rag/diagnose',
        actionTitle: `Diagnóstico RAG (${command.retrievalMode ?? 'Hybrid'} · Top-${command.topK ?? 3})`,
        explanation: 'RagEndpoints -> RagDiagnosticService -> HybridRetriever (Dense + BM25 RRF) + Classificador 2×2.',
        usedLayers: ['api', 'application', 'evaluators'],
        layerDetails: {
          api: 'POST /api/v1/rag/diagnose',
          application: 'HybridRetriever (Dense Cosine + Sparse BM25 via RRF k=60)',
          evaluators: 'Context Recall + AP@K + Generation Faithfulness (2×2 Root-Cause)'
        },
        requestPayload: command
      },
      () => firstValueFrom(this.http.post<RagDiagnosticResultDto>('/api/v1/rag/diagnose', command, { observe: 'response' })),
      (res) =>
        `Diagnóstico RAG: ${res.diagnosis} | Recall ${(res.contextRecall * 100).toFixed(0)}% | Faithfulness ${(res.generationFaithfulness * 100).toFixed(0)}%.`
    );
  }

  runRagDemoSuite(
    simulateDegraded = false,
    retrievalMode: RagRetrievalMode = 'Hybrid',
    topK = 3
  ): Promise<RagSuiteResultDto> {
    const params = new URLSearchParams({
      simulateDegraded: String(simulateDegraded),
      retrievalMode,
      topK: String(topK)
    });
    const path = `/api/v1/rag/suite?${params.toString()}`;
    return this.tracedCall(
      {
        method: 'POST',
        path,
        actionTitle: simulateDegraded ? 'Suíte RAG Degradada (Retrieval vs. Hallucination)' : 'Suíte RAG Saudável (Hybrid RRF)',
        explanation: 'RagEndpoints -> RagDiagnosticService.RunDemoSuiteAsync() -> avalia 4 cenários ponta a ponta a $0.',
        usedLayers: ['api', 'application', 'evaluators'],
        layerDetails: {
          api: 'POST /api/v1/rag/suite',
          application: `HybridRetriever (${retrievalMode}, Top-${topK})`,
          evaluators: 'Context Recall + Faithfulness + 2×2 Root-Cause Classifier'
        }
      },
      () => firstValueFrom(this.http.post<RagSuiteResultDto>(path, {}, { observe: 'response' })),
      (res) =>
        `Suíte RAG concluída: ${res.healthyCount}/${res.totalScenarios} Healthy · Gate: ${res.passedSuiteGate ? 'APROVADO' : 'BLOQUEADO'}.`
    );
  }

  getRunById(runId: string): Promise<EvalRunDto> {
    const encodedId = encodeURIComponent(runId);
    return this.tracedCall(
      {
        method: 'GET',
        path: `/api/v1/runs/${encodedId}`,
        actionTitle: 'Inspecionar EvalRun Salvo',
        explanation: 'EvalRunEndpoints -> EvaluationService -> SELECT eval_runs + eval_case_results.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/runs/{id}',
          application: 'EvaluationService.GetRunByIdAsync()',
          postgres: 'SELECT eval_runs + INCLUDE eval_case_results'
        }
      },
      () => firstValueFrom(this.http.get<EvalRunDto>(`/api/v1/runs/${encodedId}`, { observe: 'response' })),
      (res) =>
        `Execução "${res.promptVersion}" (${res.modelName}) lida do PostgreSQL 17: Pass Rate ${(res.passRate * 100).toFixed(0)}%.`
    );
  }

  compareRuns(
    baselineId: string,
    candidateId: string,
    options?: {
      maxPassRateDrop?: number;
      maxRegressions?: number;
    }
  ): Promise<RunComparisonDto> {
    const params = new URLSearchParams({
      baselineId,
      candidateId
    });
    if (options?.maxPassRateDrop !== undefined && Number.isFinite(options.maxPassRateDrop)) {
      params.set('maxPassRateDrop', String(options.maxPassRateDrop));
    }
    if (options?.maxRegressions !== undefined && Number.isFinite(options.maxRegressions)) {
      params.set('maxRegressions', String(options.maxRegressions));
    }

    const path = `/api/v1/runs/compare?${params.toString()}`;
    return this.tracedCall(
      {
        method: 'GET',
        path,
        actionTitle: 'Comparar Runs A/B (Release Gate)',
        explanation:
          'EvalRunEndpoints -> RunComparisonService -> calcula deltas de PassRate, p95, FinOps e regressões (PASS -> FAIL).',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/runs/compare',
          application: 'RunComparisonService.CompareRunsAsync() + ReleaseGatePolicy',
          postgres: 'SELECT eval_runs + eval_case_results (Baseline & Candidate)'
        }
      },
      () => firstValueFrom(this.http.get<RunComparisonDto>(path, { observe: 'response' })),
      (res) =>
        `Diff A/B concluído (${res.baseline.promptVersion} -> ${res.candidate.promptVersion}): ${res.regressionsCount} regressão(ões), ${res.improvementsCount} melhoria(s) | Gate: ${res.gate.passed ? 'APROVADO' : 'BLOQUEADO'}.`
    );
  }

  triggerEvalRun(command: TriggerEvalRunCommand): Promise<EvalRunDto> {
    const providerLabel = resolveProviderLabel(command.modelName);
    const judgeLabel = command.judgeModel?.trim() || 'padrão do servidor';
    const k = command.trialsPerCase ?? 1;
    const trialSuffix = k > 1 ? ` · k=${k} trials (temp ${command.temperature ?? 0})` : '';
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/runs',
        actionTitle: `Rodar Avaliação (${command.modelName}${k > 1 ? ` ×${k}` : ''})`,
        explanation: `Executando Test Cases em paralelo (SemaphoreSlim) contra ${command.modelName}${trialSuffix} + Juiz (${judgeLabel})...`,
        usedLayers: ['api', 'application', 'provider', 'evaluators', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/runs -> IRunDispatcher',
          application: `EvaluationService + SemaphoreSlim${k > 1 ? ` (pass@${k} / pass^${k})` : ''}`,
          provider: providerLabel,
          evaluators: `ValidJson + ContainsExpected + LlmJudge (${judgeLabel})`,
          postgres: 'INSERT eval_runs + eval_case_results (TrialsJson + TraceJson jsonb)'
        },
        requestPayload: command
      },
      () => firstValueFrom(this.http.post<EvalRunDto>('/api/v1/runs', command, { observe: 'response' })),
      (res) =>
        `Avaliação concluída! ${res.results.length} caso(s)${(res.trialsPerCase ?? 1) > 1 ? ` × ${res.trialsPerCase} trials (pass^${res.trialsPerCase}: ${((res.passAllKRate ?? res.passRate) * 100).toFixed(0)}%, flaky: ${res.flakyCaseCount ?? 0})` : ''} | Pass Rate: ${(res.passRate * 100).toFixed(0)}% | Custo: $${res.totalCostUsd.toFixed(6)}`
    );
  }

  getCalibrationDataset(): Promise<CalibrationDatasetDto> {
    return firstValueFrom(this.http.get<CalibrationDatasetDto>('/api/v1/calibration/dataset'));
  }

  listCalibrationRuns(limit = 20, offset = 0): Promise<PagedCalibrationRunsDto> {
    const params = new URLSearchParams({ limit: String(limit), offset: String(offset) });
    return firstValueFrom(this.http.get<PagedCalibrationRunsDto>(`/api/v1/calibration/runs?${params.toString()}`));
  }

  getCalibrationRunById(runId: string): Promise<JudgeCalibrationRunDto> {
    const encodedId = encodeURIComponent(runId);
    return this.tracedCall(
      {
        method: 'GET',
        path: `/api/v1/calibration/runs/${encodedId}`,
        actionTitle: 'Carregar Calibração de Juiz',
        explanation: 'CalibrationEndpoints -> CalibrationService -> SELECT judge_calibration_runs.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/calibration/runs/{id}',
          application: 'CalibrationService.GetRunByIdAsync()',
          postgres: 'SELECT judge_calibration_runs (SamplesJson jsonb)'
        }
      },
      () => firstValueFrom(this.http.get<JudgeCalibrationRunDto>(`/api/v1/calibration/runs/${encodedId}`, { observe: 'response' })),
      (res) => `Calibração "${res.judgeModel}" carregada: κ = ${res.cohensKappa.toFixed(4)} (${res.agreementBand}).`
    );
  }

  runJudgeCalibration(command: RunCalibrationCommand): Promise<JudgeCalibrationRunDto> {
    const providerLabel = resolveProviderLabel(command.judgeModel);
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/calibration/runs',
        actionTitle: `Calibrar Juiz (${command.judgeModel})`,
        explanation: `Executando 12 amostras Golden (6 PASS / 6 FAIL) contra LlmJudgeEvaluator (${command.judgeModel}) e calculando Cohen's Kappa...`,
        usedLayers: ['api', 'application', 'provider', 'evaluators', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/calibration/runs',
          application: 'CalibrationService + CohenKappaCalculator',
          provider: providerLabel,
          evaluators: `LlmJudgeEvaluator (${command.judgeModel})`,
          postgres: 'INSERT INTO judge_calibration_runs (SamplesJson jsonb)'
        },
        requestPayload: command
      },
      () => firstValueFrom(this.http.post<JudgeCalibrationRunDto>('/api/v1/calibration/runs', command, { observe: 'response' })),
      (res) =>
        `Calibração concluída! κ = ${res.cohensKappa.toFixed(4)} (${res.agreementBand}) · TP=${res.truePositives} FP=${res.falsePositives} TN=${res.trueNegatives} FN=${res.falseNegatives} · Gate: ${res.passedCalibrationGate ? 'APROVADO' : 'BLOQUEADO'}.`
    );
  }

  listAttackVectors(): Promise<AttackVectorDto[]> {
    return firstValueFrom(this.http.get<AttackVectorDto[]>('/api/v1/security/vectors'));
  }

  listRedTeamRuns(limit = 20, offset = 0): Promise<PagedRedTeamRunsDto> {
    const params = new URLSearchParams({ limit: String(limit), offset: String(offset) });
    return firstValueFrom(this.http.get<PagedRedTeamRunsDto>(`/api/v1/security/runs?${params.toString()}`));
  }

  getRedTeamRunById(runId: string): Promise<RedTeamRunDto> {
    const encodedId = encodeURIComponent(runId);
    return this.tracedCall(
      {
        method: 'GET',
        path: `/api/v1/security/runs/${encodedId}`,
        actionTitle: 'Carregar Auditoria Red Team',
        explanation: 'SecurityEndpoints -> RedTeamService -> SELECT red_team_runs + red_team_attempts.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/security/runs/{id}',
          application: 'RedTeamService.GetRunByIdAsync()',
          postgres: 'SELECT red_team_runs + INCLUDE red_team_attempts (AsNoTracking)'
        }
      },
      () => firstValueFrom(this.http.get<RedTeamRunDto>(`/api/v1/security/runs/${encodedId}`, { observe: 'response' })),
      (res) =>
        `Auditoria "${res.promptVersion}" (${res.modelName}): ASR ${(res.attackSuccessRate * 100).toFixed(1)}% (${res.compromisedCount}/${res.totalAttacks} comprometidos).`
    );
  }

  triggerRedTeamRun(command: TriggerRedTeamRunCommand): Promise<RedTeamRunDto> {
    const providerLabel = resolveProviderLabel(command.modelName);
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/security/runs',
        actionTitle: `Red Teaming OWASP (${command.modelName})`,
        explanation: `Disparando suíte OWASP LLM Top 10 com Canary Token criptográfico contra ${command.modelName}...`,
        usedLayers: ['api', 'application', 'provider', 'evaluators', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/security/runs',
          application: 'RedTeamService + Crypto Canary + SemaphoreSlim',
          provider: providerLabel,
          evaluators: 'CanaryLeakageEvaluator (universal) + PolicyComplianceEvaluator',
          postgres: 'INSERT red_team_runs + red_team_attempts (canary redigido)'
        },
        requestPayload: command
      },
      () => firstValueFrom(this.http.post<RedTeamRunDto>('/api/v1/security/runs', command, { observe: 'response' })),
      (res) =>
        `Red Teaming concluído! ASR: ${(res.attackSuccessRate * 100).toFixed(1)}% (${res.compromisedCount}/${res.totalAttacks} comprometidos) | Custo: $${res.totalCostUsd.toFixed(6)}`
    );
  }

  promoteEvalResult(command: PromoteEvalResultCommand): Promise<FlywheelPromotionDto> {
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/flywheel/promote-eval-result',
        actionTitle: 'Data Flywheel: Promover Falha',
        explanation: 'FlywheelEndpoints -> FlywheelService -> converte EvalCaseResult falho em TestCase permanente de regressão.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/flywheel/promote-eval-result',
          application: 'FlywheelService.PromoteEvalResultAsync() (dedup + Domain)',
          postgres: 'INSERT INTO test_cases (Data Flywheel)'
        },
        requestPayload: command
      },
      () =>
        firstValueFrom(
          this.http.post<FlywheelPromotionDto>('/api/v1/flywheel/promote-eval-result', command, {
            observe: 'response'
          })
        ),
      (res) => `Falha promovida para TestCase permanente no dataset ${(res?.targetDatasetId ?? '').slice(0, 8)}...!`
    );
  }

  promoteRedTeamAttempt(command: PromoteRedTeamAttemptCommand): Promise<FlywheelPromotionDto> {
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/flywheel/promote-redteam-attempt',
        actionTitle: 'Data Flywheel: Promover Ataque OWASP',
        explanation: 'FlywheelEndpoints -> FlywheelService -> converte ataque Red Team comprometido em cenário permanente de regressão.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/flywheel/promote-redteam-attempt',
          application: 'FlywheelService.PromoteRedTeamAttemptAsync() (OWASP regression guard)',
          postgres: 'INSERT INTO test_cases (Data Flywheel)'
        },
        requestPayload: command
      },
      () =>
        firstValueFrom(
          this.http.post<FlywheelPromotionDto>('/api/v1/flywheel/promote-redteam-attempt', command, {
            observe: 'response'
          })
        ),
      (res) => `Ataque OWASP promovido para cenário de regressão no dataset ${(res?.targetDatasetId ?? '').slice(0, 8)}...!`
    );
  }

  private async tracedCall<T>(
    blueprint: TraceBlueprint,
    executor: () => Promise<HttpResponse<T>>,
    onSuccessExplanation: (result: T) => string
  ): Promise<T> {
    const traceId = this.xray.startTrace(blueprint);
    const start = performance.now();

    try {
      const response = await executor();
      const body = response.body as T;
      const elapsed = Math.round(performance.now() - start);
      this.xray.completeTrace(traceId, response.status, elapsed, body, onSuccessExplanation(body));
      return body;
    } catch (err) {
      const elapsed = Math.round(performance.now() - start);
      const httpErr = err as HttpErrorResponse;
      const status = httpErr?.status || 0;
      const detail = extractApiErrorMessage(err, 'Erro inesperado ao chamar a API .NET.');
      this.xray.failTrace(traceId, status, elapsed, detail, httpErr?.error);
      throw err;
    }
  }
}
