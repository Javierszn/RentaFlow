using System.Globalization;
using System.Text;
using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed class ReportingService(IAppData data, IBusinessClock clock)
{
    public async Task<Result<DashboardView>> DashboardAsync(BillingMonth month, Guid? propertyId, CancellationToken ct)
    {
        if (propertyId is { } id && !await data.AnyAsync(data.Query<Property>().Where(x => x.Id == id), ct))
            return Error.NotFound("la propiedad");

        var units = data.Query<Unit>();
        if (propertyId is { } property)
            units = units.Where(x => x.PropertyId == property);

        var contracts = data.Query<Contract>().Where(x => units.Select(u => u.Id).Contains(x.UnitId));
        var charges = await data.ListAsync(data.Query<RentCharge>().Where(x => x.BillingPeriod >= month.AddMonths(-5).FirstDay &&
            x.BillingPeriod <= month.FirstDay && contracts.Select(c => c.Id).Contains(x.ContractId))
            .Select(x => new { x.BillingPeriod, x.ContractId, x.BaseRentAmount, x.MaintenanceAmount, x.TotalAmount,
                x.DueDate, x.Status }), ct);

        var today = clock.Today;
        var occupancyDate = month == BillingMonth.From(today) ? today : month.LastDay;
        var activeProperties = data.Query<Property>().Where(x => x.IsActive).Select(x => x.Id);
        var rentable = (await data.ListAsync(units.Where(x => x.Status != UnitStatus.Maintenance &&
            activeProperties.Contains(x.PropertyId)).Select(x => x.Id), ct)).ToHashSet();

        var scope = await data.ListAsync(contracts.Where(x =>
            (x.StartDate <= month.LastDay && x.EndDate >= month.FirstDay) ||
            (x.EndDate >= today && x.EndDate <= today.AddDays(60))), ct);

        var monthly = charges.Where(x => x.BillingPeriod == month.FirstDay).ToArray();
        var billed = monthly.Select(x => x.ContractId).ToHashSet();
        var expected = monthly.Sum(x => x.BaseRentAmount + x.MaintenanceAmount) +
            scope.Where(x => !billed.Contains(x.Id) && x.Covers(month)).Sum(x => x.MonthlyRent + x.MaintenanceFee);
        var overdue = monthly.Where(x => x.Status != ChargeStatus.Paid && x.DueDate < today).Sum(x => x.TotalAmount);
        var occupied = scope.Where(x => rentable.Contains(x.UnitId) && x.StartDate <= occupancyDate &&
            x.EffectiveEnd >= occupancyDate).Select(x => x.UnitId).Distinct().Count();
        var expiring = scope.Where(x => x.Status != ContractStatus.Terminated &&
            x.StartDate <= today && x.EndDate >= today && x.EndDate <= today.AddDays(60)).ToArray();

        var grouped = charges.ToLookup(x => x.BillingPeriod);
        var series = Enumerable.Range(-5, 6).Select(month.AddMonths)
            .Select(x => new CollectionMonth(x.ToString(),
                grouped[x.FirstDay].Where(y => y.Status == ChargeStatus.Paid).Sum(y => y.TotalAmount),
                grouped[x.FirstDay].Where(y => y.Status != ChargeStatus.Paid && y.DueDate >= today).Sum(y => y.TotalAmount),
                grouped[x.FirstDay].Where(y => y.Status != ChargeStatus.Paid && y.DueDate < today).Sum(y => y.TotalAmount)))
            .ToArray();

        return new DashboardView(month.ToString(), expected, series[^1].CollectedAmount, overdue,
            rentable.Count == 0 ? 0 : Mxn.Round(100m * occupied / rentable.Count),
            expiring.Count(x => x.EndDate <= today.AddDays(30)), expiring.Length, series);
    }

    public async Task<DocumentDownload> MonthlyCutAsync(BillingMonth month, CancellationToken ct)
    {
        var rows = await data.ListAsync(
            from charge in data.Query<RentCharge>()
            join contract in data.Query<Contract>() on charge.ContractId equals contract.Id
            join tenant in data.Query<LeaseTenant>() on contract.LeaseTenantId equals tenant.Id
            join unit in data.Query<Unit>() on contract.UnitId equals unit.Id
            join property in data.Query<Property>() on unit.PropertyId equals property.Id
            where charge.BillingPeriod == month.FirstDay
            orderby property.Name, unit.Code, charge.Id
            select new { charge.Id, property.Name, unit.Code, tenant.BusinessName, tenant.Rfc, charge.DueDate,
                charge.BaseRentAmount, charge.MaintenanceAmount, charge.LateFeeAmount, charge.TotalAmount,
                charge.Status, charge.PaidAt }, ct);

        var content = new MemoryStream();
        using (var writer = new StreamWriter(content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            leaveOpen: true) { NewLine = "\r\n" })
        {
            writer.WriteLine("Periodo,CargoId,Propiedad,Unidad,Arrendatario,RFC,Vencimiento,Renta,Mantenimiento,Mora,TotalMXN,Estado,PagadoUTC");
            foreach (var row in rows)
            {
                writer.WriteLine(string.Join(',', month.ToString(), row.Id.ToString(), Csv(row.Name), Csv(row.Code),
                    Csv(row.BusinessName), Csv(row.Rfc), row.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Amount(row.BaseRentAmount), Amount(row.MaintenanceAmount), Amount(row.LateFeeAmount),
                    Amount(row.TotalAmount), row.Status.ToString(),
                    row.PaidAt?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? ""));
            }
        }

        content.Position = 0;
        return new DocumentDownload(content, "text/csv; charset=utf-8", $"corte-mensual-{month}.csv");
    }

    public async Task<IReadOnlyList<AuditView>> AuditAsync(Guid? entityId, Page page, CancellationToken ct)
    {
        var logs = data.Query<AuditLog>();
        if (entityId is { } id)
            logs = logs.Where(x => x.EntityId == id);
        return (await data.ListAsync(page.Apply(logs.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)), ct))
            .Select(AuditView.From).ToArray();
    }

    private static string Amount(decimal value) => value.ToString("F2", CultureInfo.InvariantCulture);

    private static string Csv(string value)
    {
        var first = value.TrimStart().FirstOrDefault();
        if (first is '=' or '+' or '-' or '@' || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}

