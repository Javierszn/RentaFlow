using RentaFlow.Application;
using RentaFlow.Domain;

namespace RentaFlow.Api;

public sealed class ChargeQuery
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? DateField { get; init; }
    public Guid? PropertyId { get; init; }
    public string? Status { get; init; }

    public Result<ChargeFilter> ToFilter()
    {
        if (From is { Year: < 1900 or > 9998 } || To is { Year: < 1900 or > 9998 } || From > To)
            return Error.Invalid("report.dates", "Usa fechas válidas y un fin igual o posterior al inicio.");
        ChargeDateField? field = DateField?.ToLowerInvariant() switch
        {
            null or "duedate" => ChargeDateField.DueDate,
            "paidat" => ChargeDateField.PaidAt,
            "billingperiod" => ChargeDateField.BillingPeriod,
            _ => null
        };
        if (field is null)
            return Error.Invalid("report.date_field", "Elige dueDate, paidAt o billingPeriod.");

        var status = ParseStatus(Status);
        if (Status is not null && status is null)
            return Error.Invalid("report.status", "El estatus del cargo no es válido.");

        return new ChargeFilter(From, To, field.Value, PropertyId, status);
    }

    private static ChargeStatus? ParseStatus(string? value)
    {
        foreach (var status in Enum.GetValues<ChargeStatus>())
        {
            if (string.Equals(status.ToString(), value, StringComparison.OrdinalIgnoreCase))
                return status;
        }
        return null;
    }
}

