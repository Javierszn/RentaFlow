using RentaFlow.Domain;

namespace RentaFlow.Application;

public sealed class BillingCycle(IAppData data, IBusinessClock clock)
{
    public async Task<Result<BillingCycleView>> RunAsync(CancellationToken ct)
    {
        var today = clock.Today;
        var month = BillingMonth.From(today);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var renewed = data.Query<Contract>().Where(x => x.RenewedFromId != null).Select(x => x.RenewedFromId);
            var contracts = await data.ListAsync(data.Query<Contract>(true).Where(x =>
                x.Status == ContractStatus.Active || x.Status == ContractStatus.ExpiringSoon ||
                (x.StartDate <= month.LastDay && x.EndDate >= month.FirstDay && renewed.Contains(x.Id))), ct);
            var coveredContracts = contracts.Where(x => x.Covers(month)).Select(x => x.Id).ToHashSet();
            var chargedContracts = (await data.ListAsync(data.Query<RentCharge>().Where(x =>
                    x.BillingPeriod == month.FirstDay && x.Kind == ChargeKind.MonthlyRent)
                .Select(x => x.ContractId), ct)).ToHashSet();
            var expiredUnits = new List<Guid>();
            var created = new List<RentCharge>();

            foreach (var contract in contracts)
            {
                if (coveredContracts.Contains(contract.Id) && !contract.StartsWithBilledPeriod(coveredContracts, chargedContracts, month) &&
                    chargedContracts.Add(contract.Id))
                {
                    var charge = new RentCharge(contract, month);
                    created.Add(charge);
                    data.Add(charge);
                }

                var reserved = contract.ReservesUnit;
                contract.UpdateStatus(today);
                if (reserved && contract.Status == ContractStatus.Expired)
                    expiredUnits.Add(contract.UnitId);
            }

            if (expiredUnits.Count > 0)
            {
                var units = await data.ListAsync(data.Query<Unit>(true).Where(x => expiredUnits.Contains(x.Id)), ct);
                foreach (var unit in units)
                    unit.Release();
            }

            var pending = await data.ListAsync(
                from charge in data.Query<RentCharge>(true)
                join contract in data.Query<Contract>() on charge.ContractId equals contract.Id
                where charge.Status == ChargeStatus.Pending && charge.DueDate < today
                select new { Charge = charge, contract.LateFeeType, contract.LateFeeValue }, ct);

            var overdue = 0;
            foreach (var item in pending)
            {
                var fee = item.Charge.Kind == ChargeKind.MonthlyRent
                    ? LeaseTerms.CalculateLateFee(item.LateFeeType, item.LateFeeValue, item.Charge.BaseRentAmount) : 0;
                if (item.Charge.ApplyLateFee(fee, today) is null)
                    overdue++;
            }

            var contractsById = contracts.ToDictionary(x => x.Id);
            foreach (var charge in created.Where(x => x.DueDate < today))
            {
                var fee = contractsById[charge.ContractId].Terms.CalculateLateFee(charge.BaseRentAmount);
                if (charge.ApplyLateFee(fee, today) is null)
                    overdue++;
            }

            if (await data.TrySaveAsync(ct))
                return new BillingCycleView(month.ToString(), created.Count, overdue);

            data.ResetTracking();
            if (attempt < 2)
                await Task.Delay(TimeSpan.FromMilliseconds(40 * (attempt + 1)), ct);
        }

        return Error.ConcurrentWrite;
    }
}

