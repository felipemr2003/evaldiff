using EvalDiff.Application.Datasets;
using Microsoft.AspNetCore.Mvc;

namespace EvalDiff.Api.Controllers;

[Route("api/v1/datasets")]
public sealed class DatasetsController(IDatasetService datasetService) : ApiControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<DatasetDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListAsync(CancellationToken cancellationToken)
    {
        var datasets = await datasetService.ListAsync(cancellationToken);
        return Ok(datasets);
    }

    [HttpPost]
    [ProducesResponseType(typeof(DatasetDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateAsync(
        [FromBody] CreateDatasetCommand command,
        CancellationToken cancellationToken)
    {
        var result = await datasetService.CreateAsync(command, cancellationToken);
        if (result.IsFailure)
        {
            return HandleFailure(result);
        }

        return Created($"/api/v1/datasets/{result.Value.Id}", result.Value);
    }

    [HttpPost("{datasetId:guid}/cases")]
    [ProducesResponseType(typeof(TestCaseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddTestCaseAsync(
        Guid datasetId,
        [FromBody] AddTestCaseCommand command,
        CancellationToken cancellationToken)
    {
        var result = await datasetService.AddTestCaseAsync(datasetId, command, cancellationToken);
        if (result.IsFailure)
        {
            return HandleFailure(result);
        }

        return Created($"/api/v1/datasets/{datasetId}/cases/{result.Value.Id}", result.Value);
    }
}
