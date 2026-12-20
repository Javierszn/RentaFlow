using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RentaFlow.Application;
using RentaFlow.Domain;
using RentaFlow.Infrastructure.Persistence;

namespace RentaFlow.Infrastructure;

public sealed class BillingSettings
{
    public bool Enabled { get; init; } = true;
    public int IntervalMinutes { get; init; } = 60;
}

public static class Hosting
{
    public static IServiceCollection AddRentaFlowInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IBusinessClock, MexicoClock>();
        services.AddScoped<ICurrentUserService, HttpCurrentUser>();
        services.AddScoped<TenantScope>();
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<RentaFlowDbContext>((provider, options) =>
        {
            var connection = provider.GetRequiredService<IConfiguration>().GetConnectionString("SqlServer");
            options.UseSqlServer(connection);
            options.AddInterceptors(provider.GetRequiredService<AuditInterceptor>());
        });
        services.AddScoped<IAppData>(p => p.GetRequiredService<RentaFlowDbContext>());
        services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<JwtSessionValidator>();
        services.AddSingleton<IFileStorageService, LocalFileStorageService>();
        services.AddSingleton<IPacBillingService, MockPacBillingService>();
        services.AddSingleton<IReceiptPdfService, QuestReceiptPdfService>();
        services.AddSingleton<IChargeReportExporter, ChargeReportExporter>();
        services.AddSingleton<INotificationService, WhatsAppNotifications>();
        services.AddScoped<BillingCycle>();
        services.AddScoped<DirectoryService>();
        services.AddScoped<LeasingQueries>();
        services.AddScoped<ContractService>();
        services.AddScoped<ChargeService>();
        services.AddScoped<ReportingService>();
        services.AddScoped<ExpenseService>();
        services.AddScoped<ProfileService>();
        services.AddScoped<LocalAssistant>();
        services.AddOptions<AssistantOptions>().Bind(configuration.GetSection("Assistant"));
        services.AddHttpClient<IAssistantService, HybridAssistant>(client => client.Timeout = TimeSpan.FromSeconds(8))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddScoped<DbInitializer>();
        services.AddOptions<JwtSettings>().Bind(configuration.GetSection("Jwt"))
            .Validate(x => x.HasValidKey() && x.AccessMinutes is >= 15 and <= 30 && x.RefreshDays is >= 1 and <= 90 &&
                !string.IsNullOrWhiteSpace(x.Issuer) && !string.IsNullOrWhiteSpace(x.Audience),
                "Configura Jwt:SigningKey con al menos 32 bytes base64 y duraciones válidas.").ValidateOnStart();
        services.AddOptions<FileStorageSettings>().Bind(configuration.GetSection("FileStorage"))
            .Validate(x => !string.IsNullOrWhiteSpace(x.Root), "Configura FileStorage:Root.").ValidateOnStart();
        services.AddOptions<BillingSettings>().Bind(configuration.GetSection("Billing"))
            .Validate(x => x.IntervalMinutes is >= 1 and <= 1440, "Billing:IntervalMinutes debe estar entre 1 y 1440.")
            .ValidateOnStart();
        services.AddOptions<DatabaseSettings>().Bind(configuration.GetSection("Database"));
        services.AddHostedService<MonthlyBillingHostedService>();
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("sql", tags: ["ready"]);
        return services;
    }

    public static async Task InitializeRentaFlowAsync(this IServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var config = provider.GetRequiredService<IConfiguration>();
        var environment = provider.GetRequiredService<IHostEnvironment>();
        var licenseName = config["QuestPDF:License"] ?? "Community";
        if (!Enum.TryParse<QuestPDF.Infrastructure.LicenseType>(licenseName, true, out var license) || !Enum.IsDefined(license))
            throw new InvalidOperationException("QuestPDF:License no es válido.");
        QuestPDF.Settings.License = license;

        var settings = provider.GetRequiredService<IOptions<DatabaseSettings>>().Value;
        if (settings.ApplyMigrations)
            await provider.GetRequiredService<RentaFlowDbContext>().Database.MigrateAsync(ct);
        if (settings.SeedDemo)
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("El seed con credenciales públicas requiere Development.");
            await using var demoScope = services.CreateAsyncScope();
            await demoScope.ServiceProvider.GetRequiredService<DbInitializer>().SeedDemoAsync(ct);
        }

        if (settings.Bootstrap is { } bootstrap)
        {
            await using var bootstrapScope = services.CreateAsyncScope();
            await bootstrapScope.ServiceProvider.GetRequiredService<DbInitializer>().BootstrapAsync(bootstrap, ct);
        }
    }
}

public sealed class DatabaseHealthCheck(IServiceScopeFactory scopes) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RentaFlowDbContext>();
        _ = await db.Set<Organization>().IgnoreQueryFilters().AsNoTracking().AnyAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}

public sealed class MonthlyBillingHostedService(IServiceScopeFactory scopes, IOptions<BillingSettings> options,
    ILogger<MonthlyBillingHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
            return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.IntervalMinutes));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "No se pudo enumerar organizaciones para el ciclo de facturación");
            }
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        await using var listingScope = scopes.CreateAsyncScope();
        var organizations = await listingScope.ServiceProvider.GetRequiredService<RentaFlowDbContext>()
            .ActiveOrganizationIdsAsync(ct);

        foreach (var organization in organizations)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<TenantScope>().UseOrganization(organization);
                var result = await scope.ServiceProvider.GetRequiredService<BillingCycle>().RunAsync(ct);
                if (result.Succeeded)
                    logger.LogInformation("Ciclo {Period} para {OrganizationId}: {Created} creados y {Overdue} vencidos",
                        result.Value.BillingPeriod, organization, result.Value.ChargesCreated, result.Value.ChargesOverdue);
                else
                    logger.LogWarning("Ciclo sin guardar para {OrganizationId}: {Code}", organization, result.Error!.Code);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Falló el ciclo para la organización {OrganizationId}", organization);
            }
        }
    }
}

