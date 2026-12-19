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
        charge.ApprovePayment(Reviewer, Now)!.Code.Should().Be("charge.approve");
        charge.SubmitReceipt("payment.pdf", Now).Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.UnderReview);
        charge.SubmitReceipt("other.pdf", Now).Should().NotBeNull();
        charge.ApprovePayment(Reviewer, Now).Should().BeNull();
        charge.Status.Should().Be(ChargeStatus.Paid);
        charge.PaidAt.Should().Be(Now);
        charge.ReviewedByUserId.Should().Be(Reviewer);
        charge.ApprovePayment(Reviewer, Now.AddMinutes(1)).Should().NotBeNull();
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
    public void SqlServerMigrationContainsTenantKeysRowversionsAndUniquenessConstraints()
    {
        using var db = new DesignTimeFactory().CreateDbContext([]);
        var script = db.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        script.Should().Contain("[RowVersion] rowversion NOT NULL");
        script.Should().Contain("CREATE UNIQUE INDEX [IX_RentCharges_ContractId_BillingPeriod]");
        script.Should().Contain("CREATE UNIQUE INDEX [UX_Contracts_ReservedUnit]");
        script.Should().Contain("WHERE [Status] IN (0, 1)");
        script.Should().Contain("FOREIGN KEY ([OrganizationId], [ContractId])");
        script.Should().Contain("decimal(18,2)");
    }

    private static Contract NewContract(LateFeeType kind = LateFeeType.Percentage, decimal rate = 5m) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Today.AddMonths(-3), Today.AddMonths(6),
            new LeaseTerms(10_000.10m, 1000m, 5, kind, rate, 10_000m), Today);

    private static RentCharge NewCharge(Contract contract) => new(contract, BillingMonth.From(Today));
}

