using System.Linq.Expressions;
using FluentValidation;

namespace MawidFlow.Application.Customers;

internal static class CustomerFieldRules
{
    internal static void ConfigureFullName<T>(
        AbstractValidator<T> validator,
        Expression<Func<T, string>> selector)
    {
        validator.RuleFor(selector)
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");
    }

    internal static void ConfigureEmail<T>(
        AbstractValidator<T> validator,
        Expression<Func<T, string?>> selector)
    {
        var compiled = selector.Compile();

        validator.RuleFor(selector)
            .Cascade(CascadeMode.Stop)
            .MaximumLength(254)
            .WithMessage("LENGTH_MAX_254")
            .EmailAddress()
            .WithMessage("EMAIL_INVALID")
            .Must(email => email is null || !email.Any(char.IsWhiteSpace))
            .WithMessage("EMAIL_INVALID")
            .When(x => !string.IsNullOrEmpty(compiled(x)));
    }

    internal static void ConfigurePreferredLocale<T>(
        AbstractValidator<T> validator,
        Expression<Func<T, string>> selector)
    {
        validator.RuleFor(selector)
            .Must(locale => locale is "ar" or "en")
            .WithMessage("LOCALE_INVALID");
    }
}

/// <summary>
/// Validates <see cref="UpdateCustomerRequest"/> payloads per FR-042 and SRS §8.2.
/// </summary>
public sealed class UpdateCustomerValidator : AbstractValidator<UpdateCustomerRequest>
{
    public UpdateCustomerValidator()
    {
        CustomerFieldRules.ConfigureFullName(this, x => x.FullName);
        CustomerFieldRules.ConfigureEmail(this, x => x.Email);
        CustomerFieldRules.ConfigurePreferredLocale(this, x => x.PreferredLocale);
    }
}
