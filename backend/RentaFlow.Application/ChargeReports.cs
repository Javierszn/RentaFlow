using RentaFlow.Domain;

namespace RentaFlow.Application;

public enum ChargeDateField { DueDate, PaidAt, BillingPeriod }
public enum ChargeReportFormat { Csv, Xlsx, Pdf }

public sealed record ChargeFilter(DateOnly? From, DateOnly? To, ChargeDateField DateField,
    Guid? PropertyId, ChargeStatus? Status)
{
    public IQueryable<RentCharge> Apply(IAppData data, IQueryable<RentCharge> charges)
    {
        if (Status is { } status)
            charges = charges.Where(x => x.Status == status);
        if (PropertyId is { } propertyId)
        {
            var units = data.Query<Unit>().Where(x => x.PropertyId == propertyId).Select(x => x.Id);
            var contracts = data.Query<Contract>().Where(x => units.Contains(x.UnitId)).Select(x => x.Id);
            charges = charges.Where(x => contracts.Contains(x.ContractId));
        }

        if (From is { } from)
            charges = DateField switch
            {
                ChargeDateField.PaidAt => PaidFrom(charges, BusinessCalendar.StartOfDayUtc(from)),
                ChargeDateField.BillingPeriod => charges.Where(x => x.BillingPeriod >= from),
                _ => charges.Where(x => x.DueDate >= from),
            };
        if (To is { } to)
            charges = DateField switch
            {
                ChargeDateField.PaidAt => PaidBefore(charges, BusinessCalendar.StartOfDayUtc(to.AddDays(1))),
                ChargeDateField.BillingPeriod => charges.Where(x => x.BillingPeriod <= to),
                _ => charges.Where(x => x.DueDate <= to),
            };
        return charges;
    }

    private static IQueryable<RentCharge> PaidFrom(IQueryable<RentCharge> charges, DateTimeOffset start) =>
        charges.Where(x => x.LastPaymentAt >= start);

    private static IQueryable<RentCharge> PaidBefore(IQueryable<RentCharge> charges, DateTimeOffset end) =>
        charges.Where(x => x.LastPaymentAt < end);
}

public sealed record ChargeReportSummary(int TotalCharges, decimal ExpectedTotal, decimal CollectedTotal,
    decimal PendingBalance, decimal OverdueBalance);

public sealed record ChargeReportRow(Guid ChargeId, string PropertyName, string UnitCode, string LeaseTenantName,
    string Rfc, string BillingPeriod, DateOnly DueDate, decimal BaseRentAmount, decimal MaintenanceAmount,
    decimal LateFeeAmount, decimal TotalAmount, decimal PaidAmount, decimal BalanceRemaining, ChargeStatus Status,
    DateTimeOffset? LastPaymentAt, ChargeKind Kind, string Concept, string? Description);

public sealed record ChargeReportView(ChargeReportSummary Summary, IReadOnlyList<ChargeReportRow> Rows,
    decimal? ExpensesTotal, decimal? NetIncome);

public interface IChargeReportExporter
{
    DocumentDownload Export(ChargeReportFormat format, ChargeFilter filter, string organizationName, string? propertyName,
        ChargeReportView report, DateOnly today, CancellationToken ct);
}

public static class CsvText
{
    public static string Escape(string value)
    {
        var first = value.TrimStart().FirstOrDefault();
        if (first is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠' ||
            value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}

