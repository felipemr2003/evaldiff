export interface DatasetDto {
  id: string;
  name: string;
  description: string;
  createdAt: string;
}

export interface TestCaseDto {
  id: string;
  datasetId: string;
  input: string;
  expectedOutput?: string | null;
  expectedContext?: string | null;
  requireValidJson: boolean;
}

export interface DatasetDetailDto extends DatasetDto {
  testCases: TestCaseDto[];
}

export interface EvalRunSummaryDto {
  id: string;
  datasetId: string;
  modelName: string;
  promptVersion: string;
  status: string;
  passRate: number;
  totalCostUsd: number;
  p95LatencyMs: number;
  createdAt: string;
  completedAt?: string | null;
}

export interface EvalCaseResultDto {
  id: string;
  testCaseId: string;
  actualOutput: string;
  passed: boolean;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
  verdictsJson: string;
}

export interface EvalRunDto extends EvalRunSummaryDto {
  results: EvalCaseResultDto[];
}

export interface EvalVerdict {
  EvaluatorName: string;
  Passed: boolean;
  Reason: string;
}

export interface CreateDatasetCommand {
  name: string;
  description?: string;
}

export interface AddTestCaseCommand {
  input: string;
  expectedOutput?: string | null;
  expectedContext?: string | null;
  requireValidJson: boolean;
}

export interface TriggerEvalRunCommand {
  datasetId: string;
  modelName: string;
  promptVersion: string;
  systemPrompt: string;
}

export type LayerStageId = 'api' | 'application' | 'provider' | 'evaluators' | 'postgres';
export type LayerStatus = 'idle' | 'active' | 'done' | 'skipped' | 'error';

export interface PipelineStageState {
  id: LayerStageId;
  stepNumber: number;
  title: string;
  subtitle: string;
  detail: string;
  status: LayerStatus;
}

export interface TraceEvent {
  id: string;
  timestamp: Date;
  method: 'GET' | 'POST';
  path: string;
  actionTitle: string;
  explanation: string;
  statusCode?: number;
  durationMs?: number;
  outcome: 'running' | 'success' | 'error';
  requestPayload?: unknown;
  responsePayload?: unknown;
  errorMessage?: string;
  stages: PipelineStageState[];
}
