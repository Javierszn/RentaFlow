using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RentaFlow.Application;
using RentaFlow.Infrastructure;
using RentaFlow.Infrastructure.Persistence;

namespace RentaFlow.Tests;

internal sealed class RentaFlowFactory(Action<IServiceCollection>? configureServices = null) : WebApplicationFactory<Program>
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("RentaFlow.Tests-");
    private readonly TestClock clock = new();
    private string? sqliteConnection;
    private string? sqlServerConnection;

    public static readonly DateOnly Today = new(2026, 6, 18);
    public const string Period = "2026-06";
    public const string AdminEmail = "admin@tests.rentaflow.mx";
    public const string Password = "Pruebas_RentaFlow-2026!";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = "UmVudGFGbG93LVRlc3QtSldULVNpZ25pbmctS2V5LVNvbG8tUHJ1ZWJhcw==",
            ["Billing:Enabled"] = "false",
            ["FileStorage:Root"] = Path.Combine(temp.FullName, "files"),
            ["Swagger:Enabled"] = "true"
        }));

        var sql = Environment.GetEnvironmentVariable("RENTAFLOW_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(sql))
        {
            sqliteConnection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(temp.FullName, "rentaflow.db"),
                ForeignKeys = true,
                DefaultTimeout = 15
            }.ToString();
        }
        else
        {
            sqlServerConnection = new SqlConnectionStringBuilder(sql)
            {
                InitialCatalog = "RentaFlow_Test_" + Guid.NewGuid().ToString("N")
            }.ConnectionString;
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IBusinessClock>();
            services.AddSingleton<IBusinessClock>(clock);
            services.RemoveAll<DbContextOptions<RentaFlowDbContext>>();
            services.AddScoped(provider =>
            {
                var options = new DbContextOptionsBuilder<RentaFlowDbContext>();
                if (sqlServerConnection is not null)
                    options.UseSqlServer(sqlServerConnection);
                else
                    options.UseSqlite(sqliteConnection);
                return options.AddInterceptors(provider.GetRequiredService<AuditInterceptor>()).Options;
            });
            configureServices?.Invoke(services);
        });
    }

    public async Task PrepareAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RentaFlowDbContext>();
        if (sqlServerConnection is not null)
            await db.Database.MigrateAsync();
        else
            await db.Database.EnsureCreatedAsync();
    }

    public async Task<Guid> ProvisionAsync()
    {
        var id = Guid.NewGuid();
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DbInitializer>().BootstrapAsync(new BootstrapSettings
        {
            OrganizationId = id,
            Name = "Inmobiliaria de pruebas",
            TaxId = "IPD240101L18",
            AdminEmail = AdminEmail,
            AdminName = "Admin de pruebas",
            AdminPassword = Password
        }, CancellationToken.None);
        return id;
    }

    public async Task SeedDemoAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DbInitializer>().SeedDemoAsync(CancellationToken.None);
    }

    public void MoveTo(DateOnly date) => clock.Today = date;

    public override async ValueTask DisposeAsync()
    {
        if (sqlServerConnection is not null)
        {
            await using var scope = Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<RentaFlowDbContext>().Database.EnsureDeletedAsync();
        }

        await base.DisposeAsync();
        if (sqliteConnection is not null)
        {
            using var pool = new SqliteConnection(sqliteConnection);
            SqliteConnection.ClearPool(pool);
        }
        temp.Delete(recursive: true);
    }

    private sealed class TestClock : IBusinessClock
    {
        public DateOnly Today { get; set; } = RentaFlowFactory.Today;
        public DateTimeOffset UtcNow => new(Today, new TimeOnly(18, 0), TimeSpan.Zero);
    }
}

