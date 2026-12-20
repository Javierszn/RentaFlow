using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed class ContractService(IAppData data, IBusinessClock clock, LeasingQueries queries)
{
    public async Task<IReadOnlyList<ContractView>> ListAsync(Page page, CancellationToken ct) =>
        (await data.ListAsync(Details(queries.Contracts(), page), ct)).Select(x => x.ToView()).ToArray();

    public async Task<Result<ContractView>> GetAsync(Guid id, CancellationToken ct)
    {
        var details = await data.FirstAsync(Details(queries.Contracts().Where(x => x.Id == id)), ct);
        return details is null ? Error.NotFound("el contrato") : details.ToView();
    }

    public async Task<Result<ContractView>> CreateAsync(ContractRequest input, CancellationToken ct)
    {
        var unit = await data.FirstAsync(data.Query<Unit>(true).Where(x => x.Id == input.UnitId), ct);
        if (unit is null || !await data.AnyAsync(data.Query<Property>().Where(x => x.Id == unit.PropertyId && x.IsActive), ct))
            return Error.NotFound("la unidad en una propiedad activa");
        if (!await data.AnyAsync(data.Query<LeaseTenant>().Where(x => x.Id == input.LeaseTenantId), ct))
            return Error.NotFound("el arrendatario");
        var today = clock.Today;
        if (input.EndDate < today)
            return Error.Invalid("contract.end_date", "La fecha de fin debe ser hoy o posterior.");

        var existing = await data.ListAsync(data.Query<Contract>().Where(x => x.UnitId == unit.Id &&
            (x.Status == ContractStatus.Active || x.Status == ContractStatus.ExpiringSoon ||
                (x.EndDate >= input.StartDate && x.StartDate <= input.EndDate))), ct);
        if (existing.Any(x => x.ReservesUnit || x.Overlaps(unit.Id, input.StartDate, input.EndDate)))
            return Error.Conflict("contract.overlap", "La unidad ya tiene un contrato vigente o las fechas se traslapan.");

        var occupancyError = unit.Occupy();
        if (occupancyError is not null)
            return Error.Conflict(occupancyError);
        var contract = new Contract(unit.OrganizationId, unit.Id, input.LeaseTenantId,
            input.StartDate, input.EndDate, input.Terms!, today);
        data.Add(contract);
        return await data.TrySaveAsync(ct) ? await GetAsync(contract.Id, ct) : Error.ConcurrentWrite;
    }

    public async Task<Result<ContractView>> ChangeTermsAsync(Guid id, ChangeTermsRequest input, CancellationToken ct)
    {
        var contract = await data.FirstAsync(queries.Contracts(true).Where(x => x.Id == id), ct);
        if (contract is null)
            return Error.NotFound("el contrato");
        var error = contract.ChangeTerms(input.Terms!, clock.Today);
        if (error is not null)
            return Error.Conflict(error);
        return await data.TrySaveAsync(ct) ? await GetAsync(id, ct) : Error.ConcurrentWrite;
    }

    public async Task<Result<ContractView>> RenewAsync(Guid id, RenewContractRequest input, CancellationToken ct)
    {
        var prior = await data.FirstAsync(queries.Contracts(true).Where(x => x.Id == id), ct);
        if (prior is null)
            return Error.NotFound("el contrato");
        if (!prior.ReservesUnit && prior.Status != ContractStatus.Expired)
            return Error.Conflict("contract.renewal", "Solo puedes renovar contratos activos, por vencer o vencidos.");

        var today = clock.Today;
        if (input.StartDate < today || input.StartDate <= prior.StartDate ||
            (prior.Status == ContractStatus.Expired && input.StartDate <= prior.EffectiveEnd))
            return Error.Invalid("contract.renewal_date", "El nuevo contrato debe iniciar a partir de hoy y sin traslapar el anterior.");
        var terms = input.Terms ?? prior.Terms with
        {
            MonthlyRent = Mxn.Round(prior.MonthlyRent * (1 + (input.IncreasePercentage ?? 0) / 100))
        };
        if (!terms.IsValid)
            return Error.Invalid("contract.terms", "Los importes de la renovación están fuera del rango permitido.");

        var unit = await data.FirstAsync(data.Query<Unit>(true).Where(x => x.Id == prior.UnitId), ct);
        if (unit is null || !await data.AnyAsync(data.Query<Property>().Where(x => x.Id == unit.PropertyId && x.IsActive), ct))
            return Error.NotFound("la unidad en una propiedad activa");
        if (unit.Status == UnitStatus.Maintenance || (prior.Status == ContractStatus.Expired && unit.Status != UnitStatus.Available))
            return Error.Conflict("unit.unavailable", "La unidad ya no está disponible para renovar.");
        var otherContracts = await data.ListAsync(data.Query<Contract>().Where(x => x.UnitId == unit.Id && x.Id != id &&
            (x.RenewedFromId == id || x.Status == ContractStatus.Active || x.Status == ContractStatus.ExpiringSoon ||
                (x.EndDate >= input.StartDate && x.StartDate <= input.EndDate))), ct);
        if (otherContracts.Any(x => x.RenewedFromId == id || x.ReservesUnit || x.Overlaps(unit.Id, input.StartDate, input.EndDate)))
            return Error.Conflict("contract.overlap", "El contrato ya se renovó o la unidad tiene otra vigencia que se traslapa.");

        var renewal = new Contract(prior.OrganizationId, prior.UnitId, prior.LeaseTenantId, input.StartDate,
            input.EndDate, terms, today, prior.Id);
        var reserves = prior.ReservesUnit;
        if (reserves && prior.CloseForRenewal(input.StartDate, today) is { } closeError)
            return Error.Conflict(closeError);

        var saved = await data.TrySaveInTransactionAsync(async token =>
        {
            // SQL Server checks the reservation index on each write. Close the old row before inserting the new one.
            if (reserves && !await data.TrySaveAsync(token))
                return false;
            unit.Occupy();
            data.Add(renewal);
            return await data.TrySaveAsync(token);
        }, ct);

        return saved ? await GetAsync(renewal.Id, ct) : Error.ConcurrentWrite;
    }

    public async Task<Result<ContractView>> TerminateAsync(Guid id, CancellationToken ct)
    {
        var contract = await data.FirstAsync(queries.Contracts(true).Where(x => x.Id == id), ct);
        if (contract is null)
            return Error.NotFound("el contrato");
        var error = contract.Terminate(clock.Today);
        if (error is not null)
            return Error.Conflict(error);

        var unit = await data.FirstAsync(data.Query<Unit>(true).Where(x => x.Id == contract.UnitId), ct);
        unit?.Release();
        return await data.TrySaveAsync(ct) ? await GetAsync(id, ct) : Error.ConcurrentWrite;
    }

    private IQueryable<ContractDetails> Details(IQueryable<Contract> source, Page? page = null)
    {
        var query = from contract in source
            join unit in data.Query<Unit>() on contract.UnitId equals unit.Id
            join property in data.Query<Property>() on unit.PropertyId equals property.Id
            join tenant in data.Query<LeaseTenant>() on contract.LeaseTenantId equals tenant.Id
            select new { contract, unit, property, tenant };
        if (page is { } number)
            query = number.Apply(query.OrderByDescending(x => x.contract.StartDate).ThenBy(x => x.contract.Id));
        return query.Select(x => new ContractDetails(x.contract, x.unit, x.property, x.tenant));
    }

    private sealed record ContractDetails(Contract Contract, Unit Unit, Property Property, LeaseTenant Tenant)
    {
        public ContractView ToView() => ContractView.From(Contract, Unit, Property, Tenant);
    }
}

