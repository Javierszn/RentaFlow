using System.Globalization;
using System.Text;
using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed class ReportingService(IAppData data, IBusinessClock clock, IChargeReportExporter exporter, ExpenseService expenses)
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
                x.DueDate, x.PaidAmount, x.Kind, x.LateFeeAmount }), ct);

        var today = clock.Today;
        var occupancyDate = month == BillingMonth.From(today) ? today : month.LastDay;
        var activeProperties = data.Query<Property>().Where(x => x.IsActive).Select(x => x.Id);
        var rentable = (await data.ListAsync(units.Where(x => x.Status != UnitStatus.Maintenance &&
            activeProperties.Contains(x.PropertyId)).Select(x => x.Id), ct)).ToHashSet();

        var scope = await data.ListAsync(contracts.Where(x =>
            (x.StartDate <= month.LastDay && x.EndDate >= month.FirstDay) ||
            (x.EndDate >= today && x.EndDate <= today.AddDays(60))), ct);

        var monthly = charges.Where(x => x.BillingPeriod == month.FirstDay).ToArray();
        var billed = monthly.Where(x => x.Kind == ChargeKind.MonthlyRent).Select(x => x.ContractId).ToHashSet();
        var covered = scope.Where(x => x.Covers(month)).Select(x => x.Id).ToHashSet();
        var expected = monthly.Sum(x => x.TotalAmount - x.LateFeeAmount) +
            scope.Where(x => covered.Contains(x.Id) && !billed.Contains(x.Id) && !x.StartsWithBilledPeriod(covered, billed, month))
                .Sum(x => x.MonthlyRent + x.MaintenanceFee);
        var overdue = monthly.Where(x => x.DueDate < today).Sum(x => x.TotalAmount - x.PaidAmount);
        var occupied = scope.Where(x => rentable.Contains(x.UnitId) && x.StartDate <= occupancyDate &&
            x.EffectiveEnd >= occupancyDate).Select(x => x.UnitId).Distinct().Count();
        var expiring = scope.Where(x => x.Status != ContractStatus.Terminated &&
            x.StartDate <= today && x.EndDate >= today && x.EndDate <= today.AddDays(60)).ToArray();

        var grouped = charges.ToLookup(x => x.BillingPeriod);
        var series = Enumerable.Range(-5, 6).Select(month.AddMonths)
            .Select(x => new CollectionMonth(x.ToString(),
                grouped[x.FirstDay].Sum(y => y.PaidAmount),
                grouped[x.FirstDay].Where(y => y.DueDate >= today).Sum(y => y.TotalAmount - y.PaidAmount),
                grouped[x.FirstDay].Where(y => y.DueDate < today).Sum(y => y.TotalAmount - y.PaidAmount)))
            .ToArray();

        var expenseTotal = await expenses.TotalAsync(new ExpenseFilter(month.FirstDay, month.LastDay, propertyId), ct);
        return new DashboardView(month.ToString(), expected, series[^1].CollectedAmount, overdue,
            rentable.Count == 0 ? 0 : Mxn.Round(100m * occupied / rentable.Count),
            expiring.Count(x => x.EndDate <= today.AddDays(30)), expiring.Length, series,
            expenseTotal, series[^1].CollectedAmount - expenseTotal);
    }

    public async Task<Result<ChargeReportView>> ChargesAsync(ChargeFilter filter, Page? page, CancellationToken ct)
    {
        if (filter.PropertyId is { } id && !await data.AnyAsync(data.Query<Property>().Where(x => x.Id == id), ct))
            return Error.NotFound("la propiedad");
        return await BuildChargeReportAsync(filter, page, clock.Today, ct);
    }

    public async Task<Result<DocumentDownload>> ExportChargesAsync(ChargeFilter filter, ChargeReportFormat format,
        CancellationToken ct)
    {
        var property = filter.PropertyId is { } id
            ? await data.FirstAsync(data.Query<Property>().Where(x => x.Id == id), ct) : null;
        if (filter.PropertyId is not null && property is null)
            return Error.NotFound("la propiedad");
        var organization = await data.FirstAsync(data.Query<Organization>().Select(x => x.Name), ct);
        if (organization is null)
            return Error.NotFound("la organización");
        var today = clock.Today;
        var report = await BuildChargeReportAsync(filter, null, today, ct);
        return exporter.Export(format, filter, organization, property?.Name, report, today, ct);
    }

    private async Task<ChargeReportView> BuildChargeReportAsync(ChargeFilter filter, Page? page, DateOnly today,
        CancellationToken ct)
    {
        var charges = filter.Apply(data, data.Query<RentCharge>());
        var result = await data.ListAsync(
            from charge in charges
            join contract in data.Query<Contract>() on charge.ContractId equals contract.Id
            join tenant in data.Query<LeaseTenant>() on contract.LeaseTenantId equals tenant.Id
            join unit in data.Query<Unit>() on contract.UnitId equals unit.Id
            join property in data.Query<Property>() on unit.PropertyId equals property.Id
            orderby charge.DueDate descending, property.Name, unit.Code, charge.Id
            select new { charge.Id, property.Name, unit.Code, tenant.BusinessName, tenant.Rfc,
                charge.BillingPeriod, charge.DueDate, charge.BaseRentAmount, charge.MaintenanceAmount,
                charge.LateFeeAmount, charge.TotalAmount, charge.PaidAmount, charge.Status, charge.LastPaymentAt,
                charge.Kind, charge.Concept, charge.Description }, ct);

        var summary = new ChargeReportSummary(result.Count, result.Sum(x => x.TotalAmount), result.Sum(x => x.PaidAmount),
            result.Sum(x => x.TotalAmount - x.PaidAmount),
            result.Where(x => x.DueDate < today).Sum(x => x.TotalAmount - x.PaidAmount));
        var rows = page is { } p ? result.Skip((p.Number - 1) * p.Size).Take(p.Size) : result;
        var expenseTotal = await expenses.TotalAsync(new ExpenseFilter(filter.From, filter.To, filter.PropertyId), ct);
        return new ChargeReportView(summary, rows.Select(x => new ChargeReportRow(x.Id, x.Name, x.Code, x.BusinessName,
            x.Rfc, BillingMonth.From(x.BillingPeriod).ToString(), x.DueDate, x.BaseRentAmount, x.MaintenanceAmount,
            x.LateFeeAmount, x.TotalAmount, x.PaidAmount, x.TotalAmount - x.PaidAmount, x.Status, x.LastPaymentAt,
            x.Kind, x.Concept, x.Description)).ToArray(), expenseTotal, summary.CollectedTotal - expenseTotal);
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
                charge.Status, charge.PaidAt, charge.Kind, charge.Concept, charge.Description }, ct);

        var content = new MemoryStream();
        using (var writer = new StreamWriter(content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            leaveOpen: true) { NewLine = "\r\n" })
        {
            writer.WriteLine("Periodo,CargoId,Propiedad,Unidad,Arrendatario,RFC,Vencimiento,Renta,Mantenimiento,Mora,TotalMXN,Estado,PagadoUTC,Tipo,Concepto,Descripcion");
            foreach (var row in rows)
            {
                writer.WriteLine(string.Join(',', month.ToString(), row.Id.ToString(), CsvText.Escape(row.Name), CsvText.Escape(row.Code),
                    CsvText.Escape(row.BusinessName), CsvText.Escape(row.Rfc), row.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Amount(row.BaseRentAmount), Amount(row.MaintenanceAmount), Amount(row.LateFeeAmount),
                    Amount(row.TotalAmount), row.Status.ToString(),
                    row.PaidAt?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? "",
                    row.Kind.ToString(), CsvText.Escape(row.Concept), CsvText.Escape(row.Description ?? "")));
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

}

