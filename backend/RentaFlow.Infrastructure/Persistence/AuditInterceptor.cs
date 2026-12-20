using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RentaFlow.Application;
using RentaFlow.Domain;

namespace RentaFlow.Infrastructure.Persistence;

public sealed class AuditInterceptor(ICurrentUserService current, IBusinessClock clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Prepare(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Prepare(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Prepare(DbContext? context)
    {
        if (context is not RentaFlowDbContext db)
            return;
        var changes = db.ChangeTracker.Entries()
            .Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToArray();
        foreach (var change in changes)
        {
            var organization = change.Entity switch
            {
                TenantEntity entity => entity.OrganizationId,
                Organization entity => entity.Id,
                _ => Guid.Empty
            };
            if (organization == Guid.Empty || organization != db.OrganizationId)
                throw new InvalidOperationException("Una escritura intentó salir del ámbito de la organización.");

            if (!db.Database.IsSqlServer() && change.Entity is Contract or RentCharge or RefreshToken or Unit or User &&
                change.State != EntityState.Deleted)
            {
                var version = change.Property("RowVersion");
                version.CurrentValue = Guid.NewGuid().ToByteArray();
                if (change.State == EntityState.Modified)
                    version.IsModified = true;
            }

            if (change.Entity is not (Contract or RentCharge or ChargePayment or Invoice or Expense or Organization))
                continue;
            var creating = change.State == EntityState.Added;
            var deleting = change.State == EntityState.Deleted;
            db.Add(new AuditLog(organization, current.UserId, change.Metadata.ClrType.Name, ((Entity)change.Entity).Id,
                creating ? "Created" : deleting ? "Deleted" : "Updated", creating ? null : Serialize(change, original: true),
                deleting ? "{}" : Serialize(change, original: false), clock.UtcNow));
        }
    }

    private static string Serialize(EntityEntry entry, bool original) =>
        JsonSerializer.Serialize(entry.Properties.Where(x => x.Metadata.Name != "RowVersion")
            .ToDictionary(x => x.Metadata.Name, x => original ? x.OriginalValue : x.CurrentValue));
}

