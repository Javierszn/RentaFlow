using RentaFlow.Application;
using RentaFlow.Domain;

namespace RentaFlow.Api;

internal static class WorkspaceEndpoints
{
    public static void MapWorkspace(this RouteGroupBuilder api)
    {
        var settings = api.MapGroup("/organization/settings").RequireAuthorization(Policies.Staff).WithTags("Organización");
        settings.MapGet("", async (ExpenseService service, CancellationToken ct) => (await service.SettingsAsync(ct)).ToHttp())
            .Produces<OrganizationSettingsView>();
        settings.MapPut("", async (OrganizationSettingsRequest input, ExpenseService service, CancellationToken ct) =>
                (await service.UpdateSettingsAsync(input, ct)).ToHttp())
            .RequireAuthorization(Policies.Admin).Validate<OrganizationSettingsRequest>().Produces<OrganizationSettingsView>();

        var expenses = api.MapGroup("/expenses").RequireAuthorization(Policies.Staff).WithTags("Gastos");
        expenses.MapGet("", async (DateOnly? from, DateOnly? to, Guid? propertyId, string? category, int? page, int? size,
            ExpenseService service, CancellationToken ct) =>
        {
            if (OperationsValidation.CheckRange(from, to) is { } error)
                return ApiSupport.ToProblem(error);
            ExpenseCategory? selected = null;
            if (category is not null)
            {
                if (!Enum.GetNames<ExpenseCategory>().Contains(category, StringComparer.OrdinalIgnoreCase))
                    return ApiSupport.ToProblem(Error.Invalid("expense.category", "Elige una categoría de gasto válida."));
                selected = Enum.Parse<ExpenseCategory>(category, ignoreCase: true);
            }
            return (await service.ListAsync(new ExpenseFilter(from, to, propertyId, selected), Page.Create(page, size), ct)).ToHttp();
        }).Produces<ExpenseView[]>();
        expenses.MapPost("", async (ExpenseRequest input, ExpenseService service, CancellationToken ct) =>
                (await service.CreateAsync(input, ct)).ToHttp(value => Results.Json(value, statusCode: 201)))
            .Validate<ExpenseRequest>().Produces<ExpenseView>(201);
        expenses.MapDelete("/{id:guid}", async (Guid id, ExpenseService service, CancellationToken ct) =>
                (await service.DeleteAsync(id, ct)).ToHttp(_ => Results.NoContent()))
            .RequireAuthorization(Policies.Admin).Produces(204);

        var profile = api.MapGroup("/profile").RequireAuthorization(Policies.Member).WithTags("Perfil");
        profile.MapGet("", async (ProfileService service, CancellationToken ct) => (await service.GetAsync(ct)).ToHttp())
            .Produces<ProfileView>();
        profile.MapPut("", async (ProfileRequest input, ProfileService service, CancellationToken ct) =>
                (await service.RenameAsync(input, ct)).ToHttp()).Validate<ProfileRequest>().Produces<ProfileView>();
        profile.MapPut("/password", async (ChangePasswordRequest input, ProfileService service, CancellationToken ct) =>
                (await service.ChangePasswordAsync(input, ct)).ToHttp(_ => Results.NoContent()))
            .RequireRateLimiting(Policies.AuthRate).Validate<ChangePasswordRequest>().Produces(204);
        profile.MapPost("/avatar", async (IFormFile file, ProfileService service, CancellationToken ct) =>
        {
            await using var stream = file.OpenReadStream();
            return (await service.UploadAvatarAsync(file.FileName, file.Length, stream, ct)).ToHttp();
        }).DisableAntiforgery().RequireRateLimiting(Policies.UploadRate).Produces<ProfileView>();
        profile.MapGet("/avatar", async (ProfileService service, CancellationToken ct) =>
            (await service.GetAvatarAsync(ct)).ToHttp(ApiSupport.File));
        profile.MapDelete("/avatar", async (ProfileService service, CancellationToken ct) =>
            (await service.RemoveAvatarAsync(ct)).ToHttp()).Produces<ProfileView>();

        api.MapPost("/assistant/ask", async (AssistantRequest input, IAssistantService service, CancellationToken ct) =>
                (await service.AskAsync(input.Question, ct)).ToHttp())
            .RequireAuthorization(Policies.Staff).RequireRateLimiting(Policies.AssistantRate)
            .WithTags("Copiloto").Validate<AssistantRequest>().Produces<AssistantReply>();
    }
}

