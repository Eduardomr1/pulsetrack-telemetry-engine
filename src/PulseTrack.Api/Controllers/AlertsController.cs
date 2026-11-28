using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using PulseTrack.Application.DTOs;
using PulseTrack.Application.Services;

namespace PulseTrack.Api.Controllers;

[ApiController]
[Route("api/v1/alerts")]
public sealed class AlertsController(IAlertManagementService alertService) : ControllerBase
{
    [HttpGet("channels")]
    [ProducesResponseType(typeof(IReadOnlyList<AlertChannelDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AlertChannelDto>>> GetChannels(CancellationToken cancellationToken)
    {
        var channels = await alertService.GetChannelsAsync(cancellationToken);
        return Ok(channels);
    }

    [HttpPost("channels")]
    [ProducesResponseType(typeof(AlertChannelDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AlertChannelDto>> CreateChannel(
        [FromBody] CreateAlertChannelRequest request,
        CancellationToken cancellationToken)
    {
        var created = await alertService.CreateChannelAsync(request, cancellationToken);
        return Created($"/api/v1/alerts/channels/{created.Id}", created);
    }

    [HttpPatch("channels/{id:guid}/toggle")]
    [ProducesResponseType(typeof(AlertChannelDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AlertChannelDto>> ToggleChannel(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ToggleAlertChannelRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var updated = await alertService.ToggleChannelAsync(id, request?.IsEnabled, cancellationToken);
        return Ok(updated);
    }

    [HttpDelete("channels/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteChannel(Guid id, CancellationToken cancellationToken)
    {
        await alertService.DeleteChannelAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpPost("channels/{id:guid}/test")]
    [ProducesResponseType(typeof(AlertDispatchLogDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AlertDispatchLogDto>> SendTestAlert(Guid id, CancellationToken cancellationToken)
    {
        var dispatch = await alertService.SendTestAlertAsync(id, cancellationToken);
        return Ok(dispatch);
    }

    [HttpGet("dispatches")]
    [ProducesResponseType(typeof(IReadOnlyList<AlertDispatchLogDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AlertDispatchLogDto>>> GetDispatches(
        [FromQuery] Guid? channelId = null,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var logs = await alertService.GetRecentDispatchesAsync(channelId, limit, cancellationToken);
        return Ok(logs);
    }
}
