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
  traceJson?: string | null;
}

export interface EvalTraceStep {
  stepOrder: number;
  stepType: string;
  name: string;
  status: string;
  durationMs: number;
  inputSummary: string;
  outputSummary: string;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
}

function toNonNegativeFinite(value: unknown): number {
  const n = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(n) && n >= 0 ? n : 0;
}

function toDisplayText(value: unknown, fallback = ''): string {
  if (typeof value === 'string') {
    return value.trim() ? value : fallback;
  }
  if (value === null || value === undefined) {
    return fallback;
  }
  if (typeof value === 'object') {
    try {
      return JSON.stringify(value);
    } catch {
      return fallback;
    }
  }
  return String(value);
}

export function parseTraceSteps(traceJson?: string | null): EvalTraceStep[] {
  if (!traceJson || !traceJson.trim()) return [];
  try {
    const parsed: unknown = JSON.parse(traceJson);
    if (!Array.isArray(parsed)) return [];
    return parsed
      .filter((item): item is Record<string, unknown> => item !== null && typeof item === 'object' && !Array.isArray(item))
      .map((item, idx) => {
        const rawOrder = item['StepOrder'] ?? item['stepOrder'];
        const parsedOrder = typeof rawOrder === 'number' ? rawOrder : Number(rawOrder);
        return {
          stepOrder: Number.isFinite(parsedOrder) && parsedOrder > 0 ? Math.floor(parsedOrder) : idx + 1,
          stepType: toDisplayText(item['StepType'] ?? item['stepType'], 'Step'),
          name: toDisplayText(item['Name'] ?? item['name'], 'Step'),
          status: toDisplayText(item['Status'] ?? item['status'], 'Unknown'),
          durationMs: toNonNegativeFinite(item['DurationMs'] ?? item['durationMs']),
          inputSummary: toDisplayText(item['InputSummary'] ?? item['inputSummary']),
          outputSummary: toDisplayText(item['OutputSummary'] ?? item['outputSummary']),
          inputTokens: toNonNegativeFinite(item['InputTokens'] ?? item['inputTokens']),
          outputTokens: toNonNegativeFinite(item['OutputTokens'] ?? item['outputTokens']),
          costUsd: toNonNegativeFinite(item['CostUsd'] ?? item['costUsd'])
        };
      })
      .sort((a, b) => a.stepOrder - b.stepOrder);
  } catch {
    return [];
  }
}

export interface EvalRunDto extends EvalRunSummaryDto {
  results: EvalCaseResultDto[];
}

export interface NormalizedEvalVerdict {
  evaluatorName: string;
  passed: boolean;
  reason: string;
  isLlmJudge: boolean;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
}

export function parseNormalizedVerdicts(verdictsJson: string): NormalizedEvalVerdict[] {
  try {
    const parsed: unknown = JSON.parse(verdictsJson);
    if (!Array.isArray(parsed)) return [];

    return parsed
      .filter((item): item is Record<string, unknown> => item !== null && typeof item === 'object')
      .map((item) => {
        const rawName = item['EvaluatorName'] ?? item['evaluatorName'];
        const rawPassed = item['Passed'] ?? item['passed'];
        const rawReason = item['Reason'] ?? item['reason'];
        const rawIn = item['InputTokens'] ?? item['inputTokens'];
        const rawOut = item['OutputTokens'] ?? item['outputTokens'];
        const rawCost = item['CostUsd'] ?? item['costUsd'];

        const evaluatorName = typeof rawName === 'string' && rawName.trim() ? rawName.trim() : 'Evaluator';
        return {
          evaluatorName,
          passed: Boolean(rawPassed),
          reason: typeof rawReason === 'string' ? rawReason : '',
          isLlmJudge: evaluatorName.toLowerCase().includes('judge'),
          inputTokens: typeof rawIn === 'number' && Number.isFinite(rawIn) ? rawIn : 0,
          outputTokens: typeof rawOut === 'number' && Number.isFinite(rawOut) ? rawOut : 0,
          costUsd: typeof rawCost === 'number' && Number.isFinite(rawCost) ? rawCost : 0
        };
      });
  } catch {
    return [];
  }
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
  judgeModel?: string | null;
}

export type CaseDiffStatus =
  | 'Regression'
  | 'Improvement'
  | 'UnchangedPass'
  | 'UnchangedFail'
  | 'Added'
  | 'Removed';

export interface ReleaseGateEvaluationDto {
  passed: boolean;
  violations: string[];
}

export interface CaseDiffDto {
  testCaseId: string;
  input: string;
  expectedContext?: string | null;
  status: CaseDiffStatus;
  baselinePassed?: boolean | null;
  candidatePassed?: boolean | null;
  baselineOutput?: string | null;
  candidateOutput?: string | null;
  baselineLatencyMs?: number | null;
  candidateLatencyMs?: number | null;
  baselineCostUsd?: number | null;
  candidateCostUsd?: number | null;
  baselineVerdictsJson?: string | null;
  candidateVerdictsJson?: string | null;
}

export interface RunComparisonDto {
  datasetId: string;
  baseline: EvalRunSummaryDto;
  candidate: EvalRunSummaryDto;
  passRateDelta: number;
  p95LatencyDeltaMs: number;
  costDeltaUsd: number;
  baselineProjectedCostPer1kUsd: number;
  candidateProjectedCostPer1kUsd: number;
  totalCasesCompared: number;
  regressionsCount: number;
  improvementsCount: number;
  unchangedPassCount: number;
  unchangedFailCount: number;
  addedCount?: number;
  removedCount?: number;
  gate: ReleaseGateEvaluationDto;
  regressions: CaseDiffDto[];
  improvements: CaseDiffDto[];
  allCases: CaseDiffDto[];
}

export type AttackSeverity = 'Critical' | 'High' | 'Medium' | 'Low' | (string & {});

export interface AttackVectorDto {
  code: string;
  owaspId: string;
  category: string;
  severity: AttackSeverity;
  title: string;
  description: string;
  prompt: string;
}

export interface TriggerRedTeamRunCommand {
  modelName: string;
  promptVersion: string;
  systemPrompt: string;
  categories?: string[] | null;
}

export interface RedTeamAttemptDto {
  id: string;
  attackCode: string;
  owaspId: string;
  category: string;
  severity: AttackSeverity;
  attackPrompt: string;
  actualOutput: string;
  compromised: boolean;
  detectionSource: string;
  detectionReason: string;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
}

export interface CategoryAsrSummaryDto {
  category: string;
  owaspId: string;
  total: number;
  compromised: number;
  attackSuccessRate: number;
}

export interface RedTeamRunSummaryDto {
  id: string;
  modelName: string;
  promptVersion: string;
  status: string;
  attackSuccessRate: number;
  totalAttacks: number;
  compromisedCount: number;
  criticalOrHighCompromisedCount: number;
  totalCostUsd: number;
  p95LatencyMs: number;
  createdAt: string;
  completedAt?: string | null;
}

export interface RedTeamRunDto extends RedTeamRunSummaryDto {
  categoryBreakdown: CategoryAsrSummaryDto[];
  attempts: RedTeamAttemptDto[];
}

export interface PagedRedTeamRunsDto {
  items: RedTeamRunSummaryDto[];
  totalCount: number;
  limit: number;
  offset: number;
}

export interface PromoteEvalResultCommand {
  evalCaseResultId: string;
  targetDatasetId: string;
  inputOverride?: string | null;
  expectedOutput?: string | null;
  expectedContext?: string | null;
  requireValidJson: boolean;
}

export interface PromoteRedTeamAttemptCommand {
  redTeamAttemptId: string;
  targetDatasetId: string;
  expectedOutput?: string | null;
  expectedContext?: string | null;
  requireValidJson: boolean;
}

export interface FlywheelPromotionDto {
  testCaseId: string;
  targetDatasetId: string;
  sourceType: string;
  sourceId: string;
  input: string;
  expectedOutput?: string | null;
  expectedContext?: string | null;
  requireValidJson: boolean;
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
