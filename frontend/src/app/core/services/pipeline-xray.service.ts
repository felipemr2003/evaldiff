import { Injectable, signal } from '@angular/core';
import { LayerStageId, LayerStatus, PipelineStageState, TraceEvent } from '../models/evaldiff.models';

export interface TraceBlueprint {
  method: 'GET' | 'POST';
  path: string;
  actionTitle: string;
  explanation: string;
  usedLayers: LayerStageId[];
  layerDetails?: Partial<Record<LayerStageId, string>>;
  requestPayload?: unknown;
}

@Injectable({ providedIn: 'root' })
export class PipelineXrayService {
  readonly history = signal<TraceEvent[]>([]);
  readonly selectedTrace = signal<TraceEvent | null>(null);

  startTrace(blueprint: TraceBlueprint): string {
    const id = this.generateTraceId();
    const stages = this.buildStages(blueprint.usedLayers, 'active', blueprint.layerDetails);

    const event: TraceEvent = {
      id,
      timestamp: new Date(),
      method: blueprint.method,
      path: blueprint.path,
      actionTitle: blueprint.actionTitle,
      explanation: blueprint.explanation,
      outcome: 'running',
      requestPayload: blueprint.requestPayload,
      stages
    };

    this.history.update((items) => [event, ...items].slice(0, 8));
    this.selectedTrace.set(event);
    return id;
  }

  completeTrace(
    id: string,
    statusCode: number,
    durationMs: number,
    responsePayload: unknown,
    finalExplanation?: string
  ): void {
    this.updateTrace(id, (trace) => ({
      ...trace,
      statusCode,
      durationMs,
      outcome: 'success',
      explanation: finalExplanation ?? trace.explanation,
      responsePayload,
      stages: trace.stages.map((stage) => ({
        ...stage,
        status: stage.status === 'skipped' ? 'skipped' : 'done'
      }))
    }));
  }

  failTrace(id: string, statusCode: number, durationMs: number, errorMessage: string, responsePayload?: unknown): void {
    this.updateTrace(id, (trace) => ({
      ...trace,
      statusCode,
      durationMs,
      outcome: 'error',
      errorMessage,
      responsePayload,
      stages: trace.stages.map((stage) => ({
        ...stage,
        status: stage.status === 'skipped' ? 'skipped' : 'error'
      }))
    }));
  }

  selectTrace(trace: TraceEvent): void {
    this.selectedTrace.set(trace);
  }

  private generateTraceId(): string {
    if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
      return crypto.randomUUID();
    }
    return `trace-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
  }

  private updateTrace(id: string, updater: (trace: TraceEvent) => TraceEvent): void {
    let updatedRef: TraceEvent | null = null;
    this.history.update((items) =>
      items.map((item) => {
        if (item.id !== id) return item;
        updatedRef = updater(item);
        return updatedRef;
      })
    );
    if (updatedRef && this.selectedTrace()?.id === id) {
      this.selectedTrace.set(updatedRef);
    }
  }

  private buildStages(
    usedLayers: LayerStageId[],
    activeState: LayerStatus,
    details?: Partial<Record<LayerStageId, string>>
  ): PipelineStageState[] {
    const base: Array<{ id: LayerStageId; stepNumber: number; title: string; subtitle: string; defaultDetail: string }> = [
      {
        id: 'api',
        stepNumber: 1,
        title: 'Minimal API',
        subtitle: 'EvalDiff.Api (.NET 10)',
        defaultDetail: 'IEndpointModule recebe HTTP e valida contrato'
      },
      {
        id: 'application',
        stepNumber: 2,
        title: 'Application',
        subtitle: 'EvalDiff.Application',
        defaultDetail: 'Orquestra regras e entidade no Domain'
      },
      {
        id: 'provider',
        stepNumber: 3,
        title: 'LLM Provider',
        subtitle: 'ILlmClient + Polly v8',
        defaultDetail: 'Não utilizado nesta rota'
      },
      {
        id: 'evaluators',
        stepNumber: 4,
        title: 'Evaluators',
        subtitle: 'Strategy Pattern',
        defaultDetail: 'Não utilizado nesta rota'
      },
      {
        id: 'postgres',
        stepNumber: 5,
        title: 'PostgreSQL 17',
        subtitle: 'EF Core + IUnitOfWork',
        defaultDetail: 'Não utilizado nesta rota'
      }
    ];

    return base.map((item) => {
      const isUsed = usedLayers.includes(item.id);
      return {
        id: item.id,
        stepNumber: item.stepNumber,
        title: item.title,
        subtitle: item.subtitle,
        detail: details?.[item.id] ?? item.defaultDetail,
        status: isUsed ? activeState : 'skipped'
      };
    });
  }
}
