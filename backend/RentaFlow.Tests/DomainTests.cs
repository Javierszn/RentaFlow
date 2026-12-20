using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RentaFlow.Domain;
using RentaFlow.Infrastructure.Persistence;
using Xunit;

namespace RentaFlow.Tests;

public sealed class DomainTests
{
    private static readonly DateOnly Today = new(2026, 6, 18);
    private static readonly DateTimeOffset Now = new(2026, 6, 18, 18, 0, 0, TimeSpan.Zero);
    private static readonly Guid Reviewer = Guid.NewGuid();

    [Fact]
    public void ChargeRequiresReceiptAndRejectsRepeatApproval()
    {
        var charge = NewCharge(NewContract());
        var details = new PaymentDetails(charge.TotalAmount, PaymentMethod.Transfer, Now);
        charge.ApprovePayment(Reviewer, details).Error!.Code.Should().Be("charge.approve");
        charge.SubmitReceipt("payment.pdf", Now).Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.UnderReview);
        charge.SubmitReceipt("other.pdf", Now).Should().NotBeNull();
        charge.ApprovePayment(Reviewer, details).Error.Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.Paid);
        charge.PaidAt.Should().Be(Now);
        charge.ReviewedByUserId.Should().Be(Reviewer);
        charge.ApprovePayment(Reviewer, details).Error.Should().NotBeNull();
        charge.RejectPayment(Reviewer, "duplicate").Should().NotBeNull();
    }

    [Fact]
    public void RejectedChargeCanBeSubmittedAgainAndClearsReviewFields()
    {
        var charge = NewCharge(NewContract());
        charge.SubmitReceipt("original.jpg", Now);
        charge.RejectPayment(Reviewer, " ").Should().NotBeNull();
        charge.RejectPayment(Reviewer, "El importe no coincide.").Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.Rejected);
        charge.RejectionReason.Should().NotBeNullOrWhiteSpace();
        charge.SubmitReceipt("corregido.png", Now.AddHours(2)).Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.UnderReview);
        charge.ReceiptFileKey.Should().Be("corregido.png");
        charge.RejectionReason.Should().BeNull();
        charge.ReviewedByUserId.Should().BeNull();
    }

    [Fact]
    public void DirectPaymentCreatesLedgerEntryWithoutReceipt()
    {
        var charge = NewCharge(NewContract());
        var result = charge.RecordPayment(Reviewer, new PaymentDetails(charge.TotalAmount, PaymentMethod.Cash, Now));

        result.Error.Should().BeNull();
        result.Payment!.OrganizationId.Should().Be(charge.OrganizationId);
        result.Payment.RentChargeId.Should().Be(charge.Id);
        result.Payment.RecordedByUserId.Should().Be(Reviewer);
        charge.ReceiptFileKey.Should().BeNull();
        charge.PaidAmount.Should().Be(charge.TotalAmount);
        charge.BalanceRemaining.Should().Be(0);
        charge.Status.Should().Be(ChargeStatus.Paid);
        charge.PaidAt.Should().Be(Now);
        charge.RecordPayment(Reviewer, new PaymentDetails(.01m, PaymentMethod.Card, Now)).Error!.Code.Should().Be("charge.paid");
    }

    [Fact]
    public void AccumulatesExactAmountsAndAllowsPartialReceiptApproval()
    {
        var charge = NewCharge(NewContract());
        charge.RecordPayment(Reviewer, new PaymentDetails(100.01m, PaymentMethod.Cash, Now)).Error.Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.PartiallyPaid);
        charge.PaidAt.Should().BeNull();
        charge.RecordPayment(Reviewer, new PaymentDetails(charge.BalanceRemaining + .01m, PaymentMethod.Card, Now))
            .Error!.Code.Should().Be("payment.balance");
        charge.RecordPayment(Reviewer, new PaymentDetails(.005m, PaymentMethod.Transfer, Now))
            .Error!.Code.Should().Be("payment.details");
        charge.PaidAmount.Should().Be(100.01m);
        charge.SubmitReceipt("partial.png", Now).Should().BeNull();
        charge.ApprovePayment(Reviewer, new PaymentDetails(300.09m, PaymentMethod.Transfer, Now.AddHours(1)))
            .Payment!.Amount.Should().Be(300.09m);
        charge.Status.Should().Be(ChargeStatus.PartiallyPaid);
        charge.PaidAmount.Should().Be(400.10m);
        charge.RecordPayment(Reviewer, new PaymentDetails(charge.BalanceRemaining, PaymentMethod.Check, Now.AddDays(-1)))
            .Error.Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.Paid);
        charge.PaidAt.Should().Be(Now.AddHours(1));
        charge.LastPaymentAt.Should().Be(charge.PaidAt);
    }

    [Theory]
    [InlineData(LateFeeType.Fixed, 350, 350)]
    [InlineData(LateFeeType.Percentage, 5, 500.01)]
    public void CalculatesMxnLateFeeOnceAndKeepsItWhenReceiptIsSubmitted(LateFeeType kind, decimal rate, decimal expected)
    {
        var contract = NewContract(kind, rate);
        var charge = NewCharge(contract);
        charge.ApplyLateFee(5, charge.DueDate).Should().NotBeNull();
        var fee = contract.Terms.CalculateLateFee(charge.BaseRentAmount);
        fee.Should().Be(expected);
        charge.ApplyLateFee(fee, Today).Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.Overdue);
        charge.TotalAmount.Should().Be(11_000.10m + expected);
        charge.ApplyLateFee(fee, Today.AddDays(1)).Should().NotBeNull();
        charge.SubmitReceipt("evidence.pdf", Now).Should().BeNull();
        charge.LateFeeAmount.Should().Be(expected);
    }

    [Fact]
    public void ContractsOverlapOnInclusiveDatesForTheSameUnitOnly()
    {
        var contract = NewContract();
        contract.Overlaps(contract.UnitId, contract.EndDate, contract.EndDate.AddMonths(1)).Should().BeTrue();
        contract.Overlaps(contract.UnitId, contract.EndDate.AddDays(1), contract.EndDate.AddMonths(1)).Should().BeFalse();
        contract.Overlaps(Guid.NewGuid(), contract.StartDate, contract.EndDate).Should().BeFalse();
        contract.Terminate(Today).Should().BeNull();
        contract.Overlaps(contract.UnitId, Today.AddDays(1), contract.EndDate).Should().BeFalse();
    }

    [Fact]
    public void BillingRecognizesMexicoMonthAndContractStartDay()
    {
        BillingMonth.TryParse("2026-06", out var month).Should().BeTrue();
        BillingMonth.TryParse("2026-6", out _).Should().BeFalse();
        var contract = new Contract(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            new DateOnly(2026, 6, 28), new DateOnly(2027, 6, 27),
            new LeaseTerms(12000m, 1000m, 5, LateFeeType.Fixed, 300m, 12000m), Today);
        contract.IsBillable(month).Should().BeTrue();
        new RentCharge(contract, month).DueDate.Should().Be(new DateOnly(2026, 6, 28));
    }

    [Fact]
    public void ExtraordinaryChargeKeepsRentSeparateAndPreservesAnAbonoWhenApplyingMora()
    {
        var extra = RentCharge.Extraordinary(NewContract(), BillingMonth.From(Today), Today.AddDays(-2),
            " Agua ", " Consumo de junio ", 1500.50m);
        extra.Kind.Should().Be(ChargeKind.Extraordinary);
        extra.Concept.Should().Be("Agua");
        extra.Description.Should().Be("Consumo de junio");
        extra.BaseRentAmount.Should().Be(0);
        extra.MaintenanceAmount.Should().Be(0);
        extra.RecordPayment(Reviewer, new PaymentDetails(500m, PaymentMethod.Cash, Now)).Error.Should().BeNull();
        extra.ApplyManualLateFee(30m, Today).Should().BeNull();
        extra.ApplyManualLateFee(30m, Today).Should().NotBeNull();
        extra.Status.Should().Be(ChargeStatus.PartiallyPaid);
        extra.BalanceRemaining.Should().Be(1030.50m);
    }

    [Fact]
    public void RenewalClosesPriorContractOneDayBeforeNewStartWithoutDateOverlap()
    {
        var prior = NewContract();
        var start = Today.AddDays(5);
        prior.CloseForRenewal(Today.AddDays(-1), Today).Should().NotBeNull();
        prior.CloseForRenewal(start, Today).Should().BeNull();
        prior.ReservesUnit.Should().BeFalse();
        prior.EffectiveEnd.Should().Be(start.AddDays(-1));
        prior.Overlaps(prior.UnitId, start, start.AddYears(1)).Should().BeFalse();
    }

    [Fact]
    public void SqlServerMigrationContainsTenantKeysRowversionsAndUniquenessConstraints()
    {
        using var db = new DesignTimeFactory().CreateDbContext([]);
        var script = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        script.Should().Contain("[RowVersion] rowversion NOT NULL");
        script.Should().Contain("CREATE UNIQUE INDEX [IX_RentCharges_ContractId_BillingPeriod]");
        script.Should().Contain("WHERE [Kind] = 0");
        script.Should().Contain("CREATE UNIQUE INDEX [UX_Contracts_ReservedUnit]");
        script.Should().Contain("WHERE [Status] IN (0, 1)");
        script.Should().Contain("FOREIGN KEY ([OrganizationId], [ContractId])");
        script.Should().Contain("decimal(18,2)");
        script.Should().Contain("FOREIGN KEY ([OrganizationId], [RentChargeId])");
        script.Should().Contain("SET [PaidAmount] = [TotalAmount]");
    }

    private static Contract NewContract(LateFeeType kind = LateFeeType.Percentage, decimal rate = 5m) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Today.AddMonths(-3), Today.AddMonths(6),
            new LeaseTerms(10_000.10m, 1000m, 5, kind, rate, 10_000m), Today);

    private static RentCharge NewCharge(Contract contract) => new(contract, BillingMonth.From(Today));
}

