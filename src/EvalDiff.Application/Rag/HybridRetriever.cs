using EvalDiff.Application.Embeddings;

namespace EvalDiff.Application.Rag;

/// <summary>
/// Hybrid Vector + Lexical BM25 Retriever fused with Reciprocal Rank Fusion (RRF, k = 60),
/// mirroring PostgreSQL pgvector + tsvector hybrid search with 100% deterministic tie-breaking.
/// </summary>
public static class HybridRetriever
{
    private const double RrfK = 60.0;
    private const double Bm25K1 = 1.2;
    private const double Bm25B = 0.75;

    public static async Task<IReadOnlyList<RetrievedChunkScoreDto>> SearchAsync(
        string query,
        IReadOnlyList<RagChunkDto> corpus,
        IEmbeddingClient embeddingClient,
        int topK,
        RagRetrievalMode mode,
        IReadOnlySet<string>? expectedChunkIds = null,
        CancellationToken cancellationToken = default)
    {
        if (corpus.Count == 0 || topK <= 0)
        {
            return [];
        }

        // 1. Dense vector similarities (skip entirely in Sparse mode to save API/CPU calls)
        var denseScores = new double[corpus.Count];
        if (mode != RagRetrievalMode.Sparse)
        {
            var textsToEmbed = new List<string>(corpus.Count + 1) { query };
            foreach (var chunk in corpus)
            {
                textsToEmbed.Add($"{chunk.Title}. {chunk.Content}");
            }

            var vectors = await embeddingClient.EmbedBatchAsync(textsToEmbed, cancellationToken);
            var queryVec = vectors[0];

            for (var i = 0; i < corpus.Count; i++)
            {
                denseScores[i] = Math.Max(0.0, VectorMath.CosineSimilarity(queryVec, vectors[i + 1]));
            }
        }

        // 2. Sparse lexical Okapi BM25 scores (skip in Dense mode)
        var sparseScores = mode == RagRetrievalMode.Dense
            ? new double[corpus.Count]
            : ComputeBm25Scores(query, corpus);

        // 3. Assign deterministic 1-based ranks (tie-break by Chunk.Id ordinal)
        var denseRanks = ComputeRanks(corpus, denseScores);
        var sparseRanks = ComputeRanks(corpus, sparseScores);

        var (denseWeight, sparseWeight) = mode switch
        {
            RagRetrievalMode.Dense => (1.0, 0.0),
            RagRetrievalMode.Sparse => (0.0, 1.0),
            _ => (0.5, 0.5)
        };

        var scored = new List<RetrievedChunkScoreDto>(corpus.Count);
        for (var i = 0; i < corpus.Count; i++)
        {
            var chunk = corpus[i];
            var dRank = denseRanks[i];
            var sRank = sparseRanks[i];
            // Only award RRF rank mass when the underlying retriever produced a positive match score (prevents ID-order bias on zero-score misses).
            var denseContribution = denseWeight > 0.0 && denseScores[i] > 0.0 ? denseWeight / (RrfK + dRank) : 0.0;
            var sparseContribution = sparseWeight > 0.0 && sparseScores[i] > 0.0 ? sparseWeight / (RrfK + sRank) : 0.0;
            var rrf = denseContribution + sparseContribution;
            var snippet = chunk.Content.Length > 240 ? $"{chunk.Content[..240]}..." : chunk.Content;

            scored.Add(new RetrievedChunkScoreDto(
                ChunkId: chunk.Id,
                Title: chunk.Title,
                Category: chunk.Category,
                ContentSnippet: snippet,
                RrfScore: Math.Round(rrf, 6),
                DenseSimilarity: Math.Round(denseScores[i], 4),
                SparseBm25Score: Math.Round(sparseScores[i], 4),
                DenseRank: dRank,
                SparseRank: sRank,
                IsExpectedRelevant: expectedChunkIds is not null && expectedChunkIds.Contains(chunk.Id)));
        }

        return scored
            .OrderByDescending(x => x.RrfScore)
            .ThenByDescending(x => x.DenseSimilarity)
            .ThenByDescending(x => x.SparseBm25Score)
            .ThenBy(x => x.ChunkId, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Min(topK, corpus.Count))
            .ToList();
    }

    private static double[] ComputeBm25Scores(string query, IReadOnlyList<RagChunkDto> corpus)
    {
        var queryTokens = HashEmbeddingClient.ExtractNormalizedTokens(query).Distinct(StringComparer.Ordinal).ToList();
        var scores = new double[corpus.Count];
        if (queryTokens.Count == 0 || corpus.Count == 0)
        {
            return scores;
        }

        var docTokenMaps = new Dictionary<string, int>[corpus.Count];
        var docLengths = new int[corpus.Count];
        var docFreq = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var i = 0; i < corpus.Count; i++)
        {
            var tokens = HashEmbeddingClient.ExtractNormalizedTokens($"{corpus[i].Title} {corpus[i].Content}");
            docLengths[i] = tokens.Count;
            var tf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in tokens)
            {
                tf[t] = tf.GetValueOrDefault(t) + 1;
            }
            docTokenMaps[i] = tf;

            foreach (var uniqueTerm in tf.Keys)
            {
                docFreq[uniqueTerm] = docFreq.GetValueOrDefault(uniqueTerm) + 1;
            }
        }

        var avgDocLen = Math.Max(1.0, docLengths.Average());
        var n = (double)corpus.Count;

        for (var i = 0; i < corpus.Count; i++)
        {
            double score = 0.0;
            var tfMap = docTokenMaps[i];
            var dl = docLengths[i];

            foreach (var qTerm in queryTokens)
            {
                if (!tfMap.TryGetValue(qTerm, out var tf) || tf <= 0)
                {
                    continue;
                }

                var df = docFreq.GetValueOrDefault(qTerm);
                var idf = Math.Log(((n - df + 0.5) / (df + 0.5)) + 1.0);
                var denom = tf + (Bm25K1 * (1.0 - Bm25B + (Bm25B * (dl / avgDocLen))));
                score += idf * ((tf * (Bm25K1 + 1.0)) / denom);
            }

            scores[i] = score;
        }

        return scores;
    }

    private static int[] ComputeRanks(IReadOnlyList<RagChunkDto> corpus, double[] scores)
    {
        var order = Enumerable.Range(0, corpus.Count)
            .OrderByDescending(i => scores[i])
            .ThenBy(i => corpus[i].Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var ranks = new int[corpus.Count];
        for (var r = 0; r < order.Length; r++)
        {
            ranks[order[r]] = r + 1;
        }

        return ranks;
    }
}
