import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  AddTestCaseCommand,
  CreateDatasetCommand,
  DatasetDetailDto,
  DatasetDto,
  EvalRunDto,
  EvalRunSummaryDto,
  RunComparisonDto,
  TestCaseDto,
  TriggerEvalRunCommand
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
    const isGemini = command.modelName.toLowerCase().startsWith('gemini-');
    const judgeLabel = command.judgeModel?.trim() || 'padrão do servidor';
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/runs',
        actionTitle: `Rodar Avaliação (${command.modelName})`,
        explanation: `Executando todos os Test Cases em paralelo (SemaphoreSlim) contra ${command.modelName} + Juiz (${judgeLabel})...`,
        usedLayers: ['api', 'application', 'provider', 'evaluators', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/runs -> IRunDispatcher',
          application: 'EvaluationService + SemaphoreSlim(5)',
          provider: isGemini ? 'GeminiLlmClient (API Real + Polly v8)' : 'FakeLlmClient (Simulado $0)',
          evaluators: `ValidJson + ContainsExpected + LlmJudge (${judgeLabel})`,
          postgres: 'INSERT eval_runs + eval_case_results (jsonb)'
        },
        requestPayload: command
      },
      () => firstValueFrom(this.http.post<EvalRunDto>('/api/v1/runs', command, { observe: 'response' })),
      (res) =>
        `Avaliação concluída! ${res.results.length} caso(s) executados em ${res.modelName} | Pass Rate: ${(res.passRate * 100).toFixed(0)}% | Custo: $${res.totalCostUsd.toFixed(6)} | Gravado no PostgreSQL 17.`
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
