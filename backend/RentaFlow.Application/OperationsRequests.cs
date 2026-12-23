using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FluentValidation;
using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed record ExtraordinaryChargeRequest(Guid ContractId, string BillingPeriod, DateOnly DueDate,
    string Concept, string? Description, decimal Amount);
public sealed record ManualLateFeeRequest(decimal Amount);
public sealed record RenewContractRequest(DateOnly StartDate, DateOnly EndDate, decimal? IncreasePercentage, LeaseTerms? Terms);
public sealed record OrganizationSettingsRequest(string Name, string TaxId, bool TrackExpenses, string? ContactWhatsApp = null);
public sealed record ExpenseRequest(Guid? PropertyId, [property: JsonRequired] ExpenseCategory Category, string Description,
    decimal Amount, DateOnly ExpenseDate, string? Reference);
public sealed record ProfileRequest(string FullName);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record AssistantRequest(string Question);

public sealed class ExtraordinaryChargeValidator : AbstractValidator<ExtraordinaryChargeRequest>
{
    public ExtraordinaryChargeValidator()
    {
        RuleFor(x => x.ContractId).NotEmpty();
        RuleFor(x => x.BillingPeriod).Must(x => BillingMonth.TryParse(x, out _)).WithMessage("Usa un periodo YYYY-MM.");
        RuleFor(x => x.DueDate).Must(OperationsValidation.IsBusinessDate);
        RuleFor(x => x.Concept).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Description).MaximumLength(400);
        RuleFor(x => x.Amount).Must(OperationsValidation.IsPositiveAmount);
    }
}

public sealed class ManualLateFeeValidator : AbstractValidator<ManualLateFeeRequest>
{
    public ManualLateFeeValidator() => RuleFor(x => x.Amount).Must(OperationsValidation.IsPositiveAmount);
}

public sealed class RenewContractValidator : AbstractValidator<RenewContractRequest>
{
    public RenewContractValidator()
    {
        RuleFor(x => x.StartDate).Must(OperationsValidation.IsBusinessDate);
        RuleFor(x => x.EndDate).Must(OperationsValidation.IsBusinessDate).GreaterThanOrEqualTo(x => x.StartDate);
        RuleFor(x => x.IncreasePercentage).Must(x => x is null || x is >= 0 and <= 100 && Mxn.Round(x.Value) == x);
        RuleFor(x => x.Terms).Must(x => x is null or { IsValid: true });
        RuleFor(x => x).Must(x => x.Terms is null || x.IncreasePercentage is null)
            .WithMessage("Envía un ajuste porcentual o condiciones editadas.");
    }
}

public sealed class OrganizationSettingsValidator : AbstractValidator<OrganizationSettingsRequest>
{
    public OrganizationSettingsValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.TaxId).NotEmpty().MaximumLength(13).Matches(InputRules.RfcPattern, RegexOptions.IgnoreCase);
        RuleFor(x => x.ContactWhatsApp).MaximumLength(Organization.MaxContactWhatsAppLength)
            .Must(phone => string.IsNullOrWhiteSpace(phone) || Regex.IsMatch(phone.Trim(), InputRules.PhonePattern))
            .WithMessage("Escribe 10 dígitos de México con prefijo 52 o +52 opcional.");
    }
}

public sealed class ExpenseValidator : AbstractValidator<ExpenseRequest>
{
    public ExpenseValidator()
    {
        RuleFor(x => x.Category).IsInEnum();
        RuleFor(x => x.Description).NotEmpty().MaximumLength(250);
        RuleFor(x => x.Amount).Must(OperationsValidation.IsPositiveAmount);
        RuleFor(x => x.ExpenseDate).Must(OperationsValidation.IsBusinessDate);
        RuleFor(x => x.Reference).MaximumLength(100);
    }
}

public sealed class ProfileValidator : AbstractValidator<ProfileRequest>
{
    public ProfileValidator() => RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
}

public sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(72)
            .Must(x => x is null || Encoding.UTF8.GetByteCount(x) <= 72 && !x.Contains('\0'));
        RuleFor(x => x.NewPassword).Must(x =>
                x is not null && Encoding.UTF8.GetByteCount(x) is >= 12 and <= 72 && !x.Contains('\0'))
            .WithMessage("La contraseña nueva debe tener entre 12 y 72 bytes UTF-8.");
    }
}

public sealed class AssistantValidator : AbstractValidator<AssistantRequest>
{
    public AssistantValidator() => RuleFor(x => x.Question).NotEmpty().MaximumLength(600);
}

public static class OperationsValidation
{
    public static bool IsBusinessDate(DateOnly value) => value.Year is >= 1900 and <= 9998;
    public static bool IsPositiveAmount(decimal value) => value > 0 && Mxn.IsAmount(value);

    public static Error? CheckRange(DateOnly? from, DateOnly? to) =>
        (from is { } start && !IsBusinessDate(start)) || (to is { } end && !IsBusinessDate(end)) || from > to
            ? Error.Invalid("report.dates", "Usa fechas válidas y un fin igual o posterior al inicio.") : null;
}

