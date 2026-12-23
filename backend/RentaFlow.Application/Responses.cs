using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed record SessionView(Guid UserId, Guid OrganizationId, string FullName, string OrganizationName, UserRole Role,
    bool HasAvatar, bool TrackExpenses, string? ContactWhatsApp);

public sealed record UserView(Guid Id, string Email, string FullName, UserRole Role, bool IsActive)
{
    public static UserView From(User user) => new(user.Id, user.Email, user.FullName, user.Role, user.IsActive);
}

public sealed record PropertyView(Guid Id, string Name, string Address, string City, int TotalFloors, bool IsActive)
{
    public static PropertyView From(Property property) =>
        new(property.Id, property.Name, property.Address, property.City, property.TotalFloors, property.IsActive);
}

public sealed record UnitView(Guid Id, Guid PropertyId, string Code, int Floor, decimal AreaSqm, decimal BaseMonthlyRent,
    decimal DefaultMaintenanceFee, UnitStatus Status)
{
    public static UnitView From(Unit unit) =>
        new(unit.Id, unit.PropertyId, unit.Code, unit.Floor, unit.AreaSqm, unit.BaseMonthlyRent,
            unit.DefaultMaintenanceFee, unit.Status);
}

public sealed record LeaseTenantView(Guid Id, Guid? UserId, string BusinessName, string Rfc, string TaxRegime,
    string CfdiUse, string ContactName, string Email, string WhatsAppPhone)
{
    public static LeaseTenantView From(LeaseTenant tenant) =>
        new(tenant.Id, tenant.UserId, tenant.BusinessName, tenant.Rfc, tenant.TaxRegime,
            tenant.CfdiUse, tenant.ContactName, tenant.Email, tenant.WhatsAppPhone);
}

public sealed record ContractView(Guid Id, Guid UnitId, Guid LeaseTenantId, DateOnly StartDate, DateOnly EndDate,
    DateOnly? TerminatedOn, LeaseTerms Terms, ContractStatus Status, string RowVersion,
    Guid PropertyId, string PropertyName, string UnitCode, string LeaseTenantName, Guid? RenewedFromId)
{
    public static ContractView From(Contract contract, Unit unit, Property property, LeaseTenant tenant) =>
        new(contract.Id, contract.UnitId, contract.LeaseTenantId, contract.StartDate, contract.EndDate,
            contract.TerminatedOn, contract.Terms, contract.Status, Convert.ToBase64String(contract.RowVersion),
            property.Id, property.Name, unit.Code, tenant.BusinessName, contract.RenewedFromId);
}

public sealed record ChargeView(Guid Id, Guid ContractId, string BillingPeriod, DateOnly DueDate, decimal BaseRentAmount,
    decimal MaintenanceAmount, decimal LateFeeAmount, decimal TotalAmount, ChargeStatus Status,
    DateTimeOffset? ReceiptUploadedAt, DateTimeOffset? PaidAt, Guid? ReviewedByUserId, string? RejectionReason, string RowVersion,
    decimal PaidAmount, decimal BalanceRemaining, DateTimeOffset? LastPaymentAt,
    ChargeKind Kind, string Concept, string? Description)
{
    public static ChargeView From(RentCharge charge) =>
        new(charge.Id, charge.ContractId, BillingMonth.From(charge.BillingPeriod).ToString(), charge.DueDate,
            charge.BaseRentAmount, charge.MaintenanceAmount, charge.LateFeeAmount, charge.TotalAmount, charge.Status,
            charge.ReceiptUploadedAt, charge.PaidAt, charge.ReviewedByUserId, charge.RejectionReason,
            Convert.ToBase64String(charge.RowVersion), charge.PaidAmount, charge.BalanceRemaining, charge.LastPaymentAt,
            charge.Kind, charge.Concept, charge.Description);
}

public sealed record ChargePaymentView(Guid Id, Guid RentChargeId, decimal Amount, PaymentMethod Method, string? Reference,
    string? Notes, DateTimeOffset PaidAt, Guid RecordedByUserId)
{
    public static ChargePaymentView From(ChargePayment payment) =>
        new(payment.Id, payment.RentChargeId, payment.Amount, payment.Method, payment.Reference,
            payment.Notes, payment.PaidAt, payment.RecordedByUserId);
}

public sealed record InvoiceView(Guid Id, Guid RentChargeId, Guid? FiscalUuid, string? Series, string? Folio,
    InvoiceStatus Status, DateTimeOffset? StampedAt)
{
    public static InvoiceView From(Invoice invoice) =>
        new(invoice.Id, invoice.RentChargeId, invoice.FiscalUuid, invoice.Series, invoice.Folio, invoice.Status, invoice.StampedAt);
}

public sealed record AuditView(Guid Id, Guid? UserId, string EntityName, Guid EntityId, string Action,
    string? OldValuesJson, string NewValuesJson, DateTimeOffset CreatedAt)
{
    public static AuditView From(AuditLog log) =>
        new(log.Id, log.UserId, log.EntityName, log.EntityId, log.Action, log.OldValuesJson, log.NewValuesJson, log.CreatedAt);
}

public sealed record DocumentDownload(Stream Content, string ContentType, string FileName);
public sealed record BillingCycleView(string BillingPeriod, int ChargesCreated, int ChargesOverdue);
public sealed record CollectionMonth(string Month, decimal CollectedAmount, decimal PendingAmount, decimal OverdueAmount);
public sealed record DashboardView(string Month, decimal ExpectedMonthlyIncome, decimal CollectedAmount,
    decimal OverdueBalance, decimal OccupancyRate, int ExpiringContractsCount, int ExpiringContractsIn60Days,
    IReadOnlyList<CollectionMonth> CollectionSeries, decimal? ExpensesTotal, decimal? NetIncome);

public readonly record struct Page(int Number, int Size)
{
    public static Page Create(int? page, int? size) => new(Math.Clamp(page ?? 1, 1, 1_000_000), Math.Clamp(size ?? 50, 1, 100));
    public IQueryable<T> Apply<T>(IQueryable<T> sorted) => sorted.Skip((Number - 1) * Size).Take(Size);
}

