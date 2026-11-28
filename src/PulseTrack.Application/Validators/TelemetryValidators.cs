using FluentValidation;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Enums;

namespace PulseTrack.Application.Validators;

public sealed class CreateEndpointRequestValidator : AbstractValidator<CreateEndpointRequest>
{
    public CreateEndpointRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty()
            .MaximumLength(32)
            .Matches("^[A-Za-z0-9\\-_]+$").WithMessage("Code may contain only letters, digits, hyphens, and underscores.");

        RuleFor(x => x.Name).NotEmpty().MinimumLength(3).MaximumLength(150);
        RuleFor(x => x.Target).NotEmpty().MaximumLength(500);

        When(x => x.Protocol == ProbeProtocol.Tcp, () =>
        {
            RuleFor(x => x.Port)
                .NotNull()
                .InclusiveBetween(1, 65535)
                .WithMessage("TCP probes require a port between 1 and 65535.");
        });

        When(x => x.Protocol is ProbeProtocol.Http or ProbeProtocol.Https, () =>
        {
            RuleFor(x => x.Target)
                .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
                .WithMessage("HTTP/HTTPS probes require a valid absolute URL.");

            RuleFor(x => x.ExpectedStatusCode)
                .InclusiveBetween(100, 599)
                .When(x => x.ExpectedStatusCode.HasValue);
        });

        RuleFor(x => x.TimeoutMs).InclusiveBetween(200, 60_000);
        RuleFor(x => x.IntervalSeconds).InclusiveBetween(5, 3600);
        RuleFor(x => x.DegradedThresholdMs).InclusiveBetween(10, 60_000);
        RuleFor(x => x.ConsecutiveFailureThreshold).InclusiveBetween(1, 20);
        RuleFor(x => x.EnvironmentTag).NotEmpty().MaximumLength(40);
        RuleFor(x => x.RegionTag).NotEmpty().MaximumLength(40);
    }
}

public sealed class UpdateEndpointRequestValidator : AbstractValidator<UpdateEndpointRequest>
{
    public UpdateEndpointRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MinimumLength(3).MaximumLength(150);
        RuleFor(x => x.Target).NotEmpty().MaximumLength(500);
        RuleFor(x => x.TimeoutMs).InclusiveBetween(200, 60_000);
        RuleFor(x => x.IntervalSeconds).InclusiveBetween(5, 3600);
        RuleFor(x => x.DegradedThresholdMs).InclusiveBetween(10, 60_000);
        RuleFor(x => x.ConsecutiveFailureThreshold).InclusiveBetween(1, 20);
    }
}

public sealed class BatchIngestRequestValidator : AbstractValidator<BatchIngestRequest>
{
    public BatchIngestRequestValidator()
    {
        RuleFor(x => x.Samples).NotEmpty().Must(s => s.Count <= 5000)
            .WithMessage("Batch must contain between 1 and 5,000 samples.");

        RuleForEach(x => x.Samples).ChildRules(item =>
        {
            item.RuleFor(s => s.EndpointId).NotEmpty();
            item.RuleFor(s => s.TotalLatencyMs).GreaterThanOrEqualTo(0);
            item.RuleFor(s => s.TcpConnectMs).GreaterThanOrEqualTo(0);
            item.RuleFor(s => s.WorkerNode).NotEmpty().MaximumLength(80);
        });
    }
}

public sealed class AcknowledgeIncidentRequestValidator : AbstractValidator<AcknowledgeIncidentRequest>
{
    public AcknowledgeIncidentRequestValidator()
    {
        RuleFor(x => x.AcknowledgedBy).NotEmpty().MinimumLength(2).MaximumLength(120);
    }
}
