using System.ComponentModel.DataAnnotations;

namespace RentaFlow.Domain;

public sealed record LeaseTerms(decimal MonthlyRent, decimal MaintenanceFee, int PaymentDueDay,
    LateFeeType LateFeeType, decimal LateFeeValue, decimal SecurityDeposit)
{
    public bool IsValid => Mxn.IsAmount(MonthlyRent) && MonthlyRent > 0 &&
        Mxn.IsAmount(MaintenanceFee) && Mxn.IsAmount(SecurityDeposit) &&
        PaymentDueDay is >= 1 and <= 28 && Enum.IsDefined(LateFeeType) && Mxn.IsAmount(LateFeeValue) &&
        (LateFeeType != LateFeeType.Percentage || LateFeeValue <= 100);

    public decimal CalculateLateFee(decimal baseRent) => CalculateLateFee(LateFeeType, LateFeeValue, baseRent);

    public static decimal CalculateLateFee(LateFeeType type, decimal value, decimal baseRent) =>
        type == LateFeeType.Fixed ? value : Mxn.Round(baseRent * value / 100m);
}

public sealed class Contract : TenantEntity
{
    private Contract() { }

    public Contract(Guid organizationId, Guid unitId, Guid leaseTenantId, DateOnly startDate,
        DateOnly endDate, LeaseTerms terms, DateOnly today) : base(organizationId)
    {
        if (endDate < startDate || !terms.IsValid)
            throw new DomainInvariantException("Las fechas o condiciones del contrato son inválidas.");
        UnitId = unitId;
        LeaseTenantId = leaseTenantId;
        StartDate = startDate;
        EndDate = endDate;
        SetTerms(terms);
        UpdateStatus(today);
    }

    public Guid UnitId { get; private set; }
    public Guid LeaseTenantId { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }
    public DateOnly? TerminatedOn { get; private set; }
    public decimal MonthlyRent { get; private set; }
    public decimal MaintenanceFee { get; private set; }
    public int PaymentDueDay { get; private set; }
    public LateFeeType LateFeeType { get; private set; }
    public decimal LateFeeValue { get; private set; }
    public decimal SecurityDeposit { get; private set; }
    public ContractStatus Status { get; private set; }

    [Timestamp]
    public byte[] RowVersion { get; private set; } = [];

    public LeaseTerms Terms => new(MonthlyRent, MaintenanceFee, PaymentDueDay, LateFeeType, LateFeeValue, SecurityDeposit);
    public DateOnly EffectiveEnd => TerminatedOn is { } ended && ended < EndDate ? ended : EndDate;
    public bool ReservesUnit => Status is ContractStatus.Active or ContractStatus.ExpiringSoon;

    public bool Overlaps(Guid unitId, DateOnly start, DateOnly end) =>
        UnitId == unitId && StartDate <= EffectiveEnd && start <= EffectiveEnd && end >= StartDate;

    public bool IsBillable(BillingMonth month) =>
        ReservesUnit && StartDate <= month.LastDay && EndDate >= month.FirstDay;

    public bool Covers(BillingMonth month) =>
        StartDate <= EffectiveEnd && StartDate <= month.LastDay && EffectiveEnd >= month.FirstDay;

    public void UpdateStatus(DateOnly today)
    {
        if (Status == ContractStatus.Terminated)
            return;
        Status = EndDate < today ? ContractStatus.Expired
            : EndDate.DayNumber - today.DayNumber <= 30 ? ContractStatus.ExpiringSoon
            : ContractStatus.Active;
    }

    public DomainError? ChangeTerms(LeaseTerms terms, DateOnly today)
    {
        if (!ReservesUnit || EndDate < today)
            return new("contract.closed", "El contrato ya está cerrado.");
        if (!terms.IsValid)
            return new("contract.terms", "Las condiciones del contrato son inválidas.");
        SetTerms(terms);
        return null;
    }

    public DomainError? Terminate(DateOnly today)
    {
        if (!ReservesUnit || EndDate < today)
            return new("contract.closed", "El contrato ya está cerrado.");
        TerminatedOn = today;
        Status = ContractStatus.Terminated;
        return null;
    }

    private void SetTerms(LeaseTerms terms) =>
        (MonthlyRent, MaintenanceFee, PaymentDueDay, LateFeeType, LateFeeValue, SecurityDeposit) =
        (terms.MonthlyRent, terms.MaintenanceFee, terms.PaymentDueDay, terms.LateFeeType,
            terms.LateFeeValue, terms.SecurityDeposit);
}

public sealed class RentCharge : TenantEntity
{
    private RentCharge() { }

    public RentCharge(Contract contract, BillingMonth month) : base(contract.OrganizationId)
    {
        ContractId = contract.Id;
        BillingPeriod = month.FirstDay;
        var dueDay = Math.Max(contract.PaymentDueDay,
            contract.StartDate > month.FirstDay ? contract.StartDate.Day : 1);
        DueDate = month.FirstDay.AddDays(dueDay - 1);
        BaseRentAmount = contract.MonthlyRent;
        MaintenanceAmount = contract.MaintenanceFee;
        TotalAmount = BaseRentAmount + MaintenanceAmount;
    }

    public Guid ContractId { get; private set; }
    public DateOnly BillingPeriod { get; private set; }
    public DateOnly DueDate { get; private set; }
    public decimal BaseRentAmount { get; private set; }
    public decimal MaintenanceAmount { get; private set; }
    public decimal LateFeeAmount { get; private set; }
    public decimal TotalAmount { get; private set; }
    public ChargeStatus Status { get; private set; }
    public string? ReceiptFileKey { get; private set; }
    public DateTimeOffset? ReceiptUploadedAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public string? RejectionReason { get; private set; }

    [Timestamp]
    public byte[] RowVersion { get; private set; } = [];

    public bool CanSubmitReceipt => Status is ChargeStatus.Pending or ChargeStatus.Overdue or ChargeStatus.Rejected;

    public DomainError? SubmitReceipt(string fileKey, DateTimeOffset now)
    {
        if (!CanSubmitReceipt || string.IsNullOrWhiteSpace(fileKey))
            return new("charge.receipt", "El cargo no admite un comprobante en su estado actual.");
        ReceiptFileKey = fileKey;
        ReceiptUploadedAt = now;
        ReviewedByUserId = null;
        RejectionReason = null;
        Status = ChargeStatus.UnderReview;
        return null;
    }

    public DomainError? ApprovePayment(Guid userId, DateTimeOffset now)
    {
        if (Status != ChargeStatus.UnderReview || ReceiptFileKey is null || userId == Guid.Empty)
            return new("charge.approve", "Solo se puede aprobar un cargo en revisión con comprobante.");
        ReviewedByUserId = userId;
        PaidAt = now;
        Status = ChargeStatus.Paid;
        return null;
    }

    public DomainError? RejectPayment(Guid userId, string reason)
    {
        if (Status != ChargeStatus.UnderReview || ReceiptFileKey is null || userId == Guid.Empty ||
            string.IsNullOrWhiteSpace(reason))
            return new("charge.reject", "Solo se puede rechazar un cargo en revisión con un motivo.");
        ReviewedByUserId = userId;
        RejectionReason = reason.Trim();
        Status = ChargeStatus.Rejected;
        return null;
    }

    public DomainError? ApplyLateFee(decimal amount, DateOnly today)
    {
        if (Status != ChargeStatus.Pending || DueDate >= today || !Mxn.IsAmount(amount))
            return new("charge.late_fee", "La mora requiere un cargo pendiente con fecha de pago vencida.");
        LateFeeAmount = amount;
        TotalAmount = BaseRentAmount + MaintenanceAmount + amount;
        Status = ChargeStatus.Overdue;
        return null;
    }
}

