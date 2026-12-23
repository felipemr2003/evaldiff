import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  AddTestCaseCommand,
  CreateDatasetCommand,
  DatasetDetailDto,
  DatasetDto,
  EvalRunDto,
  EvalRunSummaryDto,
  TestCaseDto,
  TriggerEvalRunCommand
} from '../models/evaldiff.models';
import { PipelineXrayService, TraceBlueprint } from './pipeline-xray.service';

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
      () => firstValueFrom(this.http.get<DatasetDto[]>('/api/v1/datasets')),
      200,
      (res) => `Carregou ${res.length} dataset(s) persistido(s) na tabela datasets do PostgreSQL 17.`
    );
  }

  getDatasetById(datasetId: string): Promise<DatasetDetailDto> {
    return this.tracedCall(
      {
        method: 'GET',
        path: `/api/v1/datasets/${datasetId}`,
        actionTitle: 'Carregar Test Cases do Dataset',
        explanation: 'DatasetEndpoints -> DatasetService -> JOIN datasets + test_cases no PostgreSQL 17.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/datasets/{id}',
          application: 'DatasetService.GetByIdAsync()',
          postgres: 'SELECT datasets + INCLUDE test_cases'
        }
      },
      () => firstValueFrom(this.http.get<DatasetDetailDto>(`/api/v1/datasets/${datasetId}`)),
      200,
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
      () => firstValueFrom(this.http.post<DatasetDto>('/api/v1/datasets', command)),
      201,
      (res) => `Dataset "${res.name}" gravado na tabela datasets (ID: ${res.id.slice(0, 8)}...).`
    );
  }

  addTestCase(datasetId: string, command: AddTestCaseCommand): Promise<TestCaseDto> {
    return this.tracedCall(
      {
        method: 'POST',
        path: `/api/v1/datasets/${datasetId}/cases`,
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
      () => firstValueFrom(this.http.post<TestCaseDto>(`/api/v1/datasets/${datasetId}/cases`, command)),
      201,
      (res) => `Cenário de teste salvo na tabela test_cases (JSON obrigatório: ${res.requireValidJson ? 'Sim' : 'Não'}).`
    );
  }

  listRunsByDataset(datasetId: string): Promise<EvalRunSummaryDto[]> {
    return firstValueFrom(this.http.get<EvalRunSummaryDto[]>(`/api/v1/datasets/${datasetId}/runs`));
  }

  getRunById(runId: string): Promise<EvalRunDto> {
    return this.tracedCall(
      {
        method: 'GET',
        path: `/api/v1/runs/${runId}`,
        actionTitle: 'Inspecionar EvalRun Salvo',
        explanation: 'EvalRunEndpoints -> EvaluationService -> SELECT eval_runs + eval_case_results.',
        usedLayers: ['api', 'application', 'postgres'],
        layerDetails: {
          api: 'GET /api/v1/runs/{id}',
          application: 'EvaluationService.GetRunByIdAsync()',
          postgres: 'SELECT eval_runs + INCLUDE eval_case_results'
        }
      },
      () => firstValueFrom(this.http.get<EvalRunDto>(`/api/v1/runs/${runId}`)),
      200,
      (res) =>
        `Execução "${res.promptVersion}" (${res.modelName}) lida do PostgreSQL 17: Pass Rate ${(res.passRate * 100).toFixed(0)}%.`
    );
  }

  triggerEvalRun(command: TriggerEvalRunCommand): Promise<EvalRunDto> {
    const isGemini = command.modelName.toLowerCase().startsWith('gemini-');
    return this.tracedCall(
      {
        method: 'POST',
        path: '/api/v1/runs',
        actionTitle: `Rodar Avaliação (${command.modelName})`,
        explanation: `Executando todos os Test Cases em paralelo (SemaphoreSlim) contra ${command.modelName}...`,
        usedLayers: ['api', 'application', 'provider', 'evaluators', 'postgres'],
        layerDetails: {
          api: 'POST /api/v1/runs -> IRunDispatcher',
          application: 'EvaluationService + SemaphoreSlim(5)',
          provider: isGemini ? 'GeminiLlmClient (API Real + Polly v8)' : 'FakeLlmClient (Simulado $0)',
          evaluators: 'ValidJson + ContainsExpected',
          postgres: 'INSERT eval_runs + eval_case_results (jsonb)'
        },
        requestPayload: command
      },
      () => firstValueFrom(this.http.post<EvalRunDto>('/api/v1/runs', command)),
      201,
      (res) =>
        `Avaliação concluída! ${res.results.length} caso(s) executados em ${res.modelName} | Pass Rate: ${(res.passRate * 100).toFixed(0)}% | Custo: $${res.totalCostUsd.toFixed(6)} | Gravado no PostgreSQL 17.`
    );
  }

  private async tracedCall<T>(
    blueprint: TraceBlueprint,
    executor: () => Promise<T>,
    successStatus: number,
    onSuccessExplanation: (result: T) => string
  ): Promise<T> {
    const traceId = this.xray.startTrace(blueprint);
    const start = performance.now();

    try {
      const result = await executor();
      const elapsed = Math.round(performance.now() - start);
      this.xray.completeTrace(traceId, successStatus, elapsed, result, onSuccessExplanation(result));
      return result;
    } catch (err) {
      const elapsed = Math.round(performance.now() - start);
      const httpErr = err as HttpErrorResponse;
      const status = httpErr?.status || 0;
      const detail =
        httpErr?.error?.detail ||
        httpErr?.error?.title ||
        httpErr?.message ||
        'Erro inesperado ao chamar a API .NET.';
      this.xray.failTrace(traceId, status, elapsed, detail, httpErr?.error);
      throw err;
    }
  }
}
