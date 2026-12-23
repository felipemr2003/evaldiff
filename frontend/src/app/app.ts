import { CommonModule } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  DatasetDetailDto,
  DatasetDto,
  EvalRunDto,
  EvalRunSummaryDto,
  EvalVerdict
} from './core/models/evaldiff.models';
import { EvalDiffApiService } from './core/services/evaldiff-api.service';
import { PipelineXrayComponent } from './features/pipeline-xray/pipeline-xray.component';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [CommonModule, FormsModule, PipelineXrayComponent],
  templateUrl: './app.html',
  styleUrl: './app.css'
})
export class App implements OnInit {
  private readonly api = inject(EvalDiffApiService);

  readonly apiHealthy = signal<boolean | null>(null);
  readonly datasets = signal<DatasetDto[]>([]);
  readonly selectedDataset = signal<DatasetDetailDto | null>(null);
  readonly runs = signal<EvalRunSummaryDto[]>([]);
  readonly selectedRun = signal<EvalRunDto | null>(null);

  readonly isLoadingInitial = signal(false);
  readonly isSavingDataset = signal(false);
  readonly isSavingCase = signal(false);
  readonly isRunningEval = signal(false);
  readonly errorBanner = signal<string | null>(null);

  readonly showNewDatasetForm = signal(false);
  readonly showNewCaseForm = signal(false);

  // New Dataset form
  newDatasetName = '';
  newDatasetDescription = '';

  // New TestCase form
  newCaseInput = '';
  newCaseExpectedOutput = '';
  newCaseExpectedContext = '';
  newCaseRequireJson = true;

  // Trigger EvalRun form
  selectedModel = 'gemini-3.5-flash-lite';
  promptVersion = 'v1.0.0';
  systemPrompt =
    "You are a helpful customer support assistant. Return ONLY raw valid JSON (no markdown fences) with a single field 'answer'.";

  readonly availableModels = [
    { value: 'gemini-3.5-flash-lite', label: 'gemini-3.5-flash-lite (Google Gemini Real — Free Tier)' },
    { value: 'fake-gpt-4o-mini', label: 'fake-gpt-4o-mini (Simulado Local — $0 instantâneo)' }
  ];

  readonly testCaseMap = computed(() => {
    const map = new Map<string, string>();
    for (const tc of this.selectedDataset()?.testCases ?? []) {
      map.set(tc.id, tc.input);
    }
    return map;
  });

  async ngOnInit(): Promise<void> {
    await this.refreshAll();
  }

  async refreshAll(): Promise<void> {
    this.isLoadingInitial.set(true);
    this.errorBanner.set(null);

    try {
      const healthy = await this.api.checkHealth();
      this.apiHealthy.set(healthy);
      if (!healthy) {
        this.errorBanner.set(
          'API .NET 10 (localhost:5026) está offline. Suba EvalDiff.Api para testar ao vivo.'
        );
        return;
      }

      const list = await this.api.listDatasets();
      this.datasets.set(list);

      const currentId = this.selectedDataset()?.id;
      const targetId =
        currentId && list.some((d) => d.id === currentId) ? currentId : list[0]?.id ?? null;

      if (targetId) {
        await this.selectDataset(targetId);
      } else {
        this.selectedDataset.set(null);
        this.runs.set([]);
        this.selectedRun.set(null);
      }
    } catch {
      this.errorBanner.set('Não foi possível carregar os dados da API.');
    } finally {
      this.isLoadingInitial.set(false);
    }
  }

  async selectDataset(datasetId: string): Promise<void> {
    this.errorBanner.set(null);
    try {
      const [detail, runList] = await Promise.all([
        this.api.getDatasetById(datasetId),
        this.api.listRunsByDataset(datasetId)
      ]);
      this.selectedDataset.set(detail);
      this.runs.set(runList);

      if (runList.length > 0) {
        await this.selectRun(runList[0].id);
      } else {
        this.selectedRun.set(null);
      }
    } catch {
      this.errorBanner.set('Erro ao carregar detalhes do dataset.');
    }
  }

  async createDataset(): Promise<void> {
    if (!this.newDatasetName.trim()) return;
    this.isSavingDataset.set(true);
    this.errorBanner.set(null);

    try {
      const created = await this.api.createDataset({
        name: this.newDatasetName.trim(),
        description: this.newDatasetDescription.trim()
      });

      this.datasets.update((list) => [created, ...list]);
      this.newDatasetName = '';
      this.newDatasetDescription = '';
      this.showNewDatasetForm.set(false);
      await this.selectDataset(created.id);
    } catch {
      this.errorBanner.set('Erro ao criar dataset. Veja detalhes no Raio-X acima.');
    } finally {
      this.isSavingDataset.set(false);
    }
  }

  async addTestCase(): Promise<void> {
    const dataset = this.selectedDataset();
    if (!dataset || !this.newCaseInput.trim()) return;

    this.isSavingCase.set(true);
    this.errorBanner.set(null);

    try {
      const created = await this.api.addTestCase(dataset.id, {
        input: this.newCaseInput.trim(),
        expectedOutput: this.newCaseExpectedOutput.trim() || null,
        expectedContext: this.newCaseExpectedContext.trim() || null,
        requireValidJson: this.newCaseRequireJson
      });

      this.selectedDataset.update((curr) =>
        curr ? { ...curr, testCases: [...curr.testCases, created] } : curr
      );

      this.newCaseInput = '';
      this.newCaseExpectedOutput = '';
      this.newCaseExpectedContext = '';
      this.newCaseRequireJson = true;
      this.showNewCaseForm.set(false);
    } catch {
      this.errorBanner.set('Erro ao cadastrar Test Case. Veja detalhes no Raio-X acima.');
    } finally {
      this.isSavingCase.set(false);
    }
  }

  async runEvaluation(): Promise<void> {
    const dataset = this.selectedDataset();
    if (!dataset || dataset.testCases.length === 0) return;

    this.isRunningEval.set(true);
    this.errorBanner.set(null);

    try {
      const run = await this.api.triggerEvalRun({
        datasetId: dataset.id,
        modelName: this.selectedModel,
        promptVersion: this.promptVersion.trim() || 'v1.0.0',
        systemPrompt: this.systemPrompt
      });

      this.selectedRun.set(run);
      const updatedRuns = await this.api.listRunsByDataset(dataset.id);
      this.runs.set(updatedRuns);
    } catch {
      this.errorBanner.set(
        'Falha na execução da avaliação. Clique em "{ } Ver Request / Response" no Raio-X acima para ver o motivo exato.'
      );
      const updatedRuns = await this.api.listRunsByDataset(dataset.id).catch(() => []);
      this.runs.set(updatedRuns);
    } finally {
      this.isRunningEval.set(false);
    }
  }

  async selectRun(runId: string): Promise<void> {
    this.errorBanner.set(null);
    try {
      const detail = await this.api.getRunById(runId);
      this.selectedRun.set(detail);
    } catch {
      this.errorBanner.set('Erro ao carregar detalhes da execução.');
    }
  }

  parseVerdicts(verdictsJson: string): EvalVerdict[] {
    try {
      const parsed = JSON.parse(verdictsJson);
      return Array.isArray(parsed) ? parsed : [];
    } catch {
      return [];
    }
  }

  prettyOutput(raw: string): string {
    try {
      return JSON.stringify(JSON.parse(raw), null, 2);
    } catch {
      return raw;
    }
  }

  formatPercent(rate: number): string {
    return `${Math.round(rate * 100)}%`;
  }

  formatUsd(cost: number): string {
    return `$${cost.toFixed(6)}`;
  }
}
