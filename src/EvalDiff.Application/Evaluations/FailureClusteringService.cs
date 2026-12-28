using System.Text.Json;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Embeddings;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;

namespace EvalDiff.Application.Evaluations;

public sealed record FailureClusterDto(
    int ClusterId,
    string Label,
    int Count,
    double SharePct,
    string DominantEvaluator,
    string RepresentativeInput,
    string CommonFailureReason,
    IReadOnlyList<Guid> MemberCaseIds,
    IReadOnlyList<Guid> MemberResultIds);

public sealed record FailureClusteringReportDto(
    Guid EvalRunId,
    string ModelName,
    string PromptVersion,
    string EmbeddingProvider,
    double SimilarityThreshold,
    int TotalCases,
    int TotalFailedCases,
    IReadOnlyList<FailureClusterDto> Clusters);

public interface IFailureClusteringService
{
    Task<Result<FailureClusteringReportDto>> ClusterRunFailuresAsync(
        Guid evalRunId,
        double similarityThreshold = 0.45,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Deterministic on-demand cosine centroid failure clustering over persisted EvalCaseResult failures.
/// Groups semantically similar failure modes (e.g., cancellation window hallucinations vs deposit omissions)
/// with zero extra database tables and zero N+1 queries.
/// </summary>
public sealed class FailureClusteringService(
    IEvalRunRepository evalRuns,
    IDatasetRepository datasets,
    IEmbeddingClient embeddingClient) : IFailureClusteringService
{
    private const int MaxClusteredFailures = 500;

    private static readonly HashSet<string> Stopwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "that", "this", "from", "are", "was", "were", "not", "but", "have", "has",
        "your", "you", "can", "how", "what", "when", "where", "does", "into", "about", "there", "their", "will",
        "que", "para", "com", "por", "uma", "uns", "das", "dos", "como", "qual", "quais", "nao", "sim", "seu", "sua",
        "answer", "status", "model", "simulated", "judge", "output", "expected", "context", "failed", "fail",
        "actual", "response", "detected", "claim", "json", "valid", "evaluator", "reason", "verdict"
    };

    public async Task<Result<FailureClusteringReportDto>> ClusterRunFailuresAsync(
        Guid evalRunId,
        double similarityThreshold = 0.45,
        CancellationToken cancellationToken = default)
    {
        if (evalRunId == Guid.Empty)
        {
            return Result.Failure<FailureClusteringReportDto>(
                Error.Validation("FailureClustering.InvalidRunId", "EvalRunId is required."));
        }

        if (!double.IsFinite(similarityThreshold) || similarityThreshold is < 0.01 or > 1.0)
        {
            return Result.Failure<FailureClusteringReportDto>(
                Error.Validation("FailureClustering.InvalidThreshold", "SimilarityThreshold must be between 0.01 and 1.0."));
        }

        var run = await evalRuns.GetByIdWithResultsAsync(evalRunId, cancellationToken);
        if (run is null)
        {
            return Result.Failure<FailureClusteringReportDto>(
                Error.NotFound("EvalRun.NotFound", $"EvalRun '{evalRunId}' was not found."));
        }

        var dataset = await datasets.GetByIdWithCasesAsync(run.DatasetId, cancellationToken);
        var casesById = dataset?.TestCases.ToDictionary(tc => tc.Id) ?? new Dictionary<Guid, TestCase>();

        try
        {
            var report = await ClusterInMemoryAsync(run, casesById, embeddingClient, similarityThreshold, cancellationToken);
            return Result.Success(report);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return Result.Failure<FailureClusteringReportDto>(
                Error.Failure("FailureClustering.EmbeddingFailed", $"Embedding provider failed while clustering failures: {ex.Message}"));
        }
    }

    public static async Task<FailureClusteringReportDto> ClusterInMemoryAsync(
        EvalRun run,
        IReadOnlyDictionary<Guid, TestCase> casesById,
        IEmbeddingClient embeddingClient,
        double similarityThreshold = 0.45,
        CancellationToken cancellationToken = default)
    {
        // Deterministic ordering guarantees stable cluster IDs across repeated calls (bounded to MaxClusteredFailures).
        var allFailedCount = run.Results.Count(r => !r.Passed);
        var failedResults = run.Results
            .Where(r => !r.Passed)
            .OrderBy(r => r.TestCaseId)
            .ThenBy(r => r.Id)
            .Take(MaxClusteredFailures)
            .ToList();

        if (failedResults.Count == 0)
        {
            return new FailureClusteringReportDto(
                run.Id,
                run.ModelName,
                run.PromptVersion,
                embeddingClient.ProviderName,
                Math.Round(similarityThreshold, 4),
                run.Results.Count,
                0,
                []);
        }

        var records = failedResults.Select(res =>
        {
            casesById.TryGetValue(res.TestCaseId, out var tc);
            var input = tc?.Input ?? $"TestCase {res.TestCaseId.ToString()[..8]}";
            var (evaluator, reason) = ExtractPrimaryFailure(res.VerdictsJson);
            var outputSnippet = res.ActualOutput.Length > 240 ? res.ActualOutput[..240] : res.ActualOutput;
            var embedText = $"{input} | {evaluator}: {reason} | {outputSnippet}";
            return (Result: res, Input: input, Evaluator: evaluator, Reason: reason, EmbedText: embedText);
        }).ToList();

        var vectors = await embeddingClient.EmbedBatchAsync(
            records.Select(r => r.EmbedText).ToList(),
            cancellationToken);

        var workingClusters = new List<WorkingCluster>();
        for (var i = 0; i < records.Count; i++)
        {
            var vec = vectors[i];
            var bestIdx = -1;
            var bestSim = -1.0;

            for (var c = 0; c < workingClusters.Count; c++)
            {
                var sim = VectorMath.CosineSimilarity(vec, workingClusters[c].Centroid);
                if (sim >= similarityThreshold && sim > bestSim)
                {
                    bestSim = sim;
                    bestIdx = c;
                }
            }

            if (bestIdx >= 0)
            {
                workingClusters[bestIdx].AddMember(i, vec);
            }
            else
            {
                workingClusters.Add(new WorkingCluster(i, vec));
            }
        }

        var built = workingClusters.Select(cluster =>
        {
            var members = cluster.MemberIndices.Select(idx => (Index: idx, Data: records[idx], Vec: vectors[idx])).ToList();

            // Choose medoid (highest cosine similarity to final centroid) as representative input
            var medoid = members
                .OrderByDescending(m => VectorMath.CosineSimilarity(m.Vec, cluster.Centroid))
                .ThenBy(m => m.Data.Result.TestCaseId)
                .First();

            var dominantEvaluator = members
                .GroupBy(m => m.Data.Evaluator, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .First().Key;

            var topTerms = ExtractTopKeywords(members.Select(m => $"{m.Data.Input} {m.Data.Reason}"));
            var label = topTerms.Count > 0
                ? $"{dominantEvaluator} · {string.Join(", ", topTerms)}"
                : $"{dominantEvaluator} · Cluster";

            var sharePct = Math.Round((members.Count / (double)failedResults.Count) * 100.0, 1);

            return new
            {
                Label = label,
                Count = members.Count,
                SharePct = sharePct,
                DominantEvaluator = dominantEvaluator,
                RepresentativeInput = medoid.Data.Input,
                CommonFailureReason = medoid.Data.Reason,
                MemberCaseIds = (IReadOnlyList<Guid>)members.Select(m => m.Data.Result.TestCaseId).ToList(),
                MemberResultIds = (IReadOnlyList<Guid>)members.Select(m => m.Data.Result.Id).ToList()
            };
        })
        .OrderByDescending(c => c.Count)
        .ThenBy(c => c.Label, StringComparer.OrdinalIgnoreCase)
        .Select((c, idx) => new FailureClusterDto(
            ClusterId: idx + 1,
            Label: c.Label,
            Count: c.Count,
            SharePct: c.SharePct,
            DominantEvaluator: c.DominantEvaluator,
            RepresentativeInput: c.RepresentativeInput,
            CommonFailureReason: c.CommonFailureReason,
            MemberCaseIds: c.MemberCaseIds,
            MemberResultIds: c.MemberResultIds))
        .ToList();

        return new FailureClusteringReportDto(
            EvalRunId: run.Id,
            ModelName: run.ModelName,
            PromptVersion: run.PromptVersion,
            EmbeddingProvider: embeddingClient.ProviderName,
            SimilarityThreshold: Math.Round(similarityThreshold, 4),
            TotalCases: run.Results.Count,
            TotalFailedCases: allFailedCount,
            Clusters: built);
    }

    private static (string Evaluator, string Reason) ExtractPrimaryFailure(string verdictsJson)
    {
        if (string.IsNullOrWhiteSpace(verdictsJson))
        {
            return ("EvalFailure", "Failed without structured evaluator reason.");
        }

        try
        {
            using var doc = JsonDocument.Parse(verdictsJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var passed = item.TryGetProperty("Passed", out var p1) && p1.ValueKind == JsonValueKind.True
                        || (item.TryGetProperty("passed", out var p2) && p2.ValueKind == JsonValueKind.True);
                    if (!passed)
                    {
                        var name = TryGetString(item, "EvaluatorName") ?? TryGetString(item, "evaluatorName") ?? "Evaluator";
                        var reason = TryGetString(item, "Reason") ?? TryGetString(item, "reason") ?? "Failed check.";
                        return (name, reason);
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Fallback below
        }

        return ("EvalFailure", "Evaluation failed.");
    }

    private static string? TryGetString(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()?.Trim()
            : null;

    private static List<string> ExtractTopKeywords(IEnumerable<string> texts)
    {
        var freq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var text in texts)
        {
            foreach (var token in HashEmbeddingClient.ExtractNormalizedTokens(text))
            {
                if (token.Length < 3 || Stopwords.Contains(token) || token.All(char.IsDigit))
                {
                    continue;
                }
                freq[token] = freq.GetValueOrDefault(token) + 1;
            }
        }

        return freq
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .Select(kv => kv.Key)
            .ToList();
    }

    private sealed class WorkingCluster
    {
        private readonly double[] _sum;
        public List<int> MemberIndices { get; } = [];
        public float[] Centroid { get; private set; }

        public WorkingCluster(int initialMemberIndex, float[] initialVector)
        {
            MemberIndices.Add(initialMemberIndex);
            _sum = new double[initialVector.Length];
            for (var i = 0; i < initialVector.Length; i++)
            {
                _sum[i] = initialVector[i];
            }
            Centroid = VectorMath.L2Normalize(initialVector);
        }

        public void AddMember(int memberIndex, float[] vector)
        {
            MemberIndices.Add(memberIndex);
            if (vector.Length == _sum.Length)
            {
                var mean = new float[_sum.Length];
                var count = (double)MemberIndices.Count;
                for (var i = 0; i < _sum.Length; i++)
                {
                    _sum[i] += vector[i];
                    mean[i] = (float)(_sum[i] / count);
                }
                Centroid = VectorMath.L2Normalize(mean);
            }
        }
    }
}
