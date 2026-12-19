using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed class DirectoryService(IAppData data, ICurrentUserService current, IPasswordHasher passwords,
    IBusinessClock clock)
{
    private Guid OrganizationId => current.OrganizationId ??
        throw new InvalidOperationException("Se requiere una sesión de organización.");

    public async Task<IReadOnlyList<UserView>> UsersAsync(Page page, CancellationToken ct) =>
        (await data.ListAsync(page.Apply(data.Query<User>().OrderBy(x => x.Email).ThenBy(x => x.Id)), ct))
        .Select(UserView.From).ToArray();

    public async Task<Result<UserView>> CreateUserAsync(UserRequest input, CancellationToken ct)
    {
        var email = User.NormalizeEmail(input.Email);
        if (await data.AnyAsync(data.Query<User>().Where(x => x.Email == email), ct))
            return Error.Conflict("user.email", "El correo ya está registrado en la organización.");

        var user = new User(OrganizationId, email, passwords.Hash(input.Password), input.FullName, input.Role, clock.UtcNow);
        data.Add(user);
        return await data.TrySaveAsync(ct) ? UserView.From(user) : Error.ConcurrentWrite;
    }

    public async Task<IReadOnlyList<PropertyView>> PropertiesAsync(Page page, CancellationToken ct) =>
        (await data.ListAsync(page.Apply(data.Query<Property>().OrderBy(x => x.Name).ThenBy(x => x.Id)), ct))
        .Select(PropertyView.From).ToArray();

    public async Task<Result<PropertyView>> PropertyAsync(Guid id, CancellationToken ct)
    {
        var entity = await data.FirstAsync(data.Query<Property>().Where(x => x.Id == id), ct);
        return entity is null ? Error.NotFound("la propiedad") : PropertyView.From(entity);
    }

    public async Task<Result<PropertyView>> SavePropertyAsync(Guid? id, PropertyRequest input, CancellationToken ct)
    {
        Property property;
        if (id is null)
        {
            property = new Property(OrganizationId, input.Name, input.Address, input.City, input.TotalFloors);
            data.Add(property);
        }
        else
        {
            var existing = await data.FirstAsync(data.Query<Property>(true).Where(x => x.Id == id), ct);
            if (existing is null)
                return Error.NotFound("la propiedad");
            property = existing;
            if (await data.AnyAsync(data.Query<Unit>().Where(x => x.PropertyId == id && x.Floor > input.TotalFloors), ct))
                return Error.Conflict("property.floors", "Existen unidades en un piso superior.");
        }
        property.Update(input.Name, input.Address, input.City, input.TotalFloors, input.IsActive);
        return await data.TrySaveAsync(ct) ? PropertyView.From(property) : Error.ConcurrentWrite;
    }

    public async Task<Result<IReadOnlyList<UnitView>>> UnitsAsync(Guid propertyId, Page page, CancellationToken ct)
    {
        if (!await data.AnyAsync(data.Query<Property>().Where(x => x.Id == propertyId), ct))
            return Error.NotFound("la propiedad");
        var units = await data.ListAsync(page.Apply(data.Query<Unit>().Where(x => x.PropertyId == propertyId)
            .OrderBy(x => x.Code).ThenBy(x => x.Id)), ct);
        return units.Select(UnitView.From).ToArray();
    }

    public async Task<Result<UnitView>> UnitAsync(Guid id, CancellationToken ct)
    {
        var entity = await data.FirstAsync(data.Query<Unit>().Where(x => x.Id == id), ct);
        return entity is null ? Error.NotFound("la unidad") : UnitView.From(entity);
    }

    public async Task<Result<UnitView>> SaveUnitAsync(Guid propertyId, Guid? id, UnitRequest input, CancellationToken ct)
    {
        var property = await data.FirstAsync(data.Query<Property>().Where(x => x.Id == propertyId), ct);
        if (property is null)
            return Error.NotFound("la propiedad");
        if (input.Floor > property.TotalFloors)
            return Error.Invalid("unit.floor", "El piso excede los niveles de la propiedad.");
        var code = input.Code.Trim().ToUpperInvariant();
        if (await data.AnyAsync(data.Query<Unit>().Where(x => x.PropertyId == propertyId && x.Code == code && x.Id != id), ct))
            return Error.Conflict("unit.code", "El código de unidad ya existe en la propiedad.");

        Unit unit;
        if (id is null)
        {
            unit = new Unit(OrganizationId, propertyId, code, input.Floor, input.AreaSqm,
                input.BaseMonthlyRent, input.DefaultMaintenanceFee, input.Maintenance);
            data.Add(unit);
        }
        else
        {
            var existing = await data.FirstAsync(data.Query<Unit>(true).Where(x => x.Id == id && x.PropertyId == propertyId), ct);
            if (existing is null)
                return Error.NotFound("la unidad");
            unit = existing;
            var error = unit.Update(code, input.Floor, input.AreaSqm, input.BaseMonthlyRent,
                input.DefaultMaintenanceFee, input.Maintenance);
            if (error is not null)
                return Error.Conflict(error);
        }
        return await data.TrySaveAsync(ct) ? UnitView.From(unit) : Error.ConcurrentWrite;
    }

    public async Task<IReadOnlyList<LeaseTenantView>> LeaseTenantsAsync(Page page, CancellationToken ct) =>
        (await data.ListAsync(page.Apply(data.Query<LeaseTenant>().OrderBy(x => x.BusinessName).ThenBy(x => x.Id)), ct))
        .Select(LeaseTenantView.From).ToArray();

    public async Task<Result<LeaseTenantView>> LeaseTenantAsync(Guid id, CancellationToken ct)
    {
        var entity = await data.FirstAsync(data.Query<LeaseTenant>().Where(x => x.Id == id), ct);
        return entity is null ? Error.NotFound("el arrendatario") : LeaseTenantView.From(entity);
    }

    public async Task<Result<LeaseTenantView>> SaveLeaseTenantAsync(Guid? id, LeaseTenantRequest input, CancellationToken ct)
    {
        if (input.UserId is { } userId && !await data.AnyAsync(data.Query<User>()
                .Where(x => x.Id == userId && x.Role == UserRole.Tenant && x.IsActive), ct))
            return Error.NotFound("el usuario arrendatario");

        LeaseTenant tenant;
        if (id is null)
        {
            tenant = new LeaseTenant(OrganizationId, input.UserId, input.BusinessName, input.Rfc, input.TaxRegime,
                input.CfdiUse, input.ContactName, input.Email, input.WhatsAppPhone);
            data.Add(tenant);
        }
        else
        {
            var existing = await data.FirstAsync(data.Query<LeaseTenant>(true).Where(x => x.Id == id), ct);
            if (existing is null)
                return Error.NotFound("el arrendatario");
            tenant = existing;
            tenant.Update(input.UserId, input.BusinessName, input.Rfc, input.TaxRegime,
                input.CfdiUse, input.ContactName, input.Email, input.WhatsAppPhone);
        }

        return await data.TrySaveAsync(ct) ? LeaseTenantView.From(tenant) : Error.ConcurrentWrite;
    }
}

public sealed class LeasingQueries(IAppData data, ICurrentUserService current)
{
    public IQueryable<Contract> Contracts(bool tracked = false)
    {
        var contracts = data.Query<Contract>(tracked);
        if (current.Role is UserRole.Admin or UserRole.Accountant)
            return contracts;
        if (current.Role != UserRole.Tenant || current.UserId is not { } user)
            return contracts.Where(_ => false);
        var owned = data.Query<LeaseTenant>().Where(x => x.UserId == user).Select(x => x.Id);
        return contracts.Where(x => owned.Contains(x.LeaseTenantId));
    }

    public IQueryable<RentCharge> Charges(bool tracked = false)
    {
        var contracts = Contracts().Select(c => c.Id);
        return data.Query<RentCharge>(tracked).Where(x => contracts.Contains(x.ContractId));
    }
}

