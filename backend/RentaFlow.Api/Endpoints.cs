using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using RentaFlow.Application;
using RentaFlow.Domain;

namespace RentaFlow.Api;

internal static class Endpoints
{
    public static void MapRentaFlowEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        MapIdentity(api);
        MapDirectory(api);
        MapContracts(api);
        MapCharges(api);
        MapReporting(api);
        api.MapWorkspace();
    }

    private static void MapIdentity(RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Autenticación");
        auth.MapPost("/login", async (LoginRequest input, IAuthService service, CancellationToken ct) =>
                (await service.LoginAsync(input, ct)).ToHttp())
            .AllowAnonymous().RequireRateLimiting(Policies.AuthRate).Validate<LoginRequest>().Produces<TokenResponse>();
        auth.MapPost("/refresh", async (RefreshRequest input, IAuthService service, CancellationToken ct) =>
                (await service.RefreshAsync(input, ct)).ToHttp())
            .AllowAnonymous().RequireRateLimiting(Policies.AuthRate).Validate<RefreshRequest>().Produces<TokenResponse>();
        auth.MapPost("/logout", async (LogoutRequest input, IAuthService service, CancellationToken ct) =>
                (await service.LogoutAsync(input.RefreshToken, ct)).ToHttp(_ => Results.NoContent()))
            .RequireAuthorization(Policies.Member).Validate<LogoutRequest>().Produces(204);
        auth.MapGet("/session", async (ICurrentUserService actor, IAppData data, CancellationToken ct) =>
        {
            var user = await data.FirstAsync(data.Query<User>().Where(x => x.Id == actor.UserId && x.IsActive), ct);
            var organization = await data.FirstAsync(data.Query<Organization>().Where(x => x.IsActive), ct);
            return user is not null && organization is not null
                ? Results.Ok(new SessionView(user.Id, organization.Id, user.FullName, organization.Name, user.Role,
                    user.AvatarFileKey is not null, organization.TrackExpenses, organization.ContactWhatsApp))
                : ApiSupport.ToProblem(Error.Unauthorized);
        }).RequireAuthorization(Policies.Member).Produces<SessionView>();

        var users = api.MapGroup("/users").WithTags("Usuarios").RequireAuthorization(Policies.Admin);
        users.MapGet("", async (DirectoryService service, int? page, int? size, CancellationToken ct) =>
            Results.Ok(await service.UsersAsync(Page.Create(page, size), ct))).Produces<UserView[]>();
        users.MapPost("", async (UserRequest input, DirectoryService service, CancellationToken ct) =>
                (await service.CreateUserAsync(input, ct)).ToHttp(user => Results.Created($"/api/users/{user.Id}", user)))
            .Validate<UserRequest>().Produces<UserView>(201);
        users.MapGet("/{id:guid}", async (Guid id, IAppData data, CancellationToken ct) =>
        {
            var user = await data.FirstAsync(data.Query<User>().Where(x => x.Id == id), ct);
            return user is not null ? Results.Ok(UserView.From(user)) : ApiSupport.ToProblem(Error.NotFound("el usuario"));
        }).Produces<UserView>();
    }

    private static void MapDirectory(RouteGroupBuilder api)
    {
        var properties = api.MapGroup("/properties").WithTags("Propiedades").RequireAuthorization(Policies.Staff);
        properties.MapGet("", async (DirectoryService service, int? page, int? size, CancellationToken ct) =>
            Results.Ok(await service.PropertiesAsync(Page.Create(page, size), ct))).Produces<PropertyView[]>();
        properties.MapGet("/{id:guid}", async (Guid id, DirectoryService service, CancellationToken ct) =>
            (await service.PropertyAsync(id, ct)).ToHttp()).Produces<PropertyView>();
        properties.MapPost("", async (PropertyRequest input, DirectoryService service, CancellationToken ct) =>
                (await service.SavePropertyAsync(null, input, ct)).ToHttp(p => Results.Created($"/api/properties/{p.Id}", p)))
            .RequireAuthorization(Policies.Admin).Validate<PropertyRequest>().Produces<PropertyView>(201);
        properties.MapPut("/{id:guid}", async (Guid id, PropertyRequest input, DirectoryService service, CancellationToken ct) =>
                (await service.SavePropertyAsync(id, input, ct)).ToHttp())
            .RequireAuthorization(Policies.Admin).Validate<PropertyRequest>().Produces<PropertyView>();

        properties.MapGet("/{propertyId:guid}/units", async (Guid propertyId, DirectoryService service,
                int? page, int? size, CancellationToken ct) =>
            (await service.UnitsAsync(propertyId, Page.Create(page, size), ct)).ToHttp()).Produces<UnitView[]>();
        properties.MapPost("/{propertyId:guid}/units", async (Guid propertyId, UnitRequest input, DirectoryService service, CancellationToken ct) =>
                (await service.SaveUnitAsync(propertyId, null, input, ct)).ToHttp(u => Results.Created($"/api/units/{u.Id}", u)))
            .RequireAuthorization(Policies.Admin).Validate<UnitRequest>().Produces<UnitView>(201);
        properties.MapPut("/{propertyId:guid}/units/{id:guid}", async (Guid propertyId, Guid id, UnitRequest input,
                DirectoryService service, CancellationToken ct) =>
                (await service.SaveUnitAsync(propertyId, id, input, ct)).ToHttp())
            .RequireAuthorization(Policies.Admin).Validate<UnitRequest>().Produces<UnitView>();
        api.MapGet("/units/{id:guid}", async (Guid id, DirectoryService service, CancellationToken ct) =>
                (await service.UnitAsync(id, ct)).ToHttp())
            .WithTags("Propiedades").RequireAuthorization(Policies.Staff).Produces<UnitView>();

        var tenants = api.MapGroup("/lease-tenants").WithTags("Arrendatarios").RequireAuthorization(Policies.Staff);
        tenants.MapGet("", async (DirectoryService service, int? page, int? size, CancellationToken ct) =>
            Results.Ok(await service.LeaseTenantsAsync(Page.Create(page, size), ct))).Produces<LeaseTenantView[]>();
        tenants.MapGet("/{id:guid}", async (Guid id, DirectoryService service, CancellationToken ct) =>
            (await service.LeaseTenantAsync(id, ct)).ToHttp()).Produces<LeaseTenantView>();
        tenants.MapPost("", async (LeaseTenantRequest input, DirectoryService service, CancellationToken ct) =>
                (await service.SaveLeaseTenantAsync(null, input, ct)).ToHttp(t => Results.Created($"/api/lease-tenants/{t.Id}", t)))
            .RequireAuthorization(Policies.Admin).Validate<LeaseTenantRequest>().Produces<LeaseTenantView>(201);
        tenants.MapPut("/{id:guid}", async (Guid id, LeaseTenantRequest input, DirectoryService service, CancellationToken ct) =>
                (await service.SaveLeaseTenantAsync(id, input, ct)).ToHttp())
            .RequireAuthorization(Policies.Admin).Validate<LeaseTenantRequest>().Produces<LeaseTenantView>();
    }

    private static void MapContracts(RouteGroupBuilder api)
    {
        var contracts = api.MapGroup("/contracts").WithTags("Contratos").RequireAuthorization(Policies.Member);
        contracts.MapGet("", async (ContractService service, int? page, int? size, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(Page.Create(page, size), ct))).Produces<ContractView[]>();
        contracts.MapGet("/{id:guid}", async (Guid id, ContractService service, CancellationToken ct) =>
            (await service.GetAsync(id, ct)).ToHttp()).Produces<ContractView>();
        contracts.MapPost("", async (ContractRequest input, ContractService service, CancellationToken ct) =>
                (await service.CreateAsync(input, ct)).ToHttp(c => Results.Created($"/api/contracts/{c.Id}", c)))
            .RequireAuthorization(Policies.Admin).Validate<ContractRequest>().Produces<ContractView>(201);
        contracts.MapPut("/{id:guid}/terms", async (Guid id, ChangeTermsRequest input, ContractService service, CancellationToken ct) =>
                (await service.ChangeTermsAsync(id, input, ct)).ToHttp())
            .RequireAuthorization(Policies.Admin).Validate<ChangeTermsRequest>().Produces<ContractView>();
        contracts.MapPost("/{id:guid}/terminate", async (Guid id, ContractService service, CancellationToken ct) =>
                (await service.TerminateAsync(id, ct)).ToHttp())
            .RequireAuthorization(Policies.Admin).Produces<ContractView>();
        contracts.MapPost("/{id:guid}/renew", async (Guid id, RenewContractRequest input, ContractService service, CancellationToken ct) =>
                (await service.RenewAsync(id, input, ct)).ToHttp(value => Results.Created($"/api/contracts/{value.Id}", value)))
            .RequireAuthorization(Policies.Admin).Validate<RenewContractRequest>().Produces<ContractView>(201);
    }

    private static void MapCharges(RouteGroupBuilder api)
    {
        var charges = api.MapGroup("/charges").WithTags("Cargos").RequireAuthorization(Policies.Member);
        charges.MapGet("", async (string? month, Guid? contractId, [AsParameters] ChargeQuery query,
            ChargeService service, int? page, int? size, CancellationToken ct) =>
        {
            BillingMonth? period = null;
            if (month is not null)
            {
                if (!BillingMonth.TryParse(month, out var parsed))
                    return ApiSupport.BadMonth();
                period = parsed;
            }
            var filter = query.ToFilter();
            return filter.Succeeded
                ? Results.Ok(await service.ListAsync(period, contractId, filter.Value, Page.Create(page, size), ct))
                : ApiSupport.ToProblem(filter.Error!);
        }).Produces<ChargeView[]>();
        charges.MapGet("/{id:guid}", async (Guid id, ChargeService service, CancellationToken ct) =>
            (await service.GetAsync(id, ct)).ToHttp()).Produces<ChargeView>();
        charges.MapPost("/extraordinary", async (ExtraordinaryChargeRequest input, ChargeService service, CancellationToken ct) =>
                (await service.CreateExtraordinaryAsync(input, ct)).ToHttp(value => Results.Created($"/api/charges/{value.Id}", value)))
            .RequireAuthorization(Policies.Staff).Validate<ExtraordinaryChargeRequest>().Produces<ChargeView>(201);
        charges.MapPost("/{id:guid}/late-fee", async (Guid id, ManualLateFeeRequest input, ChargeService service, CancellationToken ct) =>
                (await service.ApplyManualLateFeeAsync(id, input, ct)).ToHttp())
            .RequireAuthorization(Policies.Staff).Validate<ManualLateFeeRequest>().Produces<ChargeView>();

        charges.MapPost("/{id:guid}/receipt", async (Guid id, IFormFile file, ChargeService service, CancellationToken ct) =>
        {
            await using var stream = file.OpenReadStream();
            return (await service.SubmitAsync(id, file.FileName, file.Length, stream, ct)).ToHttp();
        }).DisableAntiforgery().RequireRateLimiting(Policies.UploadRate).Produces<ChargeView>();
        charges.MapGet("/{id:guid}/receipt", async (Guid id, ChargeService service, CancellationToken ct) =>
            (await service.GetReceiptAsync(id, ct)).ToHttp(ApiSupport.File)).Produces<FileResult>(contentType: "application/octet-stream");
        charges.MapPost("/{id:guid}/approve", async (Guid id,
                [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApprovePaymentRequest? input,
                ChargeService service, CancellationToken ct) =>
                (await service.ApproveAsync(id, input ?? new ApprovePaymentRequest(), ct)).ToHttp())
            .RequireAuthorization(Policies.Staff).Validate<ApprovePaymentRequest>().Produces<ChargeView>();
        charges.MapPost("/{id:guid}/reject", async (Guid id, RejectPaymentRequest input, ChargeService service, CancellationToken ct) =>
                (await service.RejectAsync(id, input.Reason, ct)).ToHttp())
            .RequireAuthorization(Policies.Staff).Validate<RejectPaymentRequest>().Produces<ChargeView>();
        charges.MapPost("/{id:guid}/payments", async (Guid id, RecordPaymentRequest input, ChargeService service, CancellationToken ct) =>
                (await service.RecordPaymentAsync(id, input, ct)).ToHttp())
            .RequireAuthorization(Policies.Staff).Validate<RecordPaymentRequest>().Produces<ChargeView>();
        charges.MapGet("/{id:guid}/payments", async (Guid id, ChargeService service, CancellationToken ct) =>
                (await service.GetPaymentsAsync(id, ct)).ToHttp())
            .RequireAuthorization(Policies.Staff).Produces<ChargePaymentView[]>();
        charges.MapGet("/{id:guid}/payment-receipt", async (Guid id, ChargeService service, CancellationToken ct) =>
            (await service.GetPaymentPdfAsync(id, ct)).ToHttp(ApiSupport.File)).Produces<FileResult>(contentType: "application/pdf");
        charges.MapPost("/{id:guid}/invoice", async (Guid id, ChargeService service, CancellationToken ct) =>
                (await service.IssueInvoiceAsync(id, ct)).ToHttp())
            .RequireAuthorization(Policies.Staff).Produces<InvoiceView>();
        charges.MapGet("/{id:guid}/invoice", async (Guid id, ChargeService service, CancellationToken ct) =>
            (await service.GetInvoiceAsync(id, ct)).ToHttp()).Produces<InvoiceView>();
        charges.MapGet("/{id:guid}/invoice/xml", async (Guid id, ChargeService service, CancellationToken ct) =>
            (await service.GetInvoiceXmlAsync(id, ct)).ToHttp(ApiSupport.File)).Produces<FileResult>(contentType: "application/xml");
        charges.MapGet("/{id:guid}/whatsapp", async (Guid id, ChargeService service, CancellationToken ct) =>
                (await service.WhatsAppAsync(id, ct)).ToHttp(url => Results.Ok(new { url })))
            .RequireAuthorization(Policies.Staff);

        api.MapPost("/billing/run-cycle", async (BillingCycle cycle, CancellationToken ct) =>
                (await cycle.RunAsync(ct)).ToHttp())
            .RequireAuthorization(Policies.Admin).WithTags("Facturación").Produces<BillingCycleView>();
    }

    private static void MapReporting(RouteGroupBuilder api)
    {
        api.MapGet("/dashboard/summary", async (string month, Guid? propertyId, ReportingService service, CancellationToken ct) =>
                BillingMonth.TryParse(month, out var period)
                    ? (await service.DashboardAsync(period, propertyId, ct)).ToHttp()
                    : ApiSupport.BadMonth())
            .RequireAuthorization(Policies.Staff).WithTags("Reportes").Produces<DashboardView>();
        api.MapGet("/reports/monthly-cut", async (string month, ReportingService service, CancellationToken ct) =>
                BillingMonth.TryParse(month, out var period)
                    ? ApiSupport.File(await service.MonthlyCutAsync(period, ct))
                    : ApiSupport.BadMonth())
            .RequireAuthorization(Policies.Staff).WithTags("Reportes").Produces<FileResult>(contentType: "text/csv");

        var reports = api.MapGroup("/reports/charges").RequireAuthorization(Policies.Staff).WithTags("Reportes");
        reports.MapGet("", async ([AsParameters] ChargeQuery query, int? page, int? size,
            ReportingService service, CancellationToken ct) =>
        {
            var filter = query.ToFilter();
            if (!filter.Succeeded)
                return ApiSupport.ToProblem(filter.Error!);
            Page? paging = page is null && size is null ? null : Page.Create(page, size);
            return (await service.ChargesAsync(filter.Value, paging, ct)).ToHttp();
        }).Produces<ChargeReportView>();
        reports.MapGet("/export", async ([AsParameters] ChargeQuery query, string? format,
            ReportingService service, CancellationToken ct) =>
        {
            var filter = query.ToFilter();
            if (!filter.Succeeded)
                return ApiSupport.ToProblem(filter.Error!);
            var output = format?.ToLowerInvariant() switch
            {
                "csv" => ChargeReportFormat.Csv,
                "xlsx" => ChargeReportFormat.Xlsx,
                "pdf" => ChargeReportFormat.Pdf,
                _ => (ChargeReportFormat?)null
            };
            return output is { } supported
                ? (await service.ExportChargesAsync(filter.Value, supported, ct)).ToHttp(ApiSupport.File)
                : ApiSupport.ToProblem(Error.Invalid("report.format", "Elige csv, xlsx o pdf."));
        }).Produces<FileResult>(contentType: "application/octet-stream");
        api.MapGet("/audit", async (Guid? entityId, int? page, int? size, ReportingService service, CancellationToken ct) =>
                Results.Ok(await service.AuditAsync(entityId, Page.Create(page, size), ct)))
            .RequireAuthorization(Policies.Admin).WithTags("Auditoría").Produces<AuditView[]>();
    }
}

