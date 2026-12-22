using EvalDiff.Application.Evaluations;
using Microsoft.AspNetCore.Mvc;

namespace EvalDiff.Api.Controllers;

[Route("api/v1/runs")]
public sealed class EvalRunsController(
    IRunDispatcher dispatcher,
    IEvaluationService evaluationService) : ApiControllerBase
{
    [HttpPost]
    [ProducesResponseType(typeof(EvalRunDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> TriggerAsync(
        [FromBody] TriggerEvalRunCommand command,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.DispatchAsync(command, cancellationToken);
        if (result.IsFailure)
        {
            return HandleFailure(result);
        }

        return CreatedAtAction(nameof(GetByIdAsync), new { runId = result.Value.Id }, result.Value);
    }

    [HttpGet("{runId:guid}")]
    [ProducesResponseType(typeof(EvalRunDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetByIdAsync(Guid runId, CancellationToken cancellationToken)
    {
        var result = await evaluationService.GetRunByIdAsync(runId, cancellationToken);
        if (result.IsFailure)
        {
            return HandleFailure(result);
        }

        return Ok(result.Value);
    }
}
