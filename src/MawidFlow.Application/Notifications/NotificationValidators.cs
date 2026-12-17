using FluentValidation;

namespace MawidFlow.Application.Notifications;

/// <summary>
/// Validates <see cref="CreateWhatsAppLinkRequest"/> payloads using stable message keys (FR-058).
/// </summary>
public sealed class CreateWhatsAppLinkValidator : AbstractValidator<CreateWhatsAppLinkRequest>
{
    public CreateWhatsAppLinkValidator()
    {
        RuleFor(x => x.TemplateKey)
            .IsInEnum()
            .WithMessage("TEMPLATE_KEY_INVALID");
    }
}
