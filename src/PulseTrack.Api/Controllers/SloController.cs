using Microsoft.AspNetCore.Mvc;
using PulseTrack.Application.Abstractions;
using PulseTrack.Application.DTOs;

namespace PulseTrack.Api.Controllers;

[ApiController]
[Route("api/v1/slo")]
public sealed class SloController(ISloEvaluationService sloEvaluationService) : ControllerBase
{
    [HttpGet("status")]
    [ProducesResponseType(typeof(IReadOnlyList<SloComplianceStatusDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SloComplianceStatusDto>>> GetStatus(
        [FromQuery] Guid? endpointId = null,
        CancellationToken cancellationToken = default)
    {
        var statuses = await sloEvaluationService.GetComplianceStatusAsync(endpointId, cancellationToken);
        return Ok(statuses);
    }

    [HttpPut("policies/{endpointId:guid}")]
    [ProducesResponseType(typeof(SloComplianceStatusDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SloComplianceStatusDto>> UpsertPolicy(
        Guid endpointId,
        [FromBody] UpsertSloPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        var evaluated = await sloEvaluationService.UpsertPolicyAsync(endpointId, request, cancellationToken);
        return Ok(evaluated);
    }
}
