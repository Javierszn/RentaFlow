using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using RentaFlow.Application;
using RentaFlow.Domain;
using RentaFlow.Infrastructure;
using Xunit;

namespace RentaFlow.Tests;

public sealed partial class ApiTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a4j0AAAAASUVORK5CYII=");
    private readonly RentaFlowFactory factory = new();

    public Task InitializeAsync() => factory.PrepareAsync();
    public async Task DisposeAsync() => await factory.DisposeAsync();

    [Fact]
    public async Task TenantOnlySeesOwnContractsChargesAndFilesAcrossUsersAndOrganizations()
    {
        await factory.SeedDemoAsync();
        await factory.SeedDemoAsync();
        var demo = DbInitializer.DemoOrganizationId;
        using var tenantA = await LoginClientAsync(demo, "oficinas@rentaflow.demo", "RentaFlow!Oficinas2026");
        using var tenantB = await LoginClientAsync(demo, "consultorios@rentaflow.demo", "RentaFlow!Consultorios2026");
        using var demoAdmin = await LoginClientAsync(demo, "admin@rentaflow.demo", "RentaFlow!Admin2026");
        var profile = await GetAsync<SessionView>(tenantB, "/api/auth/session");
        profile.Role.Should().Be(UserRole.Tenant);
        profile.OrganizationId.Should().Be(demo);
        profile.OrganizationName.Should().Contain("Inmobiliaria Potosina");
        profile.FullName.Should().NotBeNullOrWhiteSpace();
        var otherOrg = await factory.ProvisionAsync();
        using var otherAdmin = await LoginClientAsync(otherOrg);
        var otherProperty = await PostAsync<PropertyView>(otherAdmin, "/api/properties",
            new PropertyRequest("Otra torre", "Av. Real 74", "San Luis Potosí", 4), HttpStatusCode.Created);

        var contractsA = await GetAsync<ContractView[]>(tenantA, "/api/contracts");
        var contractsB = await GetAsync<ContractView[]>(tenantB, "/api/contracts");
        contractsA.Should().HaveCount(2);
        contractsB.Should().HaveCount(2);
        contractsB.Should().OnlyContain(contract => contract.PropertyName == "Plaza Médica Lomas" &&
            contract.UnitCode.StartsWith("CON-"));
        contractsA.Select(x => x.Id).Intersect(contractsB.Select(x => x.Id)).Should().BeEmpty();

        var charges = await GetAsync<ChargeView[]>(tenantB, $"/api/charges?month={RentaFlowFactory.Period}");
        var target = charges.Single(x => x.Status == ChargeStatus.UnderReview);
        using var ownReceipt = await tenantB.GetAsync($"/api/charges/{target.Id}/receipt");
        ownReceipt.StatusCode.Should().Be(HttpStatusCode.OK);
        ownReceipt.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");

        await ExpectAsync(tenantA.GetAsync($"/api/contracts/{target.ContractId}"), HttpStatusCode.NotFound);
        await ExpectAsync(tenantA.GetAsync($"/api/charges/{target.Id}"), HttpStatusCode.NotFound);
        await ExpectAsync(tenantA.GetAsync($"/api/charges/{target.Id}/receipt"), HttpStatusCode.NotFound);
        await ExpectAsync(UploadAsync(tenantA, target.Id, Png, "propio.png"), HttpStatusCode.NotFound);
        await ExpectAsync(tenantB.PostAsync($"/api/charges/{target.Id}/approve", null), HttpStatusCode.Forbidden);
        await ExpectAsync(tenantA.GetAsync("/api/lease-tenants"), HttpStatusCode.Forbidden);
        await ExpectAsync(otherAdmin.GetAsync($"/api/charges/{target.Id}"), HttpStatusCode.NotFound);
        await ExpectAsync(otherAdmin.GetAsync($"/api/contracts/{target.ContractId}"), HttpStatusCode.NotFound);
        await ExpectAsync(demoAdmin.GetAsync($"/api/properties/{otherProperty.Id}"), HttpStatusCode.NotFound);
        (await GetAsync<PropertyView[]>(demoAdmin, "/api/properties")).Should().HaveCount(2);
        var dashboard = await GetAsync<DashboardView>(demoAdmin, $"/api/dashboard/summary?month={RentaFlowFactory.Period}");
        dashboard.CollectionSeries.Should().HaveCount(6).And.OnlyContain(x => x.CollectedAmount > 0);
        dashboard.CollectionSeries[^1].OverdueAmount.Should().Be(dashboard.OverdueBalance);
        dashboard.CollectionSeries[^1].PendingAmount.Should().BePositive();
        dashboard.ExpiringContractsCount.Should().Be(2);
        dashboard.OverdueBalance.Should().BePositive();
        var demoCharges = await GetAsync<ChargeView[]>(demoAdmin, $"/api/charges?month={RentaFlowFactory.Period}");
        demoCharges.Select(x => x.Status).Should().Contain(
            [ChargeStatus.Paid, ChargeStatus.Pending, ChargeStatus.UnderReview, ChargeStatus.Overdue]);
    }

    [Fact]
    public async Task ReceiptReviewAuditDocumentsDashboardAndCsvWorkThroughApi()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        var lease = await CreateLeaseAsync(admin);
        await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        var charge = (await GetAsync<ChargeView[]>(admin, "/api/charges")).Should().ContainSingle().Subject;
        using var tenant = await LoginClientAsync(organization, lease.User.Email);

        await ExpectAsync(UploadAsync(tenant, charge.Id, Png, "false.pdf"), HttpStatusCode.BadRequest);
        using (var accepted = await UploadAsync(tenant, charge.Id, Png, "pago.png"))
        {
            var review = await ReadAsync<ChargeView>(accepted);
            review.Status.Should().Be(ChargeStatus.UnderReview);
            review.RowVersion.Should().NotBe(charge.RowVersion);
        }
        using var file = await tenant.GetAsync($"/api/charges/{charge.Id}/receipt");
        file.StatusCode.Should().Be(HttpStatusCode.OK);
        file.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await file.Content.ReadAsByteArrayAsync()).Should().Equal(Png);

        var accountant = await PostAsync<UserView>(admin, "/api/users",
            new UserRequest("conta@tests.rentaflow.mx", RentaFlowFactory.Password, "Auxiliar contable", UserRole.Accountant),
            HttpStatusCode.Created);
        using var reviewer = await LoginClientAsync(organization, accountant.Email);
        var rejected = await PostAsync<ChargeView>(reviewer, $"/api/charges/{charge.Id}/reject",
            new RejectPaymentRequest("No coincide la referencia."));
        rejected.Status.Should().Be(ChargeStatus.Rejected);
        await ExpectAsync(UploadAsync(tenant, charge.Id, Png, "corregido.png"), HttpStatusCode.OK);
        var paid = await PostAsync<ChargeView>(reviewer, $"/api/charges/{charge.Id}/approve");
        paid.Status.Should().Be(ChargeStatus.Paid);
        paid.ReviewedByUserId.Should().Be(accountant.Id);
        paid.PaidAt.Should().NotBeNull();
        await ExpectAsync(reviewer.PostAsync($"/api/charges/{charge.Id}/approve", null), HttpStatusCode.Conflict);

        var audit = await GetAsync<AuditView[]>(admin, $"/api/audit?entityId={charge.Id}");
        audit.Should().HaveCount(5);
        audit.Should().Contain(x => x.Action == "Created" && x.OldValuesJson == null);
        audit.Should().Contain(x => x.Action == "Updated" && x.UserId == accountant.Id &&
            x.OldValuesJson != null && x.NewValuesJson.Contains("PaidAt"));
        audit.Should().Contain(x => x.Action == "Updated" && x.UserId == lease.User.Id);
        await ExpectAsync(reviewer.GetAsync("/api/audit"), HttpStatusCode.Forbidden);

        using var receipt = await tenant.GetAsync($"/api/charges/{charge.Id}/payment-receipt");
        receipt.StatusCode.Should().Be(HttpStatusCode.OK);
        (await receipt.Content.ReadAsByteArrayAsync()).Take(5).Should().Equal("%PDF-"u8.ToArray());
        var invoice = await PostAsync<InvoiceView>(reviewer, $"/api/charges/{charge.Id}/invoice");
        invoice.Status.Should().Be(InvoiceStatus.Stamped);
        invoice.FiscalUuid.Should().NotBeNull();
        var duplicate = await PostAsync<InvoiceView>(reviewer, $"/api/charges/{charge.Id}/invoice");
        duplicate.Should().Be(invoice);
        using var xml = await tenant.GetAsync($"/api/charges/{charge.Id}/invoice/xml");
        xml.StatusCode.Should().Be(HttpStatusCode.OK);
        (await xml.Content.ReadAsStringAsync()).Should().Contain("Version=\"4.0\"")
            .And.Contain("Moneda=\"MXN\"").And.Contain(invoice.FiscalUuid!.Value.ToString("D").ToUpperInvariant());

        var summary = await GetAsync<DashboardView>(reviewer,
            $"/api/dashboard/summary?month={RentaFlowFactory.Period}&propertyId={lease.Property.Id}");
        summary.ExpectedMonthlyIncome.Should().Be(15_600m);
        summary.CollectedAmount.Should().Be(15_600m);
        summary.OccupancyRate.Should().Be(100m);
        var report = await reviewer.GetByteArrayAsync($"/api/reports/monthly-cut?month={RentaFlowFactory.Period}");
        report.Take(3).Should().Equal(0xef, 0xbb, 0xbf);
        Encoding.UTF8.GetString(report).Should().Contain("15600.00,Paid,").And.Contain("'=Empresa");
        var reminder = await GetAsync<JsonElement>(reviewer, $"/api/charges/{charge.Id}/whatsapp");
        var uri = new Uri(reminder.GetProperty("url").GetString()!);
        uri.GetLeftPart(UriPartial.Path).Should().Be("https://wa.me/524441230900");
        Uri.UnescapeDataString(uri.Query).Should().Contain("$0.00 MXN");
        Uri.UnescapeDataString(uri.Query).Should().Contain("OF-201").And.Contain(RentaFlowFactory.Period);
    }

    [Fact]
    public async Task ConcurrentMonthlyCyclesYieldOneChargeAndOneLateFee()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        var lease = await CreateLeaseAsync(admin, dueDay: 5);
        var cycles = await Task.WhenAll(PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle"),
            PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle"));
        cycles.Sum(x => x.ChargesCreated).Should().Be(1);
        cycles.Sum(x => x.ChargesOverdue).Should().Be(1);

        var repeated = await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        repeated.ChargesCreated.Should().Be(0);
        repeated.ChargesOverdue.Should().Be(0);
        using var other = await LoginClientAsync(await factory.ProvisionAsync());
        (await PostAsync<BillingCycleView>(other, "/api/billing/run-cycle")).ChargesCreated.Should().Be(0);
        (await GetAsync<ChargeView[]>(other, "/api/charges")).Should().BeEmpty();
        var charge = (await GetAsync<ChargeView[]>(admin, "/api/charges")).Should().ContainSingle().Subject;
        charge.Status.Should().Be(ChargeStatus.Overdue);
        charge.LateFeeAmount.Should().Be(720m);
        charge.TotalAmount.Should().Be(16_320m);
        charge.ContractId.Should().Be(lease.Contract.Id);
    }

    [Fact]
    public async Task MonthlyCyclePersistsLateFeeOnAnExistingPendingCharge()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        await CreateLeaseAsync(admin, dueDay: 20);
        await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        var pending = (await GetAsync<ChargeView[]>(admin, "/api/charges")).Should().ContainSingle().Subject;
        pending.Status.Should().Be(ChargeStatus.Pending);

        factory.MoveTo(RentaFlowFactory.Today.AddDays(3));
        var result = await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        result.ChargesCreated.Should().Be(0);
        result.ChargesOverdue.Should().Be(1);
        var overdue = await GetAsync<ChargeView>(admin, $"/api/charges/{pending.Id}");
        overdue.Status.Should().Be(ChargeStatus.Overdue);
        overdue.LateFeeAmount.Should().Be(720m);
        overdue.RowVersion.Should().NotBe(pending.RowVersion);
    }

    [Fact]
    public async Task OverlappingContractAndMaintenanceForReservedUnitAreRejected()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        var lease = await CreateLeaseAsync(admin);
        var terms = lease.Contract.Terms;
        using var overlap = await admin.PostAsJsonAsync("/api/contracts", new ContractRequest(lease.Unit.Id,
            lease.Contract.LeaseTenantId, RentaFlowFactory.Today, RentaFlowFactory.Today.AddMonths(6), terms), Json);
        overlap.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await overlap.Content.ReadAsStringAsync()).Should().Contain("contract.overlap");

        using var maintenance = await admin.PutAsJsonAsync($"/api/properties/{lease.Property.Id}/units/{lease.Unit.Id}",
            new UnitRequest(lease.Unit.Code, 2, 55m, 14_400m, 1200m, true), Json);
        maintenance.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var closed = await PostAsync<ContractView>(admin, $"/api/contracts/{lease.Contract.Id}/terminate");
        closed.Status.Should().Be(ContractStatus.Terminated);

        var newContract = await PostAsync<ContractView>(admin, "/api/contracts", new ContractRequest(lease.Unit.Id,
            lease.Contract.LeaseTenantId, RentaFlowFactory.Today.AddDays(1), RentaFlowFactory.Today.AddMonths(6), terms),
            HttpStatusCode.Created);
        newContract.Id.Should().NotBe(lease.Contract.Id);
    }

    [Fact]
    public async Task RefreshRotatesAndReplayOrLogoutRevokesTheFamily()
    {
        var organization = await factory.ProvisionAsync();
        using var api = factory.CreateClient();
        var original = await LoginAsync(api, organization);
        original.ExpiresIn.Should().Be(1200);

        var rotated = await PostAsync<TokenResponse>(api, "/api/auth/refresh", new RefreshRequest(organization, original.RefreshToken));
        rotated.RefreshToken.Should().NotBe(original.RefreshToken);
        rotated.RefreshExpiresAt.Should().Be(original.RefreshExpiresAt);
        await ExpectAsync(api.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(organization, original.RefreshToken), Json),
            HttpStatusCode.Unauthorized);
        await ExpectAsync(api.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(organization, rotated.RefreshToken), Json),
            HttpStatusCode.Unauthorized);

        var fresh = await LoginAsync(api, organization);
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fresh.AccessToken);
        await ExpectAsync(api.PostAsJsonAsync("/api/auth/logout", new LogoutRequest(fresh.RefreshToken), Json), HttpStatusCode.NoContent);
        api.DefaultRequestHeaders.Authorization = null;
        await ExpectAsync(api.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(organization, fresh.RefreshToken), Json),
            HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task HealthSwaggerAndProblemDetailsExposeExpectedContracts()
    {
        using var api = factory.CreateClient();
        await ExpectAsync(api.GetAsync("/health/live"), HttpStatusCode.OK);
        await ExpectAsync(api.GetAsync("/health/ready"), HttpStatusCode.OK);
        var specification = await GetAsync<JsonElement>(api, "/swagger/v1/swagger.json");
        specification.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer")
            .GetProperty("scheme").GetString().Should().Be("bearer");
        var paths = specification.GetProperty("paths");
        paths.GetProperty("/api/auth/login").GetProperty("post").TryGetProperty("security", out _).Should().BeFalse();
        paths.GetProperty("/api/charges/{id}/receipt").GetProperty("post").GetProperty("security").GetArrayLength().Should().Be(1);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/charges");
        request.Headers.Add("X-Correlation-Id", "integration-check-4242");
        using var response = await api.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which.Should().Be("integration-check-4242");
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("correlationId").GetString().Should().Be("integration-check-4242");
    }

    private async Task<HttpClient> LoginClientAsync(Guid organization, string email = RentaFlowFactory.AdminEmail,
        string password = RentaFlowFactory.Password)
    {
        var client = factory.CreateClient();
        var tokens = await LoginAsync(client, organization, email, password);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return client;
    }

    private static Task<TokenResponse> LoginAsync(HttpClient client, Guid organization,
        string email = RentaFlowFactory.AdminEmail, string password = RentaFlowFactory.Password) =>
        PostAsync<TokenResponse>(client, "/api/auth/login", new LoginRequest(organization, email, password));

    private static async Task<(UserView User, PropertyView Property, UnitView Unit, ContractView Contract)> CreateLeaseAsync(
        HttpClient admin, int dueDay = 25)
    {
        var user = await PostAsync<UserView>(admin, "/api/users",
            new UserRequest("rentas@tests.rentaflow.mx", RentaFlowFactory.Password, "Contacto RP", UserRole.Tenant),
            HttpStatusCode.Created);
        var property = await PostAsync<PropertyView>(admin, "/api/properties",
            new PropertyRequest("Torre de pruebas", "Calle Nopal 25", "San Luis Potosí", 5), HttpStatusCode.Created);
        var unit = await PostAsync<UnitView>(admin, $"/api/properties/{property.Id}/units",
            new UnitRequest("OF-201", 2, 55m, 14_400m, 1200m), HttpStatusCode.Created);
        var tenant = await PostAsync<LeaseTenantView>(admin, "/api/lease-tenants", new LeaseTenantRequest(user.Id,
            "=Empresa", "TEM240505UN1", "601", "G03", "Contacto RP", user.Email, "4441230900"), HttpStatusCode.Created);
        var contract = await PostAsync<ContractView>(admin, "/api/contracts", new ContractRequest(unit.Id, tenant.Id,
            RentaFlowFactory.Today.AddMonths(-1), RentaFlowFactory.Today.AddMonths(6),
            new LeaseTerms(14_400m, 1200m, dueDay, LateFeeType.Percentage, 5m, 14_400m)), HttpStatusCode.Created);
        return (user, property, unit, contract);
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid charge, byte[] bytes, string filename)
    {
        using var body = new MultipartFormDataContent();
        body.Add(new ByteArrayContent(bytes), "file", filename);
        return await client.PostAsync($"/api/charges/{charge}/receipt", body);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        return await ReadAsync<T>(response);
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, object? input = null,
        HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = input is null ? await client.PostAsync(path, null) : await client.PostAsJsonAsync(path, input, Json);
        return await ReadAsync<T>(response, status);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, "{0}", body);
        var value = JsonSerializer.Deserialize<T>(body, Json);
        value.Should().NotBeNull();
        return value!;
    }

    private static async Task ExpectAsync(Task<HttpResponseMessage> pending, HttpStatusCode status)
    {
        using var response = await pending;
        response.StatusCode.Should().Be(status, "{0}", await response.Content.ReadAsStringAsync());
    }
}

