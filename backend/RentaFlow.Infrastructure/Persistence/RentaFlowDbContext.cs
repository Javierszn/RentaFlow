using System.Linq.Expressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using RentaFlow.Application;
using RentaFlow.Domain;

namespace RentaFlow.Infrastructure.Persistence;

public sealed class TenantScope(ICurrentUserService current)
{
    private Guid? systemOrganizationId;
    public Guid? OrganizationId => systemOrganizationId ?? current.OrganizationId;

    internal void UseOrganization(Guid id)
    {
        if (id == Guid.Empty || (systemOrganizationId is { } previous && previous != id))
            throw new InvalidOperationException("La organización del ámbito no es válida.");
        systemOrganizationId = id;
    }
}

public sealed class RentaFlowDbContext(DbContextOptions<RentaFlowDbContext> options, TenantScope tenantScope)
    : DbContext(options), IAppData
{
    public Guid? OrganizationId => tenantScope.OrganizationId;

    public IQueryable<TEntity> Query<TEntity>(bool tracked = false) where TEntity : Entity =>
        tracked ? Set<TEntity>().AsTracking() : Set<TEntity>();

    public Task<List<T>> ListAsync<T>(IQueryable<T> query, CancellationToken ct) => query.ToListAsync(ct);
    public Task<T?> FirstAsync<T>(IQueryable<T> query, CancellationToken ct) => query.FirstOrDefaultAsync(ct);
    public Task<bool> AnyAsync<T>(IQueryable<T> query, CancellationToken ct) => query.AnyAsync(ct);
    void IAppData.Add(Entity entity) => Add(entity);
    void IAppData.Remove(Entity entity) => Remove(entity);
    public void ResetTracking() => ChangeTracker.Clear();

    public async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException ex) when (IsWriteConflict(ex))
        {
            return false;
        }
    }

    public async Task<bool> TrySaveInTransactionAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken ct)
    {
        await using var transaction = await Database.BeginTransactionAsync(ct);
        if (!await operation(ct))
            return false;
        await transaction.CommitAsync(ct);
        return true;
    }

    internal Task<List<Guid>> ActiveOrganizationIdsAsync(CancellationToken ct) =>
        Set<Organization>().IgnoreQueryFilters().AsNoTracking().Where(x => x.IsActive)
            .Select(x => x.Id).ToListAsync(ct);

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    protected override void OnModelCreating(ModelBuilder model)
    {
        var org = model.Entity<Organization>();
        org.ToTable("Organizations");
        org.HasKey(x => x.Id);
        org.Property(x => x.Id).ValueGeneratedNever();
        org.Property(x => x.Name).HasMaxLength(200);
        org.Property(x => x.TaxId).HasMaxLength(13);
        org.Property(x => x.TrackExpenses).HasDefaultValue(false);
        org.Property(x => x.ContactWhatsApp).HasMaxLength(Organization.MaxContactWhatsAppLength);
        org.HasQueryFilter(x => x.Id == OrganizationId);

        var user = Tenant<User>(model, "Users");
        user.Property(x => x.Email).HasMaxLength(254);
        user.Property(x => x.PasswordHash).HasMaxLength(128);
        user.Property(x => x.FullName).HasMaxLength(150);
        user.Property(x => x.AvatarFileKey).HasMaxLength(40);
        RowVersion(user.Property(x => x.RowVersion));
        user.HasIndex(x => new { x.OrganizationId, x.Email }).IsUnique();

        var tokens = Tenant<RefreshToken>(model, "RefreshTokens");
        tokens.Property(x => x.TokenHash).HasMaxLength(64).IsUnicode(false).IsFixedLength();
        tokens.HasIndex(x => new { x.OrganizationId, x.TokenHash }).IsUnique();
        tokens.HasIndex(x => new { x.OrganizationId, x.UserId, x.FamilyId });
        Relate<RefreshToken, User>(tokens, x => new { x.OrganizationId, x.UserId });
        RowVersion(tokens.Property(x => x.RowVersion));

        var properties = Tenant<Property>(model, "Properties");
        properties.Property(x => x.Name).HasMaxLength(150);
        properties.Property(x => x.Address).HasMaxLength(300);
        properties.Property(x => x.City).HasMaxLength(120);

        var units = Tenant<Unit>(model, "Units");
        units.Property(x => x.Code).HasMaxLength(40);
        units.Property(x => x.AreaSqm).HasPrecision(12, 2);
        Money(units.Property(x => x.BaseMonthlyRent), units.Property(x => x.DefaultMaintenanceFee));
        units.HasIndex(x => new { x.OrganizationId, x.PropertyId, x.Code }).IsUnique();
        Relate<Unit, Property>(units, x => new { x.OrganizationId, x.PropertyId });
        RowVersion(units.Property(x => x.RowVersion));

        var tenants = Tenant<LeaseTenant>(model, "LeaseTenants");
        tenants.Property(x => x.BusinessName).HasMaxLength(200);
        tenants.Property(x => x.Rfc).HasMaxLength(13);
        tenants.Property(x => x.TaxRegime).HasMaxLength(3);
        tenants.Property(x => x.CfdiUse).HasMaxLength(3);
        tenants.Property(x => x.ContactName).HasMaxLength(150);
        tenants.Property(x => x.Email).HasMaxLength(254);
        tenants.Property(x => x.WhatsAppPhone).HasMaxLength(16);
        Relate<LeaseTenant, User>(tenants, x => new { x.OrganizationId, x.UserId });

        var contracts = Tenant<Contract>(model, "Contracts");
        contracts.Ignore(x => x.Terms);
        Money(contracts.Property(x => x.MonthlyRent), contracts.Property(x => x.MaintenanceFee),
            contracts.Property(x => x.LateFeeValue), contracts.Property(x => x.SecurityDeposit));
        RowVersion(contracts.Property(x => x.RowVersion));
        Relate<Contract, Unit>(contracts, x => new { x.OrganizationId, x.UnitId });
        Relate<Contract, LeaseTenant>(contracts, x => new { x.OrganizationId, x.LeaseTenantId });
        Relate<Contract, Contract>(contracts, x => new { x.OrganizationId, x.RenewedFromId });
        contracts.HasIndex(x => new { x.OrganizationId, x.RenewedFromId }).IsUnique().HasFilter("[RenewedFromId] IS NOT NULL");
        contracts.HasIndex(x => new { x.OrganizationId, x.UnitId }, "UX_Contracts_ReservedUnit")
            .IsUnique().HasFilter("[Status] IN (0, 1)");
        contracts.ToTable(x =>
        {
            x.HasCheckConstraint("CK_Contracts_Dates", "[EndDate] >= [StartDate]");
            x.HasCheckConstraint("CK_Contracts_DueDay", "[PaymentDueDay] BETWEEN 1 AND 28");
        });

        var charges = Tenant<RentCharge>(model, "RentCharges");
        charges.Property(x => x.ReceiptFileKey).HasMaxLength(40);
        charges.Property(x => x.RejectionReason).HasMaxLength(500);
        charges.Property(x => x.Kind).HasDefaultValue(ChargeKind.MonthlyRent);
        charges.Property(x => x.Concept).HasMaxLength(120).HasDefaultValue(RentCharge.MonthlyConcept);
        charges.Property(x => x.Description).HasMaxLength(400);
        Money(charges.Property(x => x.BaseRentAmount), charges.Property(x => x.MaintenanceAmount),
            charges.Property(x => x.LateFeeAmount), charges.Property(x => x.TotalAmount),
            charges.Property(x => x.PaidAmount));
        charges.Property(x => x.PaidAmount).HasDefaultValue(0m);
        RowVersion(charges.Property(x => x.RowVersion));
        Relate<RentCharge, Contract>(charges, x => new { x.OrganizationId, x.ContractId });
        Relate<RentCharge, User>(charges, x => new { x.OrganizationId, x.ReviewedByUserId });
        charges.HasIndex(x => new { x.ContractId, x.BillingPeriod }).IsUnique()
            .HasFilter(Database.IsSqlServer() ? "[Kind] = 0" : "Kind = 0");
        charges.HasIndex(x => new { x.OrganizationId, x.BillingPeriod });
        charges.HasIndex(x => new { x.OrganizationId, x.Status, x.DueDate });
        charges.HasIndex(x => new { x.OrganizationId, x.DueDate });
        charges.HasIndex(x => new { x.OrganizationId, x.LastPaymentAt });

        var payments = Tenant<ChargePayment>(model, "ChargePayments");
        payments.Property(x => x.Reference).HasMaxLength(100);
        payments.Property(x => x.Notes).HasMaxLength(300);
        Money(payments.Property(x => x.Amount));
        Relate<ChargePayment, RentCharge>(payments, x => new { x.OrganizationId, x.RentChargeId });
        Relate<ChargePayment, User>(payments, x => new { x.OrganizationId, x.RecordedByUserId });
        payments.HasIndex(x => new { x.OrganizationId, x.RentChargeId, x.PaidAt });
        if (!Database.IsSqlServer())
        {
            charges.Property(x => x.LastPaymentAt).HasConversion<DateTimeOffsetToBinaryConverter>();
            payments.Property(x => x.PaidAt).HasConversion<DateTimeOffsetToBinaryConverter>();
        }

        var invoices = Tenant<Invoice>(model, "Invoices");
        invoices.Property(x => x.Series).HasMaxLength(12);
        invoices.Property(x => x.Folio).HasMaxLength(40);
        invoices.Property(x => x.XmlFileKey).HasMaxLength(40);
        invoices.Property(x => x.PdfFileKey).HasMaxLength(40);
        Relate<Invoice, RentCharge>(invoices, x => new { x.OrganizationId, x.RentChargeId });
        invoices.HasIndex(x => new { x.OrganizationId, x.RentChargeId }).IsUnique();

        var expenses = Tenant<Expense>(model, "Expenses");
        expenses.Property(x => x.Description).HasMaxLength(250);
        expenses.Property(x => x.Reference).HasMaxLength(100);
        Money(expenses.Property(x => x.Amount));
        Relate<Expense, Property>(expenses, x => new { x.OrganizationId, x.PropertyId });
        Relate<Expense, User>(expenses, x => new { x.OrganizationId, x.RecordedByUserId });
        expenses.HasIndex(x => new { x.OrganizationId, x.ExpenseDate });
        if (!Database.IsSqlServer())
            expenses.Property(x => x.CreatedAt).HasConversion<DateTimeOffsetToBinaryConverter>();

        var audit = Tenant<AuditLog>(model, "AuditLogs");
        audit.Property(x => x.EntityName).HasMaxLength(32);
        audit.Property(x => x.Action).HasMaxLength(12);
        audit.HasIndex(x => new { x.OrganizationId, x.EntityId, x.CreatedAt });
        audit.HasIndex(x => new { x.OrganizationId, x.CreatedAt });
        if (!Database.IsSqlServer())
            audit.Property(x => x.CreatedAt).HasConversion<DateTimeOffsetToBinaryConverter>();
    }

    private EntityTypeBuilder<T> Tenant<T>(ModelBuilder model, string table) where T : TenantEntity
    {
        var entity = model.Entity<T>();
        entity.ToTable(table);
        entity.HasKey(x => new { x.OrganizationId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.OrganizationId == OrganizationId);
        return entity;
    }

    private static void Relate<TDependent, TPrincipal>(EntityTypeBuilder<TDependent> builder,
        Expression<Func<TDependent, object?>> foreignKey)
        where TDependent : TenantEntity where TPrincipal : TenantEntity =>
        builder.HasOne<TPrincipal>().WithMany().HasForeignKey(foreignKey).OnDelete(DeleteBehavior.Restrict);

    private void RowVersion(PropertyBuilder<byte[]> property)
    {
        if (Database.IsSqlServer())
            property.IsRowVersion();
        else
            property.IsConcurrencyToken().ValueGeneratedNever();
    }

    private static void Money(params PropertyBuilder<decimal>[] properties)
    {
        foreach (var property in properties)
            property.HasPrecision(18, 2);
    }

    private static bool IsWriteConflict(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 1205 or 2601 or 2627 } ||
        exception.InnerException is { } sqlite && sqlite.GetType().FullName == "Microsoft.Data.Sqlite.SqliteException" &&
        sqlite.GetType().GetProperty("SqliteExtendedErrorCode")?.GetValue(sqlite) is 1555 or 2067;
}

