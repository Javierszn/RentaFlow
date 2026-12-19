using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using RentaFlow.Application;
using RentaFlow.Domain;

namespace RentaFlow.Infrastructure.Persistence;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<RentaFlowDbContext>
{
    public RentaFlowDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__SqlServer") ??
            "Server=localhost;Database=RentaFlow;Integrated Security=true;Encrypt=true";
        var options = new DbContextOptionsBuilder<RentaFlowDbContext>().UseSqlServer(connection).Options;
        return new RentaFlowDbContext(options, new TenantScope(new DesignTimeUser()));
    }

    private sealed class DesignTimeUser : ICurrentUserService
    {
        public Guid? UserId => null;
        public Guid? OrganizationId => null;
        public UserRole? Role => null;
    }
}

