using FluentValidation;
using MawidFlow.Application.Customers;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Application.Appointments;

/// <summary>
/// Validates <see cref="WalkInCustomerInput"/> payloads per FR-038 and SRS §8.2.
/// </summary>
public sealed class WalkInCustomerInputValidator : AbstractValidator<WalkInCustomerInput>
{
    public WalkInCustomerInputValidator()
    {
        CustomerFieldRules.ConfigureFullName(this, x => x.FullName);

        RuleFor(x => x.PhoneCountryCode)
            .Must(code => !string.IsNullOrEmpty(code) && PhoneNormalizer.AllowedCountryCodes.Contains(code))
            .WithMessage("COUNTRY_CODE_INVALID");

        RuleFor(x => x.PhoneNational)
            .Must((req, national) =>
            {
                if (string.IsNullOrWhiteSpace(national))
                {
                    return false;
                }

                if (string.IsNullOrEmpty(req.PhoneCountryCode)
                    || !PhoneNormalizer.AllowedCountryCodes.Contains(req.PhoneCountryCode))
                {
                    return true;
                }

                return PhoneNormalizer.TryNormalize(req.PhoneCountryCode, national, out _, out _);
            })
            .WithMessage("PHONE_INVALID");

        CustomerFieldRules.ConfigureEmail(this, x => x.Email);
        CustomerFieldRules.ConfigurePreferredLocale(this, x => x.PreferredLocale);
    }
}

/// <summary>
/// Validates <see cref="CreateWalkInAppointmentRequest"/> payloads per FR-038 and SRS §8.2.
/// </summary>
public sealed class CreateWalkInAppointmentValidator : AbstractValidator<CreateWalkInAppointmentRequest>
{
    public CreateWalkInAppointmentValidator()
    {
        RuleFor(x => x.ServiceId)
            .NotEmpty()
            .WithMessage("UUID_INVALID");

        RuleFor(x => x.ProviderId)
            .NotEmpty()
            .WithMessage("UUID_INVALID");

        RuleFor(x => x.StartUtc)
            .NotEmpty()
            .WithMessage("REQUIRED");

        RuleFor(x => x)
            .Must(x => x.CustomerId.HasValue != (x.Customer is not null))
            .WithMessage("EXACTLY_ONE_CUSTOMER_SOURCE_REQUIRED");

        RuleFor(x => x.CustomerId)
            .Must(id => id != Guid.Empty)
            .WithMessage("UUID_INVALID")
            .When(x => x.CustomerId.HasValue);

        RuleFor(x => x.Customer!)
            .SetValidator(new WalkInCustomerInputValidator())
            .When(x => x.Customer is not null);
    }
}

/// <summary>
/// Validates <see cref="RescheduleAppointmentRequest"/> payloads per FR-039 and SRS §8.2.
/// </summary>
public sealed class RescheduleAppointmentValidator : AbstractValidator<RescheduleAppointmentRequest>
{
    public RescheduleAppointmentValidator()
    {
        RuleFor(x => x.StartUtc)
            .NotEmpty()
            .WithMessage("REQUIRED");

        RuleFor(x => x.ProviderId)
            .NotEmpty()
            .WithMessage("UUID_INVALID");

        RuleFor(x => x.RowVersion)
            .NotEqual(0u)
            .WithMessage("REQUIRED");
    }
}

/// <summary>
/// Validates <see cref="TransitionAppointmentRequest"/> payloads per FR-032 and SRS §8.2.
/// </summary>
public sealed class TransitionAppointmentValidator : AbstractValidator<TransitionAppointmentRequest>
{
    public TransitionAppointmentValidator()
    {
        RuleFor(x => x.TargetStatus)
            .IsInEnum()
            .WithMessage("ENUM_INVALID");

        RuleFor(x => x.Reason)
            .Must(v => v!.Trim().Length <= 500)
            .WithMessage("LENGTH_MAX_500")
            .When(x => !string.IsNullOrWhiteSpace(x.Reason));

        RuleFor(x => x.RowVersion)
            .NotEqual(0u)
            .WithMessage("REQUIRED");
    }
}

/// <summary>
/// Validates <see cref="UpdateAppointmentNotesRequest"/> payloads per FR-041 and SRS §8.2.
/// </summary>
public sealed class UpdateAppointmentNotesValidator : AbstractValidator<UpdateAppointmentNotesRequest>
{
    public UpdateAppointmentNotesValidator()
    {
        RuleFor(x => x.InternalNotes)
            .MaximumLength(4000)
            .WithMessage("LENGTH_MAX_4000")
            .When(x => x.InternalNotes is not null);

        RuleFor(x => x.RowVersion)
            .NotEqual(0u)
            .WithMessage("REQUIRED");
    }
}

/// <summary>
/// Validates <see cref="UpdateAppointmentPaymentRequest"/> payloads per FR-040 and SRS §8.2.
/// </summary>
public sealed class UpdateAppointmentPaymentValidator : AbstractValidator<UpdateAppointmentPaymentRequest>
{
    public UpdateAppointmentPaymentValidator()
    {
        RuleFor(x => x.PaymentStatus)
            .IsInEnum()
            .WithMessage("ENUM_INVALID");

        RuleFor(x => x.RowVersion)
            .NotEqual(0u)
            .WithMessage("REQUIRED");
    }
}
