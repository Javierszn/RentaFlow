using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using RentaFlow.Application;
using RentaFlow.Domain;
using RentaFlow.Infrastructure;
using Xunit;

namespace RentaFlow.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task MultipleExtrasCanShareAPeriodWithoutBlockingMonthlyBillingOrPayments()
    {
        var organization = await factory.ProvisionAsync();
        var foreign = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        using var stranger = await LoginClientAsync(foreign);
        var (user, _, _, contract) = await CreateLeaseAsync(admin);
        using var tenant = await LoginClientAsync(organization, user.Email);
        var request = new ExtraordinaryChargeRequest(contract.Id, RentaFlowFactory.Period,
            RentaFlowFactory.Today.AddDays(-1), "Agua", "Consumo del mes", 950.25m);

        await ExpectAsync(tenant.PostAsJsonAsync("/api/charges/extraordinary", request, Json), HttpStatusCode.Forbidden);
        await ExpectAsync(stranger.PostAsJsonAsync("/api/charges/extraordinary", request, Json), HttpStatusCode.NotFound);
        await ExpectAsync(admin.PostAsJsonAsync("/api/charges/extraordinary", request with { Amount = .005m }, Json),
            HttpStatusCode.BadRequest);
        var water = await PostAsync<ChargeView>(admin, "/api/charges/extraordinary", request, HttpStatusCode.Created);
        var energy = await PostAsync<ChargeView>(admin, "/api/charges/extraordinary",
            request with { Concept = "Energía eléctrica", Amount = 500m }, HttpStatusCode.Created);

        (await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle")).ChargesCreated.Should().Be(1);
        (await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle")).ChargesCreated.Should().Be(0);
        var charges = await GetAsync<ChargeView[]>(tenant, "/api/charges?month=" + RentaFlowFactory.Period);
        charges.Should().HaveCount(3).And.ContainSingle(x => x.Kind == ChargeKind.MonthlyRent && x.Concept == "Renta mensual");
        charges.Single(x => x.Id == energy.Id).LateFeeAmount.Should().Be(0);
        var overdue = charges.Single(x => x.Id == water.Id);
        overdue.Status.Should().Be(ChargeStatus.Overdue);
        overdue.BaseRentAmount.Should().Be(0);
        overdue.TotalAmount.Should().Be(950.25m);

        await PostAsync<ChargeView>(admin, $"/api/charges/{water.Id}/late-fee", new ManualLateFeeRequest(50m));
        await ExpectAsync(admin.PostAsJsonAsync($"/api/charges/{water.Id}/late-fee", new ManualLateFeeRequest(50m), Json),
            HttpStatusCode.Conflict);
        var payment = await PostAsync<ChargeView>(admin, $"/api/charges/{water.Id}/payments", new RecordPaymentRequest(400m, PaymentMethod.Cash));
        payment.BalanceRemaining.Should().Be(600.25m);
        await ExpectAsync(UploadAsync(tenant, water.Id, Png, "agua.png"), HttpStatusCode.OK);
        await PostAsync<ChargeView>(admin, $"/api/charges/{water.Id}/approve");
        var invoice = await PostAsync<InvoiceView>(admin, $"/api/charges/{water.Id}/invoice");
        invoice.Status.Should().Be(InvoiceStatus.Stamped);
        await ExpectAsync(tenant.GetAsync($"/api/charges/{water.Id}/payment-receipt"), HttpStatusCode.OK);
        var report = await GetAsync<ChargeReportView>(admin, "/api/reports/charges");
        report.Rows.Should().ContainSingle(x => x.ChargeId == water.Id && x.Concept == "Agua" && x.PaidAmount == 1000.25m);
    }

    [Fact]
    public async Task RenewalTransfersTheReservationAtomicallyAndRetainsPriorMonthBilling()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        var (user, property, unit, prior) = await CreateLeaseAsync(admin);
        using var tenant = await LoginClientAsync(organization, user.Email);
        var dates = new RenewContractRequest(RentaFlowFactory.Today.AddDays(5), RentaFlowFactory.Today.AddMonths(12), 7.5m, null);
        var endpoint = $"/api/contracts/{prior.Id}/renew";
        await ExpectAsync(tenant.PostAsJsonAsync(endpoint, dates, Json), HttpStatusCode.Forbidden);
        var attempts = await Task.WhenAll(admin.PostAsJsonAsync(endpoint, dates, Json), admin.PostAsJsonAsync(endpoint, dates, Json));
        using var first = attempts[0];
        using var second = attempts[1];
        attempts.Select(x => x.StatusCode).Should().BeEquivalentTo([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        var renewed = await ReadAsync<ContractView>(attempts.Single(x => x.StatusCode == HttpStatusCode.Created), HttpStatusCode.Created);
        renewed.UnitId.Should().Be(unit.Id);
        renewed.LeaseTenantId.Should().Be(prior.LeaseTenantId);
        renewed.Terms.MonthlyRent.Should().Be(15480m);
        renewed.Terms.MaintenanceFee.Should().Be(prior.Terms.MaintenanceFee);

        var contracts = await GetAsync<ContractView[]>(admin, "/api/contracts");
        contracts.Should().HaveCount(2);
        var original = contracts.Single(x => x.Id == prior.Id);
        original.Status.Should().Be(ContractStatus.Terminated);
        original.TerminatedOn.Should().Be(renewed.StartDate.AddDays(-1));
        (await GetAsync<UnitView[]>(admin, $"/api/properties/{property.Id}/units")).Single().Status.Should().Be(UnitStatus.Occupied);
        (await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle")).ChargesCreated.Should().Be(1);
        (await GetAsync<ChargeView[]>(tenant, "/api/charges?month=" + RentaFlowFactory.Period)).Single().ContractId.Should().Be(prior.Id);
        (await GetAsync<DashboardView>(admin, "/api/dashboard/summary?month=" + RentaFlowFactory.Period))
            .ExpectedMonthlyIncome.Should().Be(prior.Terms.MonthlyRent + prior.Terms.MaintenanceFee);
        factory.MoveTo(RentaFlowFactory.Today.AddMonths(1));
        var next = await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        next.ChargesCreated.Should().Be(1);
        (await GetAsync<ChargeView[]>(tenant, "/api/charges?month=" + next.BillingPeriod)).Single().ContractId.Should().Be(renewed.Id);
    }

    [Fact]
    public async Task ExpiredContractCanRenewWithEditedTermsIfTheUnitIsAvailable()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        var (_, _, _, prior) = await CreateLeaseAsync(admin);
        var start = prior.EndDate.AddDays(1);
        factory.MoveTo(start);
        await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        var updatedTerms = prior.Terms with { MonthlyRent = 16_200m, PaymentDueDay = 10 };
        var renewed = await PostAsync<ContractView>(admin, $"/api/contracts/{prior.Id}/renew",
            new RenewContractRequest(start, start.AddYears(1), null, updatedTerms), HttpStatusCode.Created);
        renewed.Terms.Should().Be(updatedTerms);
        var contracts = await GetAsync<ContractView[]>(admin, "/api/contracts");
        contracts.Single(x => x.Id == prior.Id).Status.Should().Be(ContractStatus.Expired);
        await ExpectAsync(admin.PostAsJsonAsync($"/api/contracts/{prior.Id}/renew",
            new RenewContractRequest(start, start.AddYears(1), null, updatedTerms), Json), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ExpensesRespectOrganizationAndPropertyAndUpdateNetIncomeAndAudit()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        using var other = await LoginClientAsync(await factory.ProvisionAsync());
        var (user, property, _, contract) = await CreateLeaseAsync(admin);
        using var tenant = await LoginClientAsync(organization, user.Email);
        var accountant = await PostAsync<UserView>(admin, "/api/users", new UserRequest("cuentas@tests.rentaflow.mx",
            RentaFlowFactory.Password, "Contabilidad", UserRole.Accountant), HttpStatusCode.Created);
        using var staff = await LoginClientAsync(organization, accountant.Email);
        var dashboardPath = "/api/dashboard/summary?month=" + RentaFlowFactory.Period;
        (await GetAsync<DashboardView>(admin, dashboardPath)).ExpensesTotal.Should().BeNull();
        await ExpectAsync(staff.GetAsync("/api/expenses"), HttpStatusCode.Forbidden);

        var settings = new OrganizationSettingsRequest("Operación renovada", "IPD240101L18", true);
        await ExpectAsync(staff.PutAsJsonAsync("/api/organization/settings", settings, Json), HttpStatusCode.Forbidden);
        await ExpectAsync(admin.PutAsJsonAsync("/api/organization/settings", settings, Json), HttpStatusCode.OK);
        (await GetAsync<SessionView>(staff, "/api/auth/session")).OrganizationName.Should().Be(settings.Name);
        (await GetAsync<OrganizationSettingsView>(staff, "/api/organization/settings")).TrackExpenses.Should().BeTrue();
        await ExpectAsync(tenant.GetAsync("/api/expenses"), HttpStatusCode.Forbidden);
        await ExpectAsync(other.PutAsJsonAsync("/api/organization/settings", settings, Json), HttpStatusCode.OK);

        var input = new ExpenseRequest(property.Id, ExpenseCategory.Limpieza, "Limpieza de áreas comunes", 125.75m,
            RentaFlowFactory.Today, "FAC-411");
        await ExpectAsync(other.PostAsJsonAsync("/api/expenses", input, Json), HttpStatusCode.NotFound);
        var expense = await PostAsync<ExpenseView>(staff, "/api/expenses", input, HttpStatusCode.Created);
        expense.RecordedByUserId.Should().Be(accountant.Id);
        await PostAsync<ExpenseView>(staff, "/api/expenses", input with { PropertyId = null, Amount = 80m }, HttpStatusCode.Created);
        (await GetAsync<ExpenseView[]>(other, "/api/expenses")).Should().BeEmpty();
        (await GetAsync<ExpenseView[]>(staff, $"/api/expenses?from=2026-06-01&to=2026-06-30&propertyId={property.Id}&category=Limpieza"))
            .Should().ContainSingle().Which.Id.Should().Be(expense.Id);

        var charge = await PostAsync<ChargeView>(admin, "/api/charges/extraordinary",
            new ExtraordinaryChargeRequest(contract.Id, RentaFlowFactory.Period, RentaFlowFactory.Today, "Agua", null, 1500m),
            HttpStatusCode.Created);
        await PostAsync<ChargeView>(staff, $"/api/charges/{charge.Id}/payments", new RecordPaymentRequest(1000m, PaymentMethod.Cash));
        (await GetAsync<DashboardView>(admin, dashboardPath)).NetIncome.Should().Be(794.25m);
        (await GetAsync<DashboardView>(admin, dashboardPath + $"&propertyId={property.Id}")).NetIncome.Should().Be(874.25m);
        var report = await GetAsync<ChargeReportView>(staff,
            $"/api/reports/charges?from=2026-06-01&to=2026-06-30&dateField=billingPeriod&propertyId={property.Id}");
        report.ExpensesTotal.Should().Be(125.75m);
        report.NetIncome.Should().Be(874.25m);
        await ExpectAsync(staff.DeleteAsync($"/api/expenses/{expense.Id}"), HttpStatusCode.Forbidden);
        await ExpectAsync(other.DeleteAsync($"/api/expenses/{expense.Id}"), HttpStatusCode.NotFound);
        await ExpectAsync(admin.DeleteAsync($"/api/expenses/{expense.Id}"), HttpStatusCode.NoContent);
        var audit = await GetAsync<AuditView[]>(admin, $"/api/audit?entityId={expense.Id}");
        audit.Should().HaveCount(2).And.ContainSingle(x => x.EntityName == "Expense" && x.Action == "Deleted");
        await ExpectAsync(admin.PutAsJsonAsync("/api/organization/settings", settings with { TrackExpenses = false }, Json), HttpStatusCode.OK);
        (await GetAsync<DashboardView>(admin, dashboardPath)).NetIncome.Should().BeNull();
    }

    [Fact]
    public async Task ProfileKeepsAvatarsPrivateAndPasswordChangeRevokesAllSessions()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        var (user, _, _, _) = await CreateLeaseAsync(admin);
        using var client = factory.CreateClient();
        var old = await LoginAsync(client, organization, user.Email);
        var otherSession = await LoginAsync(client, organization, user.Email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", old.AccessToken);
        (await GetAsync<ProfileView>(client, "/api/profile")).UserId.Should().Be(user.Id);
        using var rename = await client.PutAsJsonAsync("/api/profile", new ProfileRequest("Nuevo nombre"), Json);
        (await ReadAsync<ProfileView>(rename)).FullName.Should().Be("Nuevo nombre");

        async Task<HttpResponseMessage> UploadAvatar(byte[] bytes, string filename)
        {
            using var content = new MultipartFormDataContent();
            content.Add(new ByteArrayContent(bytes), "file", filename);
            return await client.PostAsync("/api/profile/avatar", content);
        }

        await ExpectAsync(UploadAvatar("fake"u8.ToArray(), "avatar.png"), HttpStatusCode.BadRequest);
        await ExpectAsync(UploadAvatar(Png, "avatar.pdf"), HttpStatusCode.BadRequest);
        await ExpectAsync(UploadAvatar(new byte[2 * 1024 * 1024 + 1], "avatar.png"), HttpStatusCode.BadRequest);
        using var upload = await UploadAvatar(Png, "avatar.png");
        (await ReadAsync<ProfileView>(upload)).HasAvatar.Should().BeTrue();
        using var avatar = await client.GetAsync("/api/profile/avatar");
        avatar.StatusCode.Should().Be(HttpStatusCode.OK);
        avatar.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await avatar.Content.ReadAsByteArrayAsync()).Should().Equal(Png);
        await ExpectAsync(admin.GetAsync("/api/profile/avatar"), HttpStatusCode.NotFound);
        using var removed = await client.DeleteAsync("/api/profile/avatar");
        (await ReadAsync<ProfileView>(removed)).HasAvatar.Should().BeFalse();
        await ExpectAsync(client.GetAsync("/api/profile/avatar"), HttpStatusCode.NotFound);

        const string password = "áñüéóí";
        await ExpectAsync(client.PutAsJsonAsync("/api/profile/password",
            new ChangePasswordRequest("Contraseña equivocada", password), Json), HttpStatusCode.BadRequest);
        await ExpectAsync(client.PutAsJsonAsync("/api/profile/password",
            new ChangePasswordRequest(RentaFlowFactory.Password, new string('á', 37)), Json), HttpStatusCode.BadRequest);
        await ExpectAsync(client.PutAsJsonAsync("/api/profile/password",
            new ChangePasswordRequest(RentaFlowFactory.Password, password), Json), HttpStatusCode.NoContent);
        await ExpectAsync(client.GetAsync("/api/profile"), HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", otherSession.AccessToken);
        await ExpectAsync(client.GetAsync("/api/profile"), HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = null;
        foreach (var token in new[] { old.RefreshToken, otherSession.RefreshToken })
            await ExpectAsync(client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(organization, token), Json), HttpStatusCode.Unauthorized);
        await ExpectAsync(client.PostAsJsonAsync("/api/auth/login", new LoginRequest(organization, user.Email,
            RentaFlowFactory.Password), Json), HttpStatusCode.Unauthorized);
        using var reauthenticated = await LoginClientAsync(organization, user.Email, password);
        (await GetAsync<SessionView>(reauthenticated, "/api/auth/session")).FullName.Should().Be("Nuevo nombre");
    }

    [Fact]
    public async Task LocalAssistantReturnsLiveTenantScopedAmountsAndActions()
    {
        await factory.SeedDemoAsync();
        await factory.SeedDemoAsync();
        var demo = DbInitializer.DemoOrganizationId;
        using var admin = await LoginClientAsync(demo, "admin@rentaflow.demo", "RentaFlow!Admin2026");
        using var staff = await LoginClientAsync(demo, "contabilidad@rentaflow.demo", "RentaFlow!Contabilidad2026");
        using var tenant = await LoginClientAsync(demo, "oficinas@rentaflow.demo", "RentaFlow!Oficinas2026");
        using var other = await LoginClientAsync(await factory.ProvisionAsync());
        const string endpoint = "/api/assistant/ask";

        await ExpectAsync(tenant.PostAsJsonAsync(endpoint, new AssistantRequest("¿Quién debe este mes?"), Json),
            HttpStatusCode.Forbidden);
        var debts = await PostAsync<AssistantReply>(staff, endpoint, new AssistantRequest("Resumen de cartera vencida"));
        debts.Mode.Should().Be(AssistantMode.Local);
        debts.ActionPath.Should().Be("/billing");
        debts.Rows.Should().NotBeEmpty().And.OnlyContain(x => x.Amount > 0 && x.Date < RentaFlowFactory.Today);
        var outsiders = await PostAsync<AssistantReply>(other, endpoint, new AssistantRequest("¿Quién debe este mes?"));
        outsiders.Rows.Should().BeEmpty();
        outsiders.Metrics[0].Value.Should().Be(0);
        var finances = await PostAsync<AssistantReply>(admin, endpoint, new AssistantRequest("Resumen financiero del mes"));
        var dashboard = await GetAsync<DashboardView>(admin, "/api/dashboard/summary?month=" + RentaFlowFactory.Period);
        finances.Metrics.Should().ContainSingle(x => x.Label == "Utilidad neta" && x.Value == dashboard.NetIncome);
        dashboard.ExpensesTotal.Should().Be(21210.50m);
        var contracts = await PostAsync<AssistantReply>(admin, endpoint, new AssistantRequest("Contratos por vencer en 60 días"));
        contracts.Title.Should().Contain("60 días");
        contracts.Rows.Should().HaveCountGreaterThanOrEqualTo(2);
        var availability = await PostAsync<AssistantReply>(staff, endpoint, new AssistantRequest("Unidades disponibles"));
        availability.Rows.Should().HaveCount(2);
        var reminder = await PostAsync<AssistantReply>(staff, endpoint, new AssistantRequest("Redactar recordatorio de cobro"));
        reminder.Draft.Should().Contain("MXN").And.Contain(RentaFlowFactory.Period);
    }

    [Fact]
    public async Task AssistantListsRecentlyExpiredAndTerminatedContractsByEffectiveDate()
    {
        using var admin = await LoginClientAsync(await factory.ProvisionAsync());
        var (_, property, _, expired) = await CreateLeaseAsync(admin);
        var today = expired.EndDate.AddDays(4);
        factory.MoveTo(today);
        await PostAsync<BillingCycleView>(admin, "/api/billing/run-cycle");
        var ended = await CreateSecondContract("TERMINADO");
        await PostAsync<ContractView>(admin, $"/api/contracts/{ended.Id}/terminate");
        var upcoming = await CreateSecondContract("PROXIMO");
        await PostAsync<ContractView>(admin, $"/api/contracts/{upcoming.Id}/renew",
            new RenewContractRequest(today.AddDays(6), today.AddMonths(12), null, null), HttpStatusCode.Created);

        const string ask = "/api/assistant/ask";
        var closed = await PostAsync<AssistantReply>(admin, ask, new AssistantRequest("¿Qué contratos se acabaron?"));
        closed.Title.Should().Be("Contratos vencidos o terminados · Últimos 30 días");
        closed.Rows.Should().SatisfyRespectively(
            row => { row.Detail.Should().EndWith("TERMINADO · Terminado"); row.Date.Should().Be(today); },
            row => { row.Detail.Should().EndWith("OF-201 · Vencido"); row.Date.Should().Be(expired.EndDate); });
        var shorthand = await PostAsync<AssistantReply>(admin, ask, new AssistantRequest("¿Cuáles terminaron?"));
        shorthand.Should().BeEquivalentTo(closed);
        var next = await PostAsync<AssistantReply>(admin, ask, new AssistantRequest("¿Qué contratos están por terminar?"));
        next.Rows.Should().ContainSingle(x => x.Detail.EndsWith("PROXIMO") && x.Date == today.AddDays(5));

        factory.MoveTo(today.AddDays(35));
        var recent = await PostAsync<AssistantReply>(admin, ask, new AssistantRequest("Contratos vencidos en 60 días"));
        recent.Rows.Should().HaveCount(3);
        var older = await PostAsync<AssistantReply>(admin, ask, new AssistantRequest("Contratos vencidos"));
        older.Rows.Should().ContainSingle(x => x.Detail.Contains("PROXIMO"));

        async Task<ContractView> CreateSecondContract(string code)
        {
            var unit = await PostAsync<UnitView>(admin, $"/api/properties/{property.Id}/units",
                new UnitRequest(code, 2, 54m, 16_000m, 1000m), HttpStatusCode.Created);
            return await PostAsync<ContractView>(admin, "/api/contracts", new ContractRequest(unit.Id, expired.LeaseTenantId,
                today.AddDays(-2), today.AddDays(20), expired.Terms), HttpStatusCode.Created);
        }
    }

    [Fact]
    public async Task OrganizationWhatsAppIsOptionalValidatedAndScopedToItsMembers()
    {
        var organization = await factory.ProvisionAsync();
        using var admin = await LoginClientAsync(organization);
        using var other = await LoginClientAsync(await factory.ProvisionAsync());
        var (user, _, _, _) = await CreateLeaseAsync(admin);
        using var tenant = await LoginClientAsync(organization, user.Email);
        const string settingsPath = "/api/organization/settings";
        const string sessionPath = "/api/auth/session";
        (await GetAsync<SessionView>(tenant, sessionPath)).ContactWhatsApp.Should().BeNull();
        await ExpectAsync(tenant.GetAsync(settingsPath), HttpStatusCode.Forbidden);

        var settings = new OrganizationSettingsRequest("Inmobiliaria de pruebas", "IPD240101L18", false, "+524441234567");
        await ExpectAsync(tenant.PutAsJsonAsync(settingsPath, settings, Json), HttpStatusCode.Forbidden);
        await ExpectAsync(admin.PutAsJsonAsync(settingsPath, settings with { ContactWhatsApp = "https://wa.me/123" }, Json),
            HttpStatusCode.BadRequest);
        await ExpectAsync(admin.PutAsJsonAsync(settingsPath, settings with { ContactWhatsApp = new string('4', 17) }, Json),
            HttpStatusCode.BadRequest);
        using var saved = await admin.PutAsJsonAsync(settingsPath, settings, Json);
        (await ReadAsync<OrganizationSettingsView>(saved)).ContactWhatsApp.Should().Be("524441234567");
        (await GetAsync<SessionView>(tenant, sessionPath)).ContactWhatsApp.Should().Be("524441234567");
        (await GetAsync<SessionView>(other, sessionPath)).ContactWhatsApp.Should().BeNull();

        await ExpectAsync(admin.PutAsJsonAsync(settingsPath, settings with { ContactWhatsApp = "4449876543" }, Json),
            HttpStatusCode.OK);
        (await GetAsync<SessionView>(tenant, sessionPath)).ContactWhatsApp.Should().Be("524449876543");
        await ExpectAsync(other.PutAsJsonAsync(settingsPath, settings with { ContactWhatsApp = "525512345678" }, Json), HttpStatusCode.OK);
        (await GetAsync<SessionView>(other, sessionPath)).ContactWhatsApp.Should().Be("525512345678");
        (await GetAsync<SessionView>(tenant, sessionPath)).ContactWhatsApp.Should().Be("524449876543");
        await ExpectAsync(admin.PutAsJsonAsync(settingsPath, settings with { ContactWhatsApp = null }, Json), HttpStatusCode.OK);
        (await GetAsync<SessionView>(tenant, sessionPath)).ContactWhatsApp.Should().BeNull();
    }
}

