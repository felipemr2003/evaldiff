using EvalDiff.Application.Rag;
using Microsoft.AspNetCore.Mvc;

namespace EvalDiff.Api.Endpoints;

public sealed class RagEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/rag")
            .WithTags("RagDiagnostics");

        group.MapGet("/corpus", GetCorpus)
            .WithName("GetBuiltInRagCorpus")
            .Produces<IReadOnlyList<RagChunkDto>>(StatusCodes.Status200OK);

        group.MapPost("/diagnose", DiagnoseAsync)
            .WithName("DiagnoseRagQuery")
            .Produces<RagDiagnosticResultDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);

        group.MapPost("/suite", RunDemoSuiteAsync)
            .WithName("RunRagDiagnosticSuite")
            .Produces<RagSuiteResultDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);
    }

    private static IResult GetCorpus(IRagDiagnosticService ragService) =>
        Results.Ok(ragService.GetBuiltInCorpus());

    private static async Task<IResult> DiagnoseAsync(
        DiagnoseRagQueryCommand command,
        IRagDiagnosticService ragService,
        CancellationToken cancellationToken)
    {
        var result = await ragService.DiagnoseAsync(command, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Ok(result.Value);
    }

    private static async Task<IResult> RunDemoSuiteAsync(
        bool? simulateDegraded,
        string? retrievalMode,
        int? topK,
        IRagDiagnosticService ragService,
        CancellationToken cancellationToken)
    {
        var mode = string.IsNullOrWhiteSpace(retrievalMode) ? "Hybrid" : retrievalMode.Trim();
        if (!Enum.TryParse<RagRetrievalMode>(mode, ignoreCase: true, out var parsedMode) || !Enum.IsDefined(parsedMode))
        {
            return EvalDiff.Domain.Common.Result.Failure<RagSuiteResultDto>(
                EvalDiff.Domain.Common.Error.Validation("Rag.InvalidRetrievalMode", "RetrievalMode must be Hybrid, Dense, or Sparse."))
                .ToProblemDetails();
        }

        var effectiveTopK = topK ?? 3;
        if (effectiveTopK is < 1 or > 10)
        {
            return EvalDiff.Domain.Common.Result.Failure<RagSuiteResultDto>(
                EvalDiff.Domain.Common.Error.Validation("Rag.InvalidTopK", "TopK must be between 1 and 10 for the RAG suite."))
                .ToProblemDetails();
        }

        var suite = await ragService.RunDemoSuiteAsync(
            simulateDegraded ?? false,
            parsedMode.ToString(),
            effectiveTopK,
            cancellationToken);
        return Results.Ok(suite);
    }
}
