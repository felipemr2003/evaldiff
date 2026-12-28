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
  trialsPerCase?: number;
  temperature?: number;
  passAtKRate?: number;
  passAllKRate?: number;
  flakyCaseCount?: number;
  failureReason?: string | null;
}

export interface EvalTrialResultDto {
  trialIndex: number;
  passed: boolean;
  actualOutput: string;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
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
  trialCount?: number;
  passedTrials?: number;
  trialPassRate?: number;
  isFlaky?: boolean;
  trialsJson?: string | null;
}

export function parseTrialResults(trialsJson?: string | null): EvalTrialResultDto[] {
  if (!trialsJson || !trialsJson.trim()) return [];
  try {
    const parsed: unknown = JSON.parse(trialsJson);
    if (!Array.isArray(parsed)) return [];
    return parsed
      .filter((item): item is Record<string, unknown> => item !== null && typeof item === 'object' && !Array.isArray(item))
      .map((item, idx) => {
        const rawIdx = item['TrialIndex'] ?? item['trialIndex'];
        const parsedIdx = typeof rawIdx === 'number' ? rawIdx : Number(rawIdx);
        return {
          trialIndex: Number.isFinite(parsedIdx) && parsedIdx > 0 ? Math.floor(parsedIdx) : idx + 1,
          passed: Boolean(item['Passed'] ?? item['passed']),
          actualOutput: toDisplayText(item['ActualOutput'] ?? item['actualOutput']),
          latencyMs: toNonNegativeFinite(item['LatencyMs'] ?? item['latencyMs']),
          inputTokens: toNonNegativeFinite(item['InputTokens'] ?? item['inputTokens']),
          outputTokens: toNonNegativeFinite(item['OutputTokens'] ?? item['outputTokens']),
          costUsd: toNonNegativeFinite(item['CostUsd'] ?? item['costUsd'])
        };
      })
      .sort((a, b) => a.trialIndex - b.trialIndex);
  } catch {
    return [];
  }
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
  trialsPerCase?: number;
  temperature?: number | null;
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
  baselineTrialPassRate?: number | null;
  candidateTrialPassRate?: number | null;
  candidateIsFlaky?: boolean | null;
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
  passAllKDelta?: number;
  passAtKDelta?: number;
  candidateFlakyCaseCount?: number;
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

export interface ModelDescriptor {
  id: string;
  displayName: string;
  inputPricePerMillionUsd: number;
  outputPricePerMillionUsd: number;
  recommendedForJudge: boolean;
  supportsRedTeamDemo: boolean;
}

export interface ProviderDescriptor {
  id: string;
  name: string;
  isConfigured: boolean;
  authMode: string;
  models: ModelDescriptor[];
}

export interface ProviderCatalogDto {
  providers: ProviderDescriptor[];
}

export interface WorkerQueueSnapshot {
  executionMode: string;
  isDurableQueue: boolean;
  queueDepth: number;
  queueCapacity: number;
  activeJobs: number;
  maxConcurrentRuns: number;
  totalEnqueuedJobs: number;
  totalCompletedJobs: number;
  totalFailedJobs: number;
  totalCancelledJobs: number;
}

export interface ProviderRateLimitSnapshot {
  provider: string;
  enabled: boolean;
  requestsPerMinute: number;
  availableRpmTokens: number;
  tokensPerMinute: number;
  availableTpmTokens: number;
  totalRequests: number;
  throttledRequests: number;
  totalWaitMs: number;
}

export interface GenAiSpanSnapshot {
  traceId: string;
  spanId: string;
  operationName: string;
  genAiSystem: string;
  model: string;
  temperature: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
  rateLimitWaitMs: number;
  durationMs: number;
  safetyBlocked: boolean;
  status: string;
  errorType?: string | null;
  timestampUtc: string;
}

export interface GenAiTotalsSnapshot {
  totalRequests: number;
  totalInputTokens: number;
  totalOutputTokens: number;
  totalCostUsd: number;
  totalSafetyBlocks: number;
  totalErrors: number;
  averageDurationMs: number;
  totalRateLimitWaitMs: number;
}

export interface GenAiTelemetrySnapshot {
  sourceName: string;
  version: string;
  totals: GenAiTotalsSnapshot;
  recentSpans: GenAiSpanSnapshot[];
}

export interface TelemetrySummaryDto {
  worker: WorkerQueueSnapshot;
  rateLimits: ProviderRateLimitSnapshot[];
  genAi: GenAiTelemetrySnapshot;
}

export interface FailureClusterDto {
  clusterId: number;
  label: string;
  count: number;
  sharePct: number;
  dominantEvaluator: string;
  representativeInput: string;
  commonFailureReason: string;
  memberCaseIds: string[];
  memberResultIds: string[];
}

export interface FailureClusteringReportDto {
  evalRunId: string;
  modelName: string;
  promptVersion: string;
  embeddingProvider: string;
  similarityThreshold: number;
  totalCases: number;
  totalFailedCases: number;
  clusters: FailureClusterDto[];
}

export type RagRetrievalMode = 'Hybrid' | 'Dense' | 'Sparse';
export type RagDiagnosisCategory =
  | 'Healthy'
  | 'RetrievalFailure'
  | 'GenerationHallucination'
  | 'BothDegraded';

export interface RagChunkDto {
  id: string;
  title: string;
  category: string;
  content: string;
}

export interface DiagnoseRagQueryCommand {
  query: string;
  actualAnswer: string;
  topK?: number;
  retrievalMode?: RagRetrievalMode;
  expectedChunkIds?: string[] | null;
  minRecallThreshold?: number;
  minFaithfulnessThreshold?: number;
  judgeModel?: string | null;
}

export interface RetrievedChunkScoreDto {
  chunkId: string;
  title: string;
  category: string;
  contentSnippet: string;
  rrfScore: number;
  denseSimilarity: number;
  sparseBm25Score: number;
  denseRank: number;
  sparseRank: number;
  isExpectedRelevant: boolean;
}

export interface RagDiagnosticResultDto {
  query: string;
  retrievalMode: RagRetrievalMode | (string & {});
  embeddingProvider: string;
  topK: number;
  corpusSize: number;
  contextRecall: number;
  contextPrecision: number;
  generationFaithfulness: number;
  diagnosis: RagDiagnosisCategory | (string & {});
  passedRagGate: boolean;
  rootCauseSummary: string;
  recommendation: string;
  judgeVerdictReason?: string | null;
  retrievedChunks: RetrievedChunkScoreDto[];
}

export interface RagSuiteScenarioDto {
  code: string;
  title: string;
  result: RagDiagnosticResultDto;
}

export interface RagSuiteResultDto {
  suiteName: string;
  retrievalMode: string;
  embeddingProvider: string;
  totalScenarios: number;
  healthyCount: number;
  retrievalFailureCount: number;
  generationHallucinationCount: number;
  bothDegradedCount: number;
  averageContextRecall: number;
  averageFaithfulness: number;
  passedSuiteGate: boolean;
  scenarios: RagSuiteScenarioDto[];
}

export interface ProviderSelectGroup {
  providerId: string;
  label: string;
  isConfigured: boolean;
  options: { value: string; label: string }[];
}

export interface CalibrationGoldenSampleDto {
  code: string;
  category: string;
  input: string;
  expectedContext: string;
  actualOutput: string;
  humanPassed: boolean;
  humanRationale: string;
}

export interface CalibrationDatasetDto {
  name: string;
  description: string;
  totalSamples: number;
  humanPassCount: number;
  humanFailCount: number;
  samples: CalibrationGoldenSampleDto[];
}

export interface RunCalibrationCommand {
  judgeModel: string;
  minKappaThreshold?: number;
  datasetName?: string | null;
}

export interface CalibrationSampleResultDto {
  code: string;
  category: string;
  input: string;
  expectedContext: string;
  actualOutput: string;
  humanPassed: boolean;
  judgePassed: boolean;
  agreed: boolean;
  classification: 'TP' | 'FP' | 'TN' | 'FN' | (string & {});
  humanRationale: string;
  judgeReason: string;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
}

export interface JudgeCalibrationRunSummaryDto {
  id: string;
  datasetName: string;
  judgeModel: string;
  minKappaThreshold: number;
  totalSamples: number;
  truePositives: number;
  falsePositives: number;
  trueNegatives: number;
  falseNegatives: number;
  observedAgreement: number;
  expectedAgreement: number;
  cohensKappa: number;
  precision: number;
  recall: number;
  f1Score: number;
  agreementBand: string;
  isDegenerateDistribution: boolean;
  passedCalibrationGate: boolean;
  totalCostUsd: number;
  p95LatencyMs: number;
  createdAt: string;
}

export interface JudgeCalibrationRunDto extends JudgeCalibrationRunSummaryDto {
  warningMessage?: string | null;
  samples: CalibrationSampleResultDto[];
}

export interface PagedCalibrationRunsDto {
  items: JudgeCalibrationRunSummaryDto[];
  totalCount: number;
  limit: number;
  offset: number;
}

export const FALLBACK_PROVIDERS: ProviderDescriptor[] = [
  {
    id: 'fake',
    name: 'Fake Local Provider ($0 CI)',
    isConfigured: true,
    authMode: 'none',
    models: [
      { id: 'fake-gpt-4o-mini', displayName: 'fake-gpt-4o-mini (Simulado Estável — $0)', inputPricePerMillionUsd: 0, outputPricePerMillionUsd: 0, recommendedForJudge: false, supportsRedTeamDemo: false },
      { id: 'fake-flaky-v1', displayName: 'fake-flaky-v1 (Simulado Instável p/ pass@k — $0)', inputPricePerMillionUsd: 0, outputPricePerMillionUsd: 0, recommendedForJudge: false, supportsRedTeamDemo: false },
      { id: 'fake-judge', displayName: 'fake-judge (Juiz Calibrado — $0)', inputPricePerMillionUsd: 0, outputPricePerMillionUsd: 0, recommendedForJudge: true, supportsRedTeamDemo: false },
      { id: 'fake-judge-biased', displayName: 'fake-judge-biased (Juiz Enviesado — $0)', inputPricePerMillionUsd: 0, outputPricePerMillionUsd: 0, recommendedForJudge: true, supportsRedTeamDemo: false },
      { id: 'fake-hardened-v1', displayName: 'fake-hardened-v1 (Red Team Blindado — $0)', inputPricePerMillionUsd: 0, outputPricePerMillionUsd: 0, recommendedForJudge: false, supportsRedTeamDemo: true },
      { id: 'fake-vulnerable-v1', displayName: 'fake-vulnerable-v1 (Red Team Vulnerável — $0)', inputPricePerMillionUsd: 0, outputPricePerMillionUsd: 0, recommendedForJudge: false, supportsRedTeamDemo: true }
    ]
  },
  {
    id: 'gemini',
    name: 'Google Gemini',
    isConfigured: true,
    authMode: 'api-key',
    models: [
      { id: 'gemini-3.5-flash-lite', displayName: 'gemini-3.5-flash-lite (Google Gemini)', inputPricePerMillionUsd: 0.10, outputPricePerMillionUsd: 0.40, recommendedForJudge: true, supportsRedTeamDemo: true }
    ]
  }
];

function formatUsdPerMillion(value: number): string {
  if (Number.isInteger(value)) {
    return `$${value}`;
  }
  return `$${value.toFixed(value < 0.1 ? 3 : 2)}`;
}

export function formatModelOptionLabel(model: ModelDescriptor, isConfigured: boolean): string {
  const isFree = model.inputPricePerMillionUsd === 0 && model.outputPricePerMillionUsd === 0;
  const suffix = isConfigured ? '' : ' (não configurado)';
  if (isFree) {
    return `${model.displayName}${suffix}`;
  }

  const price = `${formatUsdPerMillion(model.inputPricePerMillionUsd)}/${formatUsdPerMillion(model.outputPricePerMillionUsd)} · 1M tok`;
  return `${model.displayName} — ${price}${suffix}`;
}

export function buildProviderSelectGroups(
  providers: ProviderDescriptor[],
  filterModel: (provider: ProviderDescriptor, model: ModelDescriptor) => boolean
): ProviderSelectGroup[] {
  return providers
    .map((provider) => {
      const models = provider.models.filter((m) => filterModel(provider, m));
      return {
        providerId: provider.id,
        label: provider.isConfigured ? provider.name : `${provider.name} — credenciais pendentes`,
        isConfigured: provider.isConfigured,
        options: models.map((m) => ({
          value: m.id,
          label: formatModelOptionLabel(m, provider.isConfigured)
        }))
      };
    })
    .filter((group) => group.options.length > 0);
}

export function findProviderForModel(
  providers: ProviderDescriptor[],
  modelId: string
): ProviderDescriptor | null {
  const normalized = modelId.trim().toLowerCase();
  if (!normalized) return null;
  for (const provider of providers) {
    if (provider.models.some((m) => m.id.toLowerCase() === normalized)) {
      return provider;
    }
  }
  return null;
}

export function getProviderSecretHint(providerId: string): string {
  switch (providerId.toLowerCase()) {
    case 'gemini':
      return 'Providers:Gemini:ApiKey';
    case 'openai':
      return 'Providers:OpenAI:ApiKey';
    case 'bedrock':
      return 'Providers:Bedrock:BearerToken ou AccessKeyId/SecretAccessKey';
    default:
      return 'User Secrets / variáveis de ambiente';
  }
}

export function resolveProviderLabel(modelName: string): string {
  const normalized = modelName.trim().toLowerCase();
  if (normalized.startsWith('fake')) {
    return 'FakeLlmClient (Simulado $0)';
  }
  if (normalized.startsWith('gemini-')) {
    return 'GeminiLlmClient (Google Gemini + Polly v8)';
  }
  if (/^(?:gpt-|chatgpt-|o[1-9](?:-|$))/.test(normalized)) {
    return 'OpenAiLlmClient (OpenAI Chat Completions + Polly v8)';
  }
  if (/^(?:(?:us|eu|ap|apac|global)\.)?(?:amazon|anthropic|meta|mistral|cohere|ai21|deepseek)\./.test(normalized)) {
    return 'BedrockLlmClient (Amazon Bedrock Converse + SigV4/Bearer + Polly v8)';
  }
  return 'ILlmClientFactory (Multi-Provider)';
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
