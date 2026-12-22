using EvalDiff.Api.Contracts;
using EvalDiff.Api.Extensions;
using EvalDiff.Core.Common;
using EvalDiff.Core.Entities;
using EvalDiff.Core.Interfaces;

namespace EvalDiff.Api.Endpoints;

public static class DatasetEndpoints
{
    public static IEndpointRouteBuilder MapDatasetEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/datasets").WithTags("Datasets");

        group.MapGet("/", async (IDatasetRepository repo, CancellationToken ct) =>
        {
            var datasets = await repo.ListAsync(ct);
            var response = datasets.Select(d => new DatasetResponse(d.Id, d.Name, d.Description, d.CreatedAt));
            return Results.Ok(response);
        });

        group.MapPost("/", async (
            CreateDatasetRequest request,
            IDatasetRepository repo,
            IUnitOfWork unitOfWork,
            CancellationToken ct) =>
        {
            var created = Dataset.Create(request.Name, request.Description);
            if (created.IsFailure)
            {
                return created.ToProblemDetails();
            }

            await repo.AddAsync(created.Value, ct);
            await unitOfWork.SaveChangesAsync(ct);

            var dataset = created.Value;
            return Results.Created(
                $"/api/datasets/{dataset.Id}",
                new DatasetResponse(dataset.Id, dataset.Name, dataset.Description, dataset.CreatedAt));
        });

        group.MapPost("/{datasetId:guid}/cases", async (
            Guid datasetId,
            AddTestCaseRequest request,
            IDatasetRepository repo,
            IUnitOfWork unitOfWork,
            CancellationToken ct) =>
        {
            var dataset = await repo.GetByIdWithCasesAsync(datasetId, ct);
            if (dataset is null)
            {
                return Result.Failure(Error.NotFound("Dataset.NotFound", $"Dataset '{datasetId}' was not found."))
                    .ToProblemDetails();
            }

            var added = dataset.AddTestCase(
                request.Input,
                request.ExpectedOutput,
                request.ExpectedContext,
                request.RequireValidJson);

            if (added.IsFailure)
            {
                return added.ToProblemDetails();
            }

            await unitOfWork.SaveChangesAsync(ct);

            var tc = added.Value;
            return Results.Created(
                $"/api/datasets/{datasetId}/cases/{tc.Id}",
                new TestCaseResponse(tc.Id, tc.DatasetId, tc.Input, tc.ExpectedOutput, tc.ExpectedContext, tc.RequireValidJson));
        });

        return app;
    }
}
