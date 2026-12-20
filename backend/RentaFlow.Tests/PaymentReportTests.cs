using System.Net;
using System.Net.Http.Json;
using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using RentaFlow.Application;
using RentaFlow.Domain;
using RentaFlow.Infrastructure;
using Xunit;

namespace RentaFlow.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task DirectPaymentUsesBalanceAndIsAuditedWithoutReceipt()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        var lease = await CreateLeaseAsync(admin, dueDay: 5);
        using var tenant = await LoginClientAsync(organization, lease.User.Email);
        using var other = await LoginClientAsync(await factory.ProvisionAsync());
        await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        var charge = (await GetAsync<ChargeView[]>(admin, "/api/charges")).Should().ContainSingle().Subject;
        var url = $"/api/charges/{charge.Id}/payments";
        var cash = new RecordPaymentRequest(2_100.50m, PaymentMethod.Cash, "Caja-18", "Abono en oficina", new DateOnly(2026, 6, 16));
        await ExpectAsync(tenant.PostAsJsonAsync(url, cash, Json), HttpStatusCode.Forbidden);
        await ExpectAsync(tenant.GetAsync(url), HttpStatusCode.Forbidden);
        await ExpectAsync(other.PostAsJsonAsync(url, cash, Json), HttpStatusCode.NotFound);
        await ExpectAsync(other.GetAsync(url), HttpStatusCode.NotFound);
        await ExpectAsync(admin.PostAsJsonAsync(url, cash with { Amount = 0 }, Json), HttpStatusCode.BadRequest);
        await ExpectAsync(admin.PostAsJsonAsync(url, cash with { PaidOn = RentaFlowFactory.Today.AddDays(1) }, Json),
            HttpStatusCode.BadRequest);

        var first = await PostAsync<ChargeView>(admin, url, cash);
        first.Status.Should().Be(ChargeStatus.PartiallyPaid);
        first.PaidAmount.Should().Be(cash.Amount);
        first.BalanceRemaining.Should().Be(charge.TotalAmount - cash.Amount);
        first.ReceiptUploadedAt.Should().BeNull();
        first.PaidAt.Should().BeNull();
        first.RowVersion.Should().NotBe(charge.RowVersion);

        var ledger = (await GetAsync<ChargePaymentView[]>(admin, url)).Should().ContainSingle().Subject;
        var profile = await GetAsync<SessionView>(admin, "/api/auth/session");
        ledger.RecordedByUserId.Should().Be(profile.UserId);
        ledger.Reference.Should().Be(cash.Reference);
        ledger.Notes.Should().Be(cash.Notes);
        DateOnly.FromDateTime(BusinessCalendar.LocalTime(ledger.PaidAt).DateTime).Should().Be(cash.PaidOn!.Value);
        (await GetAsync<AuditView[]>(admin, $"/api/audit?entityId={ledger.Id}")).Should().ContainSingle(log =>
            log.EntityName == nameof(ChargePayment) && log.UserId == profile.UserId);

        var partial = await GetAsync<DashboardView>(admin, $"/api/dashboard/summary?month={RentaFlowFactory.Period}");
        partial.CollectedAmount.Should().Be(cash.Amount);
        partial.OverdueBalance.Should().Be(first.BalanceRemaining);
        partial.CollectionSeries[^1].CollectedAmount.Should().Be(cash.Amount);

        using var pdf = await tenant.GetAsync($"/api/charges/{charge.Id}/payment-receipt");
        pdf.StatusCode.Should().Be(HttpStatusCode.OK);
        pdf.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        (await pdf.Content.ReadAsByteArrayAsync()).Take(5).Should().Equal("%PDF-"u8.ToArray());

        await ExpectAsync(admin.PostAsJsonAsync(url, cash with { Amount = first.BalanceRemaining + .01m }, Json),
            HttpStatusCode.Conflict);
        var complete = await PostAsync<ChargeView>(admin, url,
            new RecordPaymentRequest(first.BalanceRemaining, PaymentMethod.Card));
        complete.Status.Should().Be(ChargeStatus.Paid);
        complete.PaidAmount.Should().Be(charge.TotalAmount);
        complete.BalanceRemaining.Should().Be(0);
        complete.PaidAt.Should().NotBeNull();
        await ExpectAsync(admin.PostAsJsonAsync(url, cash, Json), HttpStatusCode.Conflict);
        (await GetAsync<ChargePaymentView[]>(admin, url)).Sum(x => x.Amount).Should().Be(charge.TotalAmount);
    }

    [Fact]
    public async Task ReceiptApprovalCanPostAnInstallmentThenSettleRemainingWithEmptyBody()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        var lease = await CreateLeaseAsync(admin);
        using var tenant = await LoginClientAsync(organization, lease.User.Email);
        await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        var charge = (await GetAsync<ChargeView[]>(admin, "/api/charges")).Should().ContainSingle().Subject;
        var route = $"/api/charges/{charge.Id}";

        await ExpectAsync(UploadAsync(tenant, charge.Id, Png, "primer-abono.png"), HttpStatusCode.OK);
        var approved = await PostAsync<ChargeView>(admin, route + "/approve",
            new ApprovePaymentRequest(1000.20m, PaymentMethod.Transfer, "TR-001"));
        approved.Status.Should().Be(ChargeStatus.PartiallyPaid);
        approved.PaidAmount.Should().Be(1000.20m);

        await ExpectAsync(UploadAsync(tenant, charge.Id, Png, "liquidacion.png"), HttpStatusCode.OK);
        var paid = await PostAsync<ChargeView>(admin, route + "/approve");
        paid.Status.Should().Be(ChargeStatus.Paid);
        paid.BalanceRemaining.Should().Be(0);
        var ledger = await GetAsync<ChargePaymentView[]>(admin, route + "/payments");
        ledger.Should().HaveCount(2);
        ledger.Should().Contain(x => x.Reference == "TR-001" && x.Amount == 1000.20m);
        ledger.Should().Contain(x => x.Reference == null && x.Amount == approved.BalanceRemaining);
    }

    [Fact]
    public async Task ConcurrentPaymentsCannotOverpayOrCommitAnOrphanLedgerEntry()
    {
        using var admin = await LoginClientAsync(await factory.ProvisionAsync());
        await CreateLeaseAsync(admin);
        await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        var charge = (await GetAsync<ChargeView[]>(admin, "/api/charges")).Should().ContainSingle().Subject;
        var url = $"/api/charges/{charge.Id}/payments";
        var payment = new RecordPaymentRequest(10_000m, PaymentMethod.Cash);

        var responses = await Task.WhenAll(admin.PostAsJsonAsync(url, payment, Json), admin.PostAsJsonAsync(url, payment, Json));
        using var first = responses[0];
        using var second = responses[1];
        responses.Select(x => x.StatusCode).Should().BeEquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        (await GetAsync<ChargePaymentView[]>(admin, url)).Should().ContainSingle().Which.Amount.Should().Be(payment.Amount);
        (await GetAsync<ChargeView>(admin, $"/api/charges/{charge.Id}")).PaidAmount.Should().Be(payment.Amount);
    }

    [Fact]
    public async Task ReportsFilterExactDaysRangesPaymentDatesAndTheFullHistory()
    {
        await factory.SeedDemoAsync();
        using var admin = await LoginClientAsync(DbInitializer.DemoOrganizationId, "admin@rentaflow.demo", "RentaFlow!Admin2026");
        using var other = await LoginClientAsync(await factory.ProvisionAsync());
        using var tenant = await LoginClientAsync(DbInitializer.DemoOrganizationId, "oficinas@rentaflow.demo", "RentaFlow!Oficinas2026");
        const string root = "/api/reports/charges";
        var history = await GetAsync<ChargeReportView>(admin, root);
        history.Rows.Should().HaveCountGreaterThan(5);
        history.Summary.TotalCharges.Should().Be(history.Rows.Count);
        history.Summary.ExpectedTotal.Should().Be(history.Rows.Sum(x => x.TotalAmount));
        history.Summary.CollectedTotal.Should().Be(history.Rows.Sum(x => x.PaidAmount));
        history.Summary.PendingBalance.Should().Be(history.Summary.ExpectedTotal - history.Summary.CollectedTotal);

        var day = await GetAsync<ChargeReportView>(admin, root + "?from=2026-06-05&to=2026-06-05");
        day.Rows.Should().ContainSingle().Which.DueDate.Should().Be(new DateOnly(2026, 6, 5));
        var range = await GetAsync<ChargeReportView>(admin, root + "?from=2026-06-01&to=2026-06-12&dateField=dueDate");
        range.Rows.Should().HaveCountGreaterThan(day.Rows.Count).And.HaveCountLessThan(history.Rows.Count);
        range.Rows.Select(x => x.ChargeId).Should().BeEquivalentTo(history.Rows
            .Where(x => x.DueDate >= new DateOnly(2026, 6, 1) && x.DueDate <= new DateOnly(2026, 6, 12))
            .Select(x => x.ChargeId));
        var paged = await GetAsync<ChargeReportView>(admin, root + "?from=2026-06-01&to=2026-06-12&size=1&page=2");
        paged.Summary.Should().Be(range.Summary);
        paged.Rows.Should().ContainSingle().Which.ChargeId.Should().Be(range.Rows[1].ChargeId);

        var paidToday = await GetAsync<ChargeReportView>(admin, root + "?from=2026-06-18&to=2026-06-18&dateField=paidAt&status=PartiallyPaid");
        paidToday.Rows.Should().ContainSingle().Which.PaidAmount.Should().Be(3000m);
        (await GetAsync<ChargeReportView>(admin, root + "?from=2026-06-17&to=2026-06-17&dateField=paidAt")).Rows.Should().BeEmpty();
        var period = await GetAsync<ChargeReportView>(admin, root + "?from=2026-05-01&to=2026-05-01&dateField=billingPeriod");
        period.Rows.Should().ContainSingle().Which.BillingPeriod.Should().Be("2026-05");

        var tower = (await GetAsync<PropertyView[]>(admin, "/api/properties")).Single(x => x.Name == "Torre Bonadea Corporativo");
        var filtered = await GetAsync<ChargeView[]>(admin,
            $"/api/charges?month=2026-06&from=2026-06-05&to=2026-06-05&status=Paid&propertyId={tower.Id}");
        filtered.Should().ContainSingle().Which.Id.Should().Be(day.Rows.Single().ChargeId);
        await ExpectAsync(admin.GetAsync(root + "?from=2026-06-06&to=2026-06-05"), HttpStatusCode.BadRequest);
        await ExpectAsync(other.GetAsync(root + $"?propertyId={tower.Id}"), HttpStatusCode.NotFound);
        await ExpectAsync(tenant.GetAsync(root), HttpStatusCode.Forbidden);
        (await GetAsync<ChargeReportView>(other, root)).Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task ExportsExactFilteredRowsInCleanCsvExcelAndPdf()
    {
        using var admin = await LoginClientAsync(await factory.ProvisionAsync());
        var lease = await CreateLeaseAsync(admin, dueDay: 5);
        await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        var charge = (await GetAsync<ChargeView[]>(admin, "/api/charges")).Should().ContainSingle().Subject;
        await PostAsync<ChargeView>(admin, $"/api/charges/{charge.Id}/payments", new RecordPaymentRequest(500m, PaymentMethod.Transfer));
        var url = $"/api/reports/charges/export?from=2026-06-05&to=2026-06-05&propertyId={lease.Property.Id}&status=PartiallyPaid";

        using var csv = await admin.GetAsync(url + "&format=csv");
        csv.StatusCode.Should().Be(HttpStatusCode.OK);
        csv.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var csvBytes = await csv.Content.ReadAsByteArrayAsync();
        csvBytes.Take(3).Should().Equal(0xef, 0xbb, 0xbf);
        var text = Encoding.UTF8.GetString(csvBytes);
        text.Should().Contain("Pagado MXN,Saldo MXN").And.Contain("\"'=Empresa\"").And.Contain("500.00,15820.00");
        text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(2);

        using var xlsx = await admin.GetAsync(url + "&format=xlsx");
        xlsx.StatusCode.Should().Be(HttpStatusCode.OK);
        xlsx.Content.Headers.ContentDisposition!.FileName.Should().EndWith(".xlsx");
        using var excel = new XLWorkbook(await xlsx.Content.ReadAsStreamAsync());
        excel.Worksheets.Select(sheet => sheet.Name).Should().Equal("Resumen", "Detalle");
        var sheet = excel.Worksheet("Detalle");
        sheet.Cell("C2").GetString().Should().Be("=Empresa");
        sheet.Cell("C2").HasFormula.Should().BeFalse();
        sheet.Cell("K2").GetDouble().Should().Be(500);
        sheet.Cell("K2").Style.NumberFormat.Format.Should().Contain("MXN");
        sheet.Cell("A3").GetString().Should().Be("Totales");
        sheet.Cell("L3").GetDouble().Should().Be(15_820);

        using var pdf = await admin.GetAsync(url + "&format=pdf");
        pdf.StatusCode.Should().Be(HttpStatusCode.OK);
        pdf.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        pdf.Content.Headers.ContentDisposition!.FileName.Should().EndWith(".pdf");
        (await pdf.Content.ReadAsByteArrayAsync()).Take(5).Should().Equal("%PDF-"u8.ToArray());
        await ExpectAsync(admin.GetAsync(url + "&format=tsv"), HttpStatusCode.BadRequest);
        await ExpectAsync(admin.GetAsync("/api/reports/charges/export?format=xlsx&status=Paid"), HttpStatusCode.OK);
    }
}

