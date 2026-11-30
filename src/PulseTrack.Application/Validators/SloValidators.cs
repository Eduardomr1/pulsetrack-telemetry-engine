using FluentValidation;
using PulseTrack.Application.DTOs;
using PulseTrack.Domain.Entities;

namespace PulseTrack.Application.Validators;

public sealed class UpsertSloPolicyRequestValidator : AbstractValidator<UpsertSloPolicyRequest>
{
    public UpsertSloPolicyRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(140);

        RuleFor(x => x.TargetAvailabilityPct)
            .GreaterThan(SloPolicy.MinAvailabilityPctExclusive)
            .LessThanOrEqualTo(SloPolicy.MaxAvailabilityPctInclusive)
            .WithMessage("TargetAvailabilityPct must be greater than 90.0 and at most 99.999.");

        RuleFor(x => x.TargetP95LatencyMs)
            .InclusiveBetween(SloPolicy.MinLatencyMs, SloPolicy.MaxLatencyMs);

        RuleFor(x => x.WindowDays)
            .InclusiveBetween(SloPolicy.MinWindowDays, SloPolicy.MaxWindowDays);

        RuleFor(x => x.SlowBurnThreshold)
            .GreaterThan(0.0)
            .LessThanOrEqualTo(100.0);

        RuleFor(x => x.FastBurnThreshold)
            .GreaterThan(x => x.SlowBurnThreshold)
            .WithMessage("FastBurnThreshold must be strictly greater than SlowBurnThreshold.")
            .LessThanOrEqualTo(1000.0);
    }
}

public sealed class CreateMaintenanceWindowRequestValidator : AbstractValidator<CreateMaintenanceWindowRequest>
{
    public CreateMaintenanceWindowRequestValidator()
    {
        RuleFor(x => x.EndpointId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithMessage("EndpointId cannot be an empty GUID when specified.");

        RuleFor(x => x.Title)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(160);

        RuleFor(x => x.Reason)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(500);

        RuleFor(x => x.CreatedBy)
            .NotEmpty()
            .MinimumLength(2)
            .MaximumLength(120);

        RuleFor(x => x.EndsAtUtc)
            .GreaterThan(x => x.StartsAtUtc)
            .WithMessage("EndsAtUtc must be strictly after StartsAtUtc.");

        RuleFor(x => x)
            .Must(x => x.EndsAtUtc > x.StartsAtUtc && (x.EndsAtUtc - x.StartsAtUtc) <= MaintenanceWindow.MaxDuration)
            .WithName(nameof(CreateMaintenanceWindowRequest.EndsAtUtc))
            .WithMessage("Maintenance window duration cannot exceed 30 days.");
    }
}
