namespace RentaFlow.Domain;

public enum PaymentMethod { Transfer, Cash, Card, Check }

public sealed record PaymentDetails(decimal Amount, PaymentMethod Method, DateTimeOffset PaidAt,
    string? Reference = null, string? Notes = null)
{
    public static bool IsValidAmount(decimal amount) => amount > 0 && Mxn.Round(amount) == amount;
}

public sealed class ChargePayment : TenantEntity
{
    private ChargePayment() { }

    internal ChargePayment(RentCharge charge, PaymentDetails details, Guid recordedByUserId)
        : base(charge.OrganizationId)
    {
        RentChargeId = charge.Id;
        Amount = details.Amount;
        Method = details.Method;
        Reference = string.IsNullOrWhiteSpace(details.Reference) ? null : details.Reference.Trim();
        Notes = string.IsNullOrWhiteSpace(details.Notes) ? null : details.Notes.Trim();
        PaidAt = details.PaidAt.ToUniversalTime();
        RecordedByUserId = recordedByUserId;
    }

    public Guid RentChargeId { get; private set; }
    public decimal Amount { get; private set; }
    public PaymentMethod Method { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }
    public DateTimeOffset PaidAt { get; private set; }
    public Guid RecordedByUserId { get; private set; }
}

