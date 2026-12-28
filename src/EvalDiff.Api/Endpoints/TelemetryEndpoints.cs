using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Providers;
using EvalDiff.Application.Telemetry;

namespace EvalDiff.Api.Endpoints;

public sealed class TelemetryEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/telemetry")
            .WithTags("Telemetry");

        group.MapGet("/summary", GetSummary)
            .WithName("GetTelemetrySummary")
            .Produces<TelemetrySummaryDto>(StatusCodes.Status200OK);
    }

    private static IResult GetSummary(
        HttpContext httpContext,
        IEvalJobQueue jobQueue,
        ILlmRateLimiter rateLimiter,
        IGenAiTelemetryCollector telemetryCollector)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new TelemetrySummaryDto(
            Worker: jobQueue.GetSnapshot(),
            RateLimits: rateLimiter.GetSnapshots(),
            GenAi: telemetryCollector.GetSnapshot()));
    }
}
