namespace RentaFlow.Domain;

public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.NewGuid();
}

public abstract class TenantEntity : Entity
{
    protected TenantEntity() { }
    protected TenantEntity(Guid organizationId) => OrganizationId = organizationId;
    public Guid OrganizationId { get; private set; }
}

public enum UserRole { Admin, Accountant, Tenant }
public enum UnitStatus { Available, Occupied, Maintenance }
public enum ContractStatus { Active, ExpiringSoon, Expired, Terminated }
public enum LateFeeType { Fixed, Percentage }
public enum ChargeStatus { Pending, UnderReview, Paid, Rejected, Overdue, PartiallyPaid }
public enum ChargeKind { MonthlyRent = 0, Extraordinary = 1 }
public enum InvoiceStatus { Unbilled, Requested, Stamped, Cancelled }

public sealed record DomainError(string Code, string Message);

public sealed class DomainInvariantException(string message) : Exception(message);

public readonly record struct BillingMonth
{
    private BillingMonth(DateOnly firstDay) => FirstDay = firstDay;
    public DateOnly FirstDay { get; }
    public DateOnly LastDay => FirstDay.AddMonths(1).AddDays(-1);

    public static BillingMonth From(DateOnly date) => new(new DateOnly(date.Year, date.Month, 1));

    public static bool TryParse(string? text, out BillingMonth month)
    {
        month = default;
        if (text?.Length != 7 ||
            !DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var date) ||
            date.Year is < 1900 or > 9998)
            return false;
        month = new BillingMonth(date);
        return true;
    }

    public BillingMonth AddMonths(int count) => From(FirstDay.AddMonths(count));
    public override string ToString() => FirstDay.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
}

public static class Mxn
{
    public const decimal MaximumInput = 9_999_999_999_999.99m;

    public static bool IsAmount(decimal value) =>
        value >= 0 && value <= MaximumInput && Round(value) == value;

    public static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}

