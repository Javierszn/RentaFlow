namespace RentaFlow.Domain;

public enum ExpenseCategory { Mantenimiento, Servicios, Vigilancia, Limpieza, Impuestos, Otro }

public sealed class Expense : TenantEntity
{
    private Expense() { }

    public Expense(Guid organizationId, Guid? propertyId, ExpenseCategory category, string description, decimal amount,
        DateOnly expenseDate, string? reference, Guid recordedByUserId, DateTimeOffset now) : base(organizationId)
    {
        if (!Enum.IsDefined(category) || string.IsNullOrWhiteSpace(description) || description.Length > 250 ||
            amount <= 0 || !Mxn.IsAmount(amount) || reference?.Length > 100 || recordedByUserId == Guid.Empty)
            throw new DomainInvariantException("Los datos del gasto son inválidos.");
        PropertyId = propertyId;
        Category = category;
        Description = description.Trim();
        Amount = amount;
        ExpenseDate = expenseDate;
        Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        RecordedByUserId = recordedByUserId;
        CreatedAt = now.ToUniversalTime();
    }

    public Guid? PropertyId { get; private set; }
    public ExpenseCategory Category { get; private set; }
    public string Description { get; private set; } = "";
    public decimal Amount { get; private set; }
    public DateOnly ExpenseDate { get; private set; }
    public string? Reference { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}

