using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using RentaFlow.Application;
using Serilog.Context;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RentaFlow.Api;

internal static class Policies
{
    public const string Admin = "Admin";
    public const string Staff = "Staff";
    public const string Member = "Member";
    public const string AuthRate = "AuthRate";
    public const string UploadRate = "UploadRate";
    public const string AssistantRate = "AssistantRate";
}

public sealed class CorrelationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        const string header = "X-Correlation-Id";
        var input = context.Request.Headers[header];
        var candidate = input.Count == 1 ? input[0] : null;
        var id = candidate is { Length: > 0 and <= 64 } &&
            candidate.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
            ? candidate : Guid.NewGuid().ToString("N");
        context.TraceIdentifier = id;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[header] = id;
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            if (context.Request.Path.StartsWithSegments("/api"))
                context.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
        using (LogContext.PushProperty("CorrelationId", id))
            await next(context);
    }
}

public sealed class GlobalExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var status = exception switch
        {
            BadHttpRequestException bad => bad.StatusCode,
            InvalidDataException => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError
        };
        context.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = status == 500 ? "Error interno del servidor" : "La solicitud es inválida",
                Instance = context.Request.Path
            }
        });
    }
}

public sealed class BearerOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<IAllowAnonymous>().Any() || !metadata.OfType<IAuthorizeData>().Any())
            return;

        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecurityScheme { Reference = new OpenApiReference { Id = "Bearer", Type = ReferenceType.SecurityScheme } }] = []
        });
    }
}

internal static class ApiSupport
{
    public static void AddApiValidators(this IServiceCollection services)
    {
        services.AddSingleton<IValidator<LoginRequest>, LoginValidator>();
        services.AddSingleton<IValidator<RefreshRequest>, RefreshValidator>();
        services.AddSingleton<IValidator<LogoutRequest>, LogoutValidator>();
        services.AddSingleton<IValidator<UserRequest>, UserValidator>();
        services.AddSingleton<IValidator<PropertyRequest>, PropertyValidator>();
        services.AddSingleton<IValidator<UnitRequest>, UnitValidator>();
        services.AddSingleton<IValidator<LeaseTenantRequest>, LeaseTenantValidator>();
        services.AddSingleton<IValidator<ContractRequest>, ContractValidator>();
        services.AddSingleton<IValidator<ChangeTermsRequest>, ChangeTermsValidator>();
        services.AddSingleton<IValidator<RejectPaymentRequest>, RejectPaymentValidator>();
        services.AddSingleton<IValidator<RecordPaymentRequest>, RecordPaymentValidator>();
        services.AddSingleton<IValidator<ApprovePaymentRequest>, ApprovePaymentValidator>();
        services.AddSingleton<IValidator<ExtraordinaryChargeRequest>, ExtraordinaryChargeValidator>();
        services.AddSingleton<IValidator<ManualLateFeeRequest>, ManualLateFeeValidator>();
        services.AddSingleton<IValidator<RenewContractRequest>, RenewContractValidator>();
        services.AddSingleton<IValidator<OrganizationSettingsRequest>, OrganizationSettingsValidator>();
        services.AddSingleton<IValidator<ExpenseRequest>, ExpenseValidator>();
        services.AddSingleton<IValidator<ProfileRequest>, ProfileValidator>();
        services.AddSingleton<IValidator<ChangePasswordRequest>, ChangePasswordValidator>();
        services.AddSingleton<IValidator<AssistantRequest>, AssistantValidator>();
    }

    public static RouteHandlerBuilder Validate<T>(this RouteHandlerBuilder builder) where T : class
    {
        return builder.AddEndpointFilter(async (context, next) =>
        {
            var value = context.Arguments.OfType<T>().SingleOrDefault();
            if (value is null)
                return await next(context);
            var validator = context.HttpContext.RequestServices.GetRequiredService<IValidator<T>>();
            var validation = await validator.ValidateAsync(value, context.HttpContext.RequestAborted);
            return validation.IsValid ? await next(context) : Results.ValidationProblem(validation.ToDictionary());
        }).ProducesValidationProblem();
    }

    public static IResult ToHttp<T>(this Result<T> result, Func<T, IResult>? success = null) =>
        result.Succeeded ? success?.Invoke(result.Value) ?? Results.Ok(result.Value) : ToProblem(result.Error!);

    public static IResult ToProblem(Error error) => Results.Problem(
        statusCode: error.Kind switch
        {
            ErrorKind.Invalid => 400,
            ErrorKind.Unauthorized => 401,
            ErrorKind.Forbidden => 403,
            ErrorKind.NotFound => 404,
            ErrorKind.Conflict => 409,
            _ => 500
        }, detail: error.Message, extensions: new Dictionary<string, object?> { ["code"] = error.Code });

    public static IResult File(DocumentDownload file) => Results.File(file.Content, file.ContentType, file.FileName);

    public static IResult BadMonth() => ToProblem(Error.Invalid("billing.month", "Usa el formato YYYY-MM para el mes."));
}

