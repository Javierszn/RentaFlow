using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed record OrganizationSettingsView(Guid Id, string Name, string TaxId, bool TrackExpenses, string? ContactWhatsApp)
{
    public static OrganizationSettingsView From(Organization value) =>
        new(value.Id, value.Name, value.TaxId, value.TrackExpenses, value.ContactWhatsApp);
}

public sealed record ExpenseView(Guid Id, Guid? PropertyId, string? PropertyName, ExpenseCategory Category,
    string Description, decimal Amount, DateOnly ExpenseDate, string? Reference, Guid RecordedByUserId, DateTimeOffset CreatedAt)
{
    public static ExpenseView From(Expense value, string? propertyName) => new(value.Id, value.PropertyId, propertyName,
        value.Category, value.Description, value.Amount, value.ExpenseDate, value.Reference, value.RecordedByUserId, value.CreatedAt);
}

public sealed record ExpenseFilter(DateOnly? From, DateOnly? To, Guid? PropertyId, ExpenseCategory? Category = null)
{
    public IQueryable<Expense> Apply(IQueryable<Expense> query)
    {
        if (From is { } from)
            query = query.Where(x => x.ExpenseDate >= from);
        if (To is { } to)
            query = query.Where(x => x.ExpenseDate <= to);
        if (PropertyId is { } property)
            query = query.Where(x => x.PropertyId == property);
        if (Category is { } category)
            query = query.Where(x => x.Category == category);
        return query;
    }
}

public sealed class ExpenseService(IAppData data, ICurrentUserService current, IBusinessClock clock)
{
    public async Task<Result<OrganizationSettingsView>> SettingsAsync(CancellationToken ct)
    {
        var organization = await data.FirstAsync(data.Query<Organization>(), ct);
        return organization is not null ? OrganizationSettingsView.From(organization) : Error.NotFound("la organización");
    }

    public async Task<Result<OrganizationSettingsView>> UpdateSettingsAsync(OrganizationSettingsRequest input, CancellationToken ct)
    {
        var organization = await data.FirstAsync(data.Query<Organization>(true), ct);
        if (organization is null)
            return Error.NotFound("la organización");
        organization.UpdateSettings(input.Name, input.TaxId, input.TrackExpenses, input.ContactWhatsApp);
        return await data.TrySaveAsync(ct) ? OrganizationSettingsView.From(organization) : Error.ConcurrentWrite;
    }

    public async Task<decimal?> TotalAsync(ExpenseFilter filter, CancellationToken ct)
    {
        if (!await IsEnabledAsync(ct))
            return null;
        var amounts = await data.ListAsync(filter.Apply(data.Query<Expense>()).Select(x => x.Amount), ct);
        return amounts.Sum();
    }

    public async Task<Result<IReadOnlyList<ExpenseView>>> ListAsync(ExpenseFilter filter, Page page, CancellationToken ct)
    {
        if (!await IsEnabledAsync(ct))
            return Disabled;
        var properties = data.Query<Property>();
        var rows = from value in filter.Apply(data.Query<Expense>())
            join property in properties on value.PropertyId equals (Guid?)property.Id into relation
            from property in relation.DefaultIfEmpty()
            orderby value.ExpenseDate descending, value.Id
            select new { value, PropertyName = property == null ? null : property.Name };
        return (await data.ListAsync(page.Apply(rows), ct)).Select(x => ExpenseView.From(x.value, x.PropertyName)).ToArray();
    }

    public async Task<Result<ExpenseView>> CreateAsync(ExpenseRequest input, CancellationToken ct)
    {
        if (!await IsEnabledAsync(ct))
            return Disabled;
        if (current.OrganizationId is not { } organizationId || current.UserId is not { } userId)
            return Error.Unauthorized;
        var property = input.PropertyId is { } id
            ? await data.FirstAsync(data.Query<Property>().Where(x => x.Id == id), ct) : null;
        if (input.PropertyId is not null && property is null)
            return Error.NotFound("la propiedad");
        var expense = new Expense(organizationId, input.PropertyId, input.Category, input.Description,
            input.Amount, input.ExpenseDate, input.Reference, userId, clock.UtcNow);
        data.Add(expense);
        return await data.TrySaveAsync(ct) ? ExpenseView.From(expense, property?.Name) : Error.ConcurrentWrite;
    }

    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken ct)
    {
        if (!await IsEnabledAsync(ct))
            return Disabled;
        var expense = await data.FirstAsync(data.Query<Expense>(true).Where(x => x.Id == id), ct);
        if (expense is null)
            return Error.NotFound("el gasto");
        data.Remove(expense);
        return await data.TrySaveAsync(ct) ? true : Error.ConcurrentWrite;
    }

    private Task<bool> IsEnabledAsync(CancellationToken ct) => data.AnyAsync(data.Query<Organization>().Where(x => x.TrackExpenses), ct);
    private static Error Disabled => new("expenses.disabled", "El control de gastos está desactivado.", ErrorKind.Forbidden);
}

