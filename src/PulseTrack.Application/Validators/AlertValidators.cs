using FluentValidation;
using PulseTrack.Application.DTOs;

namespace PulseTrack.Application.Validators;

public sealed class CreateAlertChannelRequestValidator : AbstractValidator<CreateAlertChannelRequest>
{
    public CreateAlertChannelRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(120);

        RuleFor(x => x.ChannelType)
            .IsInEnum();

        RuleFor(x => x.TargetUrl)
            .NotEmpty()
            .MaximumLength(500)
            .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .WithMessage("TargetUrl must be a valid absolute http:// or https:// URL.");

        RuleFor(x => x.SigningSecret)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128);

        RuleFor(x => x.MinSeverity)
            .IsInEnum();

        RuleFor(x => x.CooldownMinutes)
            .InclusiveBetween(0, 1440);
    }
}
