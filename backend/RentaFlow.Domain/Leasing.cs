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
        DateOnly endDate, LeaseTerms terms, DateOnly today, Guid? renewedFromId = null) : base(organizationId)
    {
        if (endDate < startDate || !terms.IsValid)
            throw new DomainInvariantException("Las fechas o condiciones del contrato son inválidas.");
        UnitId = unitId;
        LeaseTenantId = leaseTenantId;
        RenewedFromId = renewedFromId;
        StartDate = startDate;
        EndDate = endDate;
        SetTerms(terms);
        UpdateStatus(today);
    }

    public Guid UnitId { get; private set; }
    public Guid LeaseTenantId { get; private set; }
    public Guid? RenewedFromId { get; private set; }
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

    public bool IsBillable(BillingMonth month) => ReservesUnit && Covers(month);

    public bool StartsWithBilledPeriod(IReadOnlySet<Guid> coveredContracts, IReadOnlySet<Guid> billedContracts,
        BillingMonth month) => RenewedFromId is { } prior && BillingMonth.From(StartDate) == month &&
        (coveredContracts.Contains(prior) || billedContracts.Contains(prior));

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

    public DomainError? CloseForRenewal(DateOnly nextStart, DateOnly today)
    {
        if (!ReservesUnit || nextStart < today || nextStart <= StartDate)
            return new("contract.renewal", "La renovación no puede comenzar antes de hoy ni del inicio del contrato anterior.");
        var lastDay = nextStart.AddDays(-1);
        TerminatedOn = lastDay < EndDate ? lastDay : EndDate;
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
    public const string MonthlyConcept = "Renta mensual";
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
    public ChargeKind Kind { get; private set; }
    public string Concept { get; private set; } = MonthlyConcept;
    public string? Description { get; private set; }
    public DateOnly BillingPeriod { get; private set; }
    public DateOnly DueDate { get; private set; }
    public decimal BaseRentAmount { get; private set; }
    public decimal MaintenanceAmount { get; private set; }
    public decimal LateFeeAmount { get; private set; }
    public decimal TotalAmount { get; private set; }
    public decimal PaidAmount { get; private set; }
    public decimal BalanceRemaining => TotalAmount - PaidAmount;
    public ChargeStatus Status { get; private set; }
    public string? ReceiptFileKey { get; private set; }
    public DateTimeOffset? ReceiptUploadedAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public DateTimeOffset? LastPaymentAt { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public string? RejectionReason { get; private set; }

    [Timestamp]
    public byte[] RowVersion { get; private set; } = [];

    public bool CanSubmitReceipt =>
        Status is ChargeStatus.Pending or ChargeStatus.Overdue or ChargeStatus.Rejected or ChargeStatus.PartiallyPaid;

    public static RentCharge Extraordinary(Contract contract, BillingMonth period, DateOnly dueDate,
        string concept, string? description, decimal amount)
    {
        if (string.IsNullOrWhiteSpace(concept) || concept.Length > 120 || description?.Length > 400 ||
            amount <= 0 || !Mxn.IsAmount(amount))
            throw new DomainInvariantException("Los datos del cargo extraordinario son inválidos.");
        return new RentCharge(contract, period)
        {
            Kind = ChargeKind.Extraordinary,
            Concept = concept.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            DueDate = dueDate,
            BaseRentAmount = 0,
            MaintenanceAmount = 0,
            TotalAmount = amount,
        };
    }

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

    public (ChargePayment? Payment, DomainError? Error) ApprovePayment(Guid userId, PaymentDetails details)
    {
        if (Status != ChargeStatus.UnderReview || ReceiptFileKey is null)
            return (null, new("charge.approve", "Solo se puede aprobar un cargo en revisión con comprobante."));

        var result = RecordPayment(userId, details);
        if (result.Payment is not null)
            ReviewedByUserId = userId;
        return result;
    }

    public (ChargePayment? Payment, DomainError? Error) RecordPayment(Guid userId, PaymentDetails details)
    {
        if (Status == ChargeStatus.Paid)
            return (null, new("charge.paid", "El cargo ya está liquidado."));
        if (userId == Guid.Empty || !PaymentDetails.IsValidAmount(details.Amount) || !Enum.IsDefined(details.Method) ||
            details.Reference?.Length > 100 || details.Notes?.Length > 300)
            return (null, new("payment.details", "Los datos del pago son inválidos."));
        if (details.Amount > BalanceRemaining)
            return (null, new("payment.balance", "El pago supera el saldo pendiente del cargo."));

        var payment = new ChargePayment(this, details, userId);
        PaidAmount += payment.Amount;
        RejectionReason = null;
        if (LastPaymentAt is null || payment.PaidAt > LastPaymentAt)
            LastPaymentAt = payment.PaidAt;
        if (BalanceRemaining == 0)
        {
            Status = ChargeStatus.Paid;
            PaidAt = LastPaymentAt;
        }
        else
        {
            Status = ChargeStatus.PartiallyPaid;
        }
        return (payment, null);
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
        TotalAmount += amount;
        Status = ChargeStatus.Overdue;
        return null;
    }

    public DomainError? ApplyManualLateFee(decimal amount, DateOnly today)
    {
        if (!CanSubmitReceipt || DueDate >= today || LateFeeAmount > 0 || amount <= 0 || !Mxn.IsAmount(amount))
            return new("charge.late_fee", "La mora manual requiere saldo vencido, sin revisión ni mora previa.");
        LateFeeAmount = amount;
        TotalAmount += amount;
        if (Status == ChargeStatus.Pending)
            Status = ChargeStatus.Overdue;
        return null;
    }
}

