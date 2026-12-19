namespace RentaFlow.Domain;

public sealed class Invoice : TenantEntity
{
    private Invoice() { }

    public Invoice(RentCharge charge) : base(charge.OrganizationId)
    {
        if (charge.Status != ChargeStatus.Paid)
            throw new DomainInvariantException("La factura requiere un cargo pagado.");
        RentChargeId = charge.Id;
    }

    public Guid RentChargeId { get; private set; }
    public Guid? FiscalUuid { get; private set; }
    public string? Series { get; private set; }
    public string? Folio { get; private set; }
    public InvoiceStatus Status { get; private set; }
    public string? XmlFileKey { get; private set; }
    public string? PdfFileKey { get; private set; }
    public DateTimeOffset? StampedAt { get; private set; }

    public DomainError? Request()
    {
        if (Status != InvoiceStatus.Unbilled)
            return new("invoice.request", "La factura ya fue solicitada.");
        Status = InvoiceStatus.Requested;
        return null;
    }

    public DomainError? Stamp(Guid uuid, string series, string folio, string xmlKey, string pdfKey, DateTimeOffset now)
    {
        if (Status != InvoiceStatus.Requested || uuid == Guid.Empty ||
            new[] { series, folio, xmlKey, pdfKey }.Any(string.IsNullOrWhiteSpace))
            return new("invoice.stamp", "La factura no está lista para timbrar.");
        (FiscalUuid, Series, Folio, XmlFileKey, PdfFileKey, StampedAt, Status) =
            (uuid, series, folio, xmlKey, pdfKey, now, InvoiceStatus.Stamped);
        return null;
    }
}

public sealed class AuditLog : TenantEntity
{
    private AuditLog() { }

    public AuditLog(Guid organizationId, Guid? userId, string entityName, Guid entityId,
        string action, string? oldValuesJson, string newValuesJson, DateTimeOffset now) : base(organizationId) =>
        (UserId, EntityName, EntityId, Action, OldValuesJson, NewValuesJson, CreatedAt) =
        (userId, entityName, entityId, action, oldValuesJson, newValuesJson, now);

    public Guid? UserId { get; private set; }
    public string EntityName { get; private set; } = "";
    public Guid EntityId { get; private set; }
    public string Action { get; private set; } = "";
    public string? OldValuesJson { get; private set; }
    public string NewValuesJson { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
}

