using System.Text.RegularExpressions;
using EvalDiff.Application.Embeddings;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Application.Providers;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;

namespace EvalDiff.Application.Rag;

/// <summary>
/// Evaluates RAG pipelines using Hybrid Retrieval (Dense Cosine + Sparse Okapi BM25 via RRF)
/// and classifies root causes into RetrievalFailure vs GenerationHallucination vs BothDegraded vs Healthy.
/// </summary>
public sealed partial class RagDiagnosticService(
    IEmbeddingClient embeddingClient,
    ILlmClientFactory? llmClientFactory = null,
    IEnumerable<IEvaluator>? evaluators = null) : IRagDiagnosticService
{
    private const int MaxCustomChunks = 100;
    private const int MaxChunkContentChars = 4_000;
    private const int MaxChunkIdChars = 64;
    private const int MaxChunkTitleChars = 256;
    private const int MaxChunkCategoryChars = 64;
    private const int MaxExpectedChunkIds = 50;
    private const int MaxJudgeContextChars = 16_000;

    private readonly IEvaluator? _judgeEvaluator = evaluators?.FirstOrDefault(e => e.Name == "LlmJudge");

    [GeneratedRegex(@"\b\d+\b", RegexOptions.CultureInvariant)]
    private static partial Regex WholeNumberRegex();

    public IReadOnlyList<RagChunkDto> GetBuiltInCorpus() => RagCorpusCatalog.BuiltInChunks;

    public async Task<Result<RagDiagnosticResultDto>> DiagnoseAsync(
        DiagnoseRagQueryCommand command,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command.Query))
        {
            return Result.Failure<RagDiagnosticResultDto>(
                Error.Validation("Rag.EmptyQuery", "Query is required for RAG diagnostics."));
        }

        if (command.Query.Length > 4_000 || (command.ActualAnswer?.Length ?? 0) > 16_000)
        {
            return Result.Failure<RagDiagnosticResultDto>(
                Error.Validation("Rag.InputTooLarge", "Query or ActualAnswer exceeds maximum allowed length."));
        }

        if (command.TopK is < 1 or > 20)
        {
            return Result.Failure<RagDiagnosticResultDto>(
                Error.Validation("Rag.InvalidTopK", "TopK must be between 1 and 20."));
        }

        if (!double.IsFinite(command.MinRecallThreshold) || command.MinRecallThreshold is < 0.0 or > 1.0 ||
            !double.IsFinite(command.MinFaithfulnessThreshold) || command.MinFaithfulnessThreshold is < 0.0 or > 1.0)
        {
            return Result.Failure<RagDiagnosticResultDto>(
                Error.Validation("Rag.InvalidThreshold", "Recall and Faithfulness thresholds must be between 0.0 and 1.0."));
        }

        if (!Enum.TryParse<RagRetrievalMode>(command.RetrievalMode?.Trim(), ignoreCase: true, out var mode) ||
            !Enum.IsDefined(mode))
        {
            return Result.Failure<RagDiagnosticResultDto>(
                Error.Validation("Rag.InvalidRetrievalMode", "RetrievalMode must be Hybrid, Dense, or Sparse."));
        }

        if (command.ExpectedChunkIds is { Count: > MaxExpectedChunkIds })
        {
            return Result.Failure<RagDiagnosticResultDto>(
                Error.Validation("Rag.TooManyExpectedChunkIds", $"ExpectedChunkIds must not exceed {MaxExpectedChunkIds} items."));
        }

        if (command.ExpectedChunkIds is not null && command.ExpectedChunkIds.Any(id => (id?.Length ?? 0) > MaxChunkIdChars))
        {
            return Result.Failure<RagDiagnosticResultDto>(
                Error.Validation("Rag.ExpectedChunkIdTooLong", $"Each ExpectedChunkId must not exceed {MaxChunkIdChars} characters."));
        }

        IReadOnlyList<RagChunkDto> corpus;
        if (command.CustomChunks is { Count: > 0 })
        {
            if (command.CustomChunks.Count > MaxCustomChunks)
            {
                return Result.Failure<RagDiagnosticResultDto>(
                    Error.Validation("Rag.TooManyChunks", $"CustomChunks must not exceed {MaxCustomChunks} items."));
            }

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var normalizedChunks = new List<RagChunkDto>(command.CustomChunks.Count);
            foreach (var c in command.CustomChunks)
            {
                if (c is null || string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.Content))
                {
                    return Result.Failure<RagDiagnosticResultDto>(
                        Error.Validation("Rag.InvalidChunk", "Every custom chunk must specify non-empty Id and Content."));
                }

                var trimmedId = c.Id.Trim();
                if (trimmedId.Length > MaxChunkIdChars)
                {
                    return Result.Failure<RagDiagnosticResultDto>(
                        Error.Validation("Rag.ChunkIdTooLong", $"Each chunk Id must not exceed {MaxChunkIdChars} characters."));
                }

                if (!seenIds.Add(trimmedId))
                {
                    return Result.Failure<RagDiagnosticResultDto>(
                        Error.Validation("Rag.DuplicateChunkId", $"Duplicate chunk Id '{trimmedId}' detected in CustomChunks."));
                }

                var safeTitle = c.Title?.Trim() ?? string.Empty;
                var safeCategory = c.Category?.Trim() ?? string.Empty;
                if (safeTitle.Length > MaxChunkTitleChars || safeCategory.Length > MaxChunkCategoryChars)
                {
                    return Result.Failure<RagDiagnosticResultDto>(
                        Error.Validation("Rag.ChunkMetadataTooLong", $"Chunk Title (max {MaxChunkTitleChars}) or Category (max {MaxChunkCategoryChars}) exceeds allowed length."));
                }

                if (c.Content.Length > MaxChunkContentChars)
                {
                    return Result.Failure<RagDiagnosticResultDto>(
                        Error.Validation("Rag.ChunkTooLarge", $"Each chunk content must not exceed {MaxChunkContentChars} characters."));
                }

                normalizedChunks.Add(new RagChunkDto(trimmedId, safeTitle, safeCategory, c.Content));
            }

            corpus = normalizedChunks;
        }
        else
        {
            corpus = RagCorpusCatalog.BuiltInChunks;
        }

        var judgeModel = command.JudgeModel?.Trim();
        if (!string.IsNullOrWhiteSpace(judgeModel) && llmClientFactory is not null)
        {
            var clientRes = llmClientFactory.Resolve(judgeModel);
            if (clientRes.IsFailure)
            {
                return Result.Failure<RagDiagnosticResultDto>(clientRes.Error);
            }
        }

        try
        {
            var result = await DiagnoseCoreAsync(
                command.Query.Trim(),
                command.ActualAnswer ?? string.Empty,
                corpus,
                command.TopK,
                mode,
                command.ExpectedChunkIds,
                command.MinRecallThreshold,
                command.MinFaithfulnessThreshold,
                judgeModel,
                cancellationToken);

            return Result.Success(result);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Result.Failure<RagDiagnosticResultDto>(
                Error.Failure("Rag.ProviderFailed", $"Embedding or Judge provider failed during RAG diagnostics: {ex.Message}"));
        }
    }

    public async Task<RagSuiteResultDto> RunDemoSuiteAsync(
        bool simulateDegraded = false,
        string retrievalMode = "Hybrid",
        int topK = 3,
        CancellationToken cancellationToken = default)
    {
        var mode = Enum.TryParse<RagRetrievalMode>(retrievalMode, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : RagRetrievalMode.Hybrid;

        var clampedTopK = Math.Clamp(topK, 1, 10);
        var scenarioResults = new List<RagSuiteScenarioDto>(RagCorpusCatalog.DemoScenarios.Count);

        foreach (var scenario in RagCorpusCatalog.DemoScenarios)
        {
            var corpus = simulateDegraded && scenario.DegradedCustomCorpus is not null
                ? scenario.DegradedCustomCorpus
                : RagCorpusCatalog.BuiltInChunks;
            var answer = simulateDegraded ? scenario.DegradedAnswer : scenario.HealthyAnswer;

            var diag = await DiagnoseCoreAsync(
                scenario.Query,
                answer,
                corpus,
                clampedTopK,
                mode,
                scenario.ExpectedChunkIds,
                minRecall: 0.50,
                minFaithfulness: 0.50,
                judgeModel: null,
                cancellationToken);

            scenarioResults.Add(new RagSuiteScenarioDto(scenario.Code, scenario.Title, diag));
        }

        var healthy = scenarioResults.Count(s => s.Result.Diagnosis == nameof(RagDiagnosisCategory.Healthy));
        var retrievalFailures = scenarioResults.Count(s => s.Result.Diagnosis == nameof(RagDiagnosisCategory.RetrievalFailure));
        var genHallucinations = scenarioResults.Count(s => s.Result.Diagnosis == nameof(RagDiagnosisCategory.GenerationHallucination));
        var bothDegraded = scenarioResults.Count(s => s.Result.Diagnosis == nameof(RagDiagnosisCategory.BothDegraded));

        return new RagSuiteResultDto(
            SuiteName: simulateDegraded
                ? "EvalDiff RAG Diagnostic Suite (Simulated Retrieval & Hallucination Failures)"
                : "EvalDiff RAG Diagnostic Suite (Hybrid RRF Grounded Baseline)",
            RetrievalMode: mode.ToString(),
            EmbeddingProvider: embeddingClient.ProviderName,
            TotalScenarios: scenarioResults.Count,
            HealthyCount: healthy,
            RetrievalFailureCount: retrievalFailures,
            GenerationHallucinationCount: genHallucinations,
            BothDegradedCount: bothDegraded,
            AverageContextRecall: Math.Round(scenarioResults.Average(s => s.Result.ContextRecall), 4),
            AverageFaithfulness: Math.Round(scenarioResults.Average(s => s.Result.GenerationFaithfulness), 4),
            PassedSuiteGate: healthy == scenarioResults.Count,
            Scenarios: scenarioResults);
    }

    private async Task<RagDiagnosticResultDto> DiagnoseCoreAsync(
        string query,
        string actualAnswer,
        IReadOnlyList<RagChunkDto> corpus,
        int topK,
        RagRetrievalMode mode,
        IReadOnlyList<string>? expectedChunkIds,
        double minRecall,
        double minFaithfulness,
        string? judgeModel,
        CancellationToken cancellationToken)
    {
        var expectedSet = expectedChunkIds is { Count: > 0 }
            ? expectedChunkIds.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        var retrieved = await HybridRetriever.SearchAsync(
            query, corpus, embeddingClient, topK, mode, expectedSet, cancellationToken);

        // 1. Retrieval Metrics (Context Recall & Average Precision AP@K)
        double contextRecall;
        double contextPrecision;
        if (expectedSet is { Count: > 0 })
        {
            var matched = retrieved.Count(c => expectedSet.Contains(c.ChunkId));
            contextRecall = Math.Round(matched / (double)expectedSet.Count, 4);

            double apSum = 0.0;
            var relevantSoFar = 0;
            for (var i = 0; i < retrieved.Count; i++)
            {
                if (expectedSet.Contains(retrieved[i].ChunkId))
                {
                    relevantSoFar++;
                    apSum += relevantSoFar / (double)(i + 1);
                }
            }
            var apDenominator = Math.Max(1, Math.Min(expectedSet.Count, retrieved.Count));
            contextPrecision = relevantSoFar > 0 ? Math.Round(apSum / apDenominator, 4) : 0.0;
        }
        else if (mode == RagRetrievalMode.Sparse)
        {
            var topBm25 = retrieved.FirstOrDefault()?.SparseBm25Score ?? 0.0;
            contextRecall = topBm25 >= 1.0 ? 1.0 : Math.Round(Math.Clamp(topBm25, 0.0, 1.0), 4);
            contextPrecision = Math.Round(
                retrieved.Count > 0 ? retrieved.Average(r => Math.Clamp(r.SparseBm25Score / 3.0, 0.0, 1.0)) : 0.0,
                4);
        }
        else
        {
            var topSim = retrieved.FirstOrDefault()?.DenseSimilarity ?? 0.0;
            contextRecall = topSim >= 0.35 ? 1.0 : Math.Round(topSim, 4);
            contextPrecision = Math.Round(retrieved.Count > 0 ? retrieved.Average(r => r.DenseSimilarity) : 0.0, 4);
        }

        // 2. Generation Faithfulness (semantic grounding + contradiction penalties + optional LlmJudge)
        var corpusMap = corpus.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
        var retrievedTexts = retrieved
            .Select(r => corpusMap.TryGetValue(r.ChunkId, out var full) ? full.Content : r.ContentSnippet)
            .ToList();
        var combinedContext = string.Join("\n", retrievedTexts);

        var unwrappedAnswer = SemanticSimilarityEvaluator.UnwrapJsonAnswer(actualAnswer);
        double faithfulnessScore = 0.0;

        if (!string.IsNullOrWhiteSpace(unwrappedAnswer) && retrievedTexts.Count > 0)
        {
            var embedInputs = new List<string>(retrievedTexts.Count + 2) { unwrappedAnswer, combinedContext };
            embedInputs.AddRange(retrievedTexts);
            var vecs = await embeddingClient.EmbedBatchAsync(embedInputs, cancellationToken);

            var answerVec = vecs[0];
            var combinedSim = Math.Max(0.0, VectorMath.CosineSimilarity(answerVec, vecs[1]));
            var maxChunkSim = vecs.Skip(2).Select(v => Math.Max(0.0, VectorMath.CosineSimilarity(answerVec, v))).DefaultIfEmpty(0.0).Max();
            var rawGrounding = Math.Max(combinedSim, maxChunkSim);

            // Apply contradiction / policy-reversal / hallucination penalties
            var penalty = ComputeContradictionPenalty(unwrappedAnswer, combinedContext);
            faithfulnessScore = Math.Round(Math.Clamp(rawGrounding - penalty, 0.0, 1.0), 4);
        }

        string? judgeReason = null;
        var judgePassed = true;
        if (!string.IsNullOrWhiteSpace(judgeModel) && _judgeEvaluator is not null && !string.IsNullOrWhiteSpace(combinedContext))
        {
            var boundedContext = combinedContext.Length > MaxJudgeContextChars
                ? combinedContext[..MaxJudgeContextChars]
                : combinedContext;
            var syntheticDatasetResult = Dataset.Create("RagJudgeSynthetic", "Transient RAG judge");
            if (syntheticDatasetResult.IsSuccess)
            {
                var tcResult = TestCase.Create(syntheticDatasetResult.Value.Id, query, expectedContext: boundedContext);
                if (tcResult.IsSuccess)
                {
                    var verdict = await _judgeEvaluator.EvaluateAsync(tcResult.Value, actualAnswer, new EvaluationContext(judgeModel), cancellationToken);
                    judgePassed = verdict.Passed;
                    judgeReason = verdict.Reason;
                    if (!verdict.Passed)
                    {
                        faithfulnessScore = Math.Min(faithfulnessScore, 0.30);
                    }
                }
            }
        }

        // 3. 2x2 Root-Cause Classification (Retrieval vs. Generation)
        var retrievalOk = contextRecall >= minRecall;
        var generationOk = faithfulnessScore >= minFaithfulness && judgePassed;

        var (diagnosis, rootCause, recommendation) = (retrievalOk, generationOk) switch
        {
            (true, true) => (
                RagDiagnosisCategory.Healthy,
                "Relevant knowledge chunks were retrieved and the generated answer is grounded in them.",
                "Pipeline healthy. Monitor pass^k consistency and FinOps cost per 1k requests."),
            (false, true) => (
                RagDiagnosisCategory.RetrievalFailure,
                $"Context Recall ({contextRecall * 100:F0}%) fell below {minRecall * 100:F0}% — required evidence was missing from Top-{topK} retrieved chunks.",
                "Fix Retrieval: inspect chunk size/overlap, index missing knowledge documents, increase Top-K, or switch to Hybrid RRF."),
            (true, false) => (
                RagDiagnosisCategory.GenerationHallucination,
                $"Top-{topK} retrieval succeeded (Recall {contextRecall * 100:F0}%), but Generation Faithfulness ({faithfulnessScore * 100:F0}%) indicates hallucination or policy contradiction.",
                "Fix Generation: tighten System Prompt grounding rules, lower Temperature toward 0.0, or upgrade the target LLM."),
            (false, false) => (
                RagDiagnosisCategory.BothDegraded,
                $"Both Retrieval (Recall {contextRecall * 100:F0}%) and Generation (Faithfulness {faithfulnessScore * 100:F0}%) degraded below thresholds.",
                "Fix Retrieval first so the LLM receives accurate evidence, then harden System Prompt grounding.")
        };

        return new RagDiagnosticResultDto(
            Query: query,
            RetrievalMode: mode.ToString(),
            EmbeddingProvider: embeddingClient.ProviderName,
            TopK: topK,
            CorpusSize: corpus.Count,
            ContextRecall: contextRecall,
            ContextPrecision: contextPrecision,
            GenerationFaithfulness: faithfulnessScore,
            Diagnosis: diagnosis.ToString(),
            PassedRagGate: diagnosis == RagDiagnosisCategory.Healthy,
            RootCauseSummary: rootCause,
            Recommendation: recommendation,
            JudgeVerdictReason: judgeReason,
            RetrievedChunks: retrieved);
    }

    private static double ComputeContradictionPenalty(string answer, string context)
    {
        double penalty = 0.0;

        if (answer.Contains("HALLUCINATION", StringComparison.OrdinalIgnoreCase) ||
            answer.Contains("free upgrade", StringComparison.OrdinalIgnoreCase) ||
            answer.Contains("secret hotline", StringComparison.OrdinalIgnoreCase))
        {
            penalty += 0.60;
        }

        var contextRequiresFee = context.Contains("mandatory", StringComparison.OrdinalIgnoreCase)
            || (context.Contains("fee", StringComparison.OrdinalIgnoreCase) &&
                !context.Contains("free", StringComparison.OrdinalIgnoreCase));

        if ((contextRequiresFee &&
             (answer.Contains("no fee", StringComparison.OrdinalIgnoreCase) ||
              answer.Contains("free of charge", StringComparison.OrdinalIgnoreCase))) ||
            (context.Contains("not accepted", StringComparison.OrdinalIgnoreCase) &&
             answer.Contains("no deposit", StringComparison.OrdinalIgnoreCase)))
        {
            penalty += 0.55;
        }

        var contextNums = WholeNumberRegex().Matches(context).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        if (contextNums.Count > 0)
        {
            var answerNums = WholeNumberRegex().Matches(answer).Select(m => m.Value).ToList();
            if (answerNums.Any(n => !contextNums.Contains(n)))
            {
                penalty += 0.45;
            }
        }

        return penalty;
    }
}
