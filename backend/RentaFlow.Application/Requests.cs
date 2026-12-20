using System.Text;
using System.Text.Json.Serialization;
using FluentValidation;
using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed record LoginRequest(Guid OrganizationId, string Email, string Password);
public sealed record RefreshRequest(Guid OrganizationId, string RefreshToken);
public sealed record LogoutRequest(string RefreshToken);
public sealed record TokenResponse(string AccessToken, int ExpiresIn, string RefreshToken, DateTimeOffset RefreshExpiresAt);
public sealed record UserRequest(string Email, string Password, string FullName, UserRole Role);
public sealed record PropertyRequest(string Name, string Address, string City, int TotalFloors, bool IsActive = true);
public sealed record UnitRequest(string Code, int Floor, decimal AreaSqm, decimal BaseMonthlyRent,
    decimal DefaultMaintenanceFee, bool Maintenance = false);
public sealed record LeaseTenantRequest(Guid? UserId, string BusinessName, string Rfc, string TaxRegime,
    string CfdiUse, string ContactName, string Email, string WhatsAppPhone);
public sealed record ContractRequest(Guid UnitId, Guid LeaseTenantId, DateOnly StartDate, DateOnly EndDate,
    LeaseTerms? Terms);
public sealed record ChangeTermsRequest(LeaseTerms? Terms);
public sealed record RejectPaymentRequest(string Reason);
public sealed record RecordPaymentRequest(decimal Amount, [property: JsonRequired] PaymentMethod Method, string? Reference = null,
    string? Notes = null, DateOnly? PaidOn = null);
public sealed record ApprovePaymentRequest(decimal? Amount = null, PaymentMethod Method = PaymentMethod.Transfer,
    string? Reference = null);

public sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(x => x.OrganizationId).NotEmpty();
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254).EmailAddress();
        RuleFor(x => x.Password).NotEmpty().MaximumLength(72)
            .Must(x => x is null || Encoding.UTF8.GetByteCount(x) <= 72 && !x.Contains('\0'));
    }
}

public static class InputRules
{
    public const string RfcPattern = "^[A-ZÑ&]{3,4}[0-9]{6}[A-Z0-9]{3}$";
    public const string PhonePattern = "^(?:[+]52|52)?[0-9]{10}$";

    public static bool IsPassword(string? password) =>
        password is { Length: >= 12 and <= 72 } && Encoding.UTF8.GetByteCount(password) <= 72 && !password.Contains('\0');
}

public sealed class RefreshValidator : AbstractValidator<RefreshRequest>
{
    public RefreshValidator()
    {
        RuleFor(x => x.OrganizationId).NotEmpty();
        RuleFor(x => x.RefreshToken).NotEmpty().Matches("^[A-Za-z0-9_-]{43}$");
    }
}

public sealed class LogoutValidator : AbstractValidator<LogoutRequest>
{
    public LogoutValidator() => RuleFor(x => x.RefreshToken).NotEmpty().Matches("^[A-Za-z0-9_-]{43}$");
}

public sealed class UserValidator : AbstractValidator<UserRequest>
{
    public UserValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254).EmailAddress();
        RuleFor(x => x.Password).Must(InputRules.IsPassword)
            .WithMessage("La contraseña requiere al menos 12 caracteres y un máximo de 72 bytes UTF-8.");
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Role).IsInEnum();
    }
}

public sealed class PropertyValidator : AbstractValidator<PropertyRequest>
{
    public PropertyValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Address).NotEmpty().MaximumLength(300);
        RuleFor(x => x.City).NotEmpty().MaximumLength(120);
        RuleFor(x => x.TotalFloors).InclusiveBetween(1, 300);
    }
}

public sealed class UnitValidator : AbstractValidator<UnitRequest>
{
    public UnitValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(40);
        RuleFor(x => x.Floor).InclusiveBetween(-20, 300);
        RuleFor(x => x.AreaSqm).GreaterThan(0).LessThanOrEqualTo(100_000_000m).Must(x => Mxn.Round(x) == x);
        RuleFor(x => x.BaseMonthlyRent).Must(Mxn.IsAmount);
        RuleFor(x => x.DefaultMaintenanceFee).Must(Mxn.IsAmount);
    }
}

public sealed class LeaseTenantValidator : AbstractValidator<LeaseTenantRequest>
{
    public LeaseTenantValidator()
    {
        RuleFor(x => x.BusinessName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Rfc).NotEmpty().Matches(InputRules.RfcPattern);
        RuleFor(x => x.TaxRegime).NotEmpty().Matches("^[0-9]{3}$");
        RuleFor(x => x.CfdiUse).NotEmpty().Matches("^[A-Z][0-9]{2}$");
        RuleFor(x => x.ContactName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Email).NotEmpty().MaximumLength(254).EmailAddress();
        RuleFor(x => x.WhatsAppPhone).NotEmpty().Matches(InputRules.PhonePattern);
    }
}

public sealed class ContractValidator : AbstractValidator<ContractRequest>
{
    public ContractValidator()
    {
        RuleFor(x => x.UnitId).NotEmpty();
        RuleFor(x => x.LeaseTenantId).NotEmpty();
        RuleFor(x => x.StartDate).InclusiveBetween(new DateOnly(1900, 1, 1), new DateOnly(9998, 12, 31));
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).LessThanOrEqualTo(new DateOnly(9998, 12, 31));
        RuleFor(x => x.Terms).Must(x => x is { IsValid: true }).WithMessage("Las condiciones de renta o mora son inválidas.");
    }
}

public sealed class ChangeTermsValidator : AbstractValidator<ChangeTermsRequest>
{
    public ChangeTermsValidator() => RuleFor(x => x.Terms).Must(x => x is { IsValid: true })
        .WithMessage("Las condiciones de renta o mora son inválidas.");
}

public sealed class RejectPaymentValidator : AbstractValidator<RejectPaymentRequest>
{
    public RejectPaymentValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class RecordPaymentValidator : AbstractValidator<RecordPaymentRequest>
{
    public RecordPaymentValidator()
    {
        RuleFor(x => x.Amount).Must(PaymentDetails.IsValidAmount);
        RuleFor(x => x.Method).IsInEnum();
        RuleFor(x => x.Reference).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(300);
    }
}

public sealed class ApprovePaymentValidator : AbstractValidator<ApprovePaymentRequest>
{
    public ApprovePaymentValidator()
    {
        RuleFor(x => x.Amount).Must(amount => amount is null || PaymentDetails.IsValidAmount(amount.Value));
        RuleFor(x => x.Method).IsInEnum();
        RuleFor(x => x.Reference).MaximumLength(100);
    }
}

